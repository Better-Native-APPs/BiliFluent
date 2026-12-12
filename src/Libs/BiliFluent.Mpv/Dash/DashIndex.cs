// Copyright (c) Bili Copilot. All rights reserved.

using System.Buffers;
using System.Buffers.Binary;
using Richasy.MpvKernel.Relay;

namespace Richasy.MpvKernel.Dash;

/// <summary>
/// An immutable DASH fragment index read from a version 0 or 1 sidx. No network access is performed.
/// </summary>
public sealed class DashIndex
{
    private readonly uint _flags;

    private DashIndex(int initializationLength, byte version, uint flags, uint referenceId, uint timescale, DashFragment[] fragments)
    {
        InitializationLength = initializationLength;
        Version = version;
        _flags = flags;
        ReferenceId = referenceId;
        Timescale = timescale;
        Fragments = Array.AsReadOnly(fragments);
    }

    /// <summary>The version of the original sidx.</summary>
    public byte Version { get; }

    /// <summary>The original sidx reference_ID.</summary>
    public uint ReferenceId { get; }

    /// <summary>Ticks per second.</summary>
    public uint Timescale { get; }

    /// <summary>The original initialization segment's byte count.</summary>
    public int InitializationLength { get; }

    /// <summary>The fragments, in presentation and file order.</summary>
    public IReadOnlyList<DashFragment> Fragments { get; }

    /// <summary>The byte just after the final indexed fragment in the original file.</summary>
    public long EndOffset => Fragments[^1].EndOffset;

    /// <summary>The presentation time just after the final fragment, in seconds.</summary>
    public double EndTime => (Fragments[^1].PresentationTime + Fragments[^1].DurationTicks) / (double)Timescale;

    /// <summary>
    /// Parses a head fetched from byte zero through index_range. Both ranges are inclusive and
    /// use original-file offsets. Malformed boxes throw InvalidDataException; hierarchical sidx
    /// references and other versions throw NotSupportedException. Input memory is not retained.
    /// </summary>
    public static DashIndex Parse(ReadOnlyMemory<byte> head, DashByteRange initialization, DashByteRange indexRange)
        => Parse(new ReadOnlySequence<byte>(head), initialization, indexRange);

    internal static DashIndex Parse(ReadOnlySequence<byte> head, DashByteRange initialization, DashByteRange indexRange)
    {
        if (initialization.Last >= head.Length || indexRange.Last >= head.Length || initialization.Last >= indexRange.First)
        {
            throw new InvalidDataException("DASH ranges are outside the head or overlap.");
        }

        var sequence = head.Slice(indexRange.First, indexRange.Length);
        var header = new SequenceReader<byte>(sequence);
        if (!header.TryReadBigEndian(out int size) || !header.IsNext("sidx"u8, advancePast: true)) throw new InvalidDataException("DASH index_range does not start with sidx.");
        var boxSize = (ulong)(uint)size;
        var headerSize = 8;
        if (boxSize == 1)
        {
            if (!header.TryReadBigEndian(out long extendedSize)) throw new InvalidDataException("Truncated extended sidx size.");
            boxSize = (ulong)extendedSize;
            headerSize = 16;
        }
        else if (boxSize == 0)
        {
            boxSize = (ulong)sequence.Length;
        }

        if (boxSize > (ulong)sequence.Length || boxSize < (ulong)(headerSize + 24)) throw new InvalidDataException("Invalid sidx box size.");
        var box = new SequenceReader<byte>(sequence.Slice(headerSize, (long)boxSize - headerSize));
        var versionAndFlags = Read32(ref box);
        var version = (byte)(versionAndFlags >> 24);
        if (version is not (0 or 1)) throw new NotSupportedException("Unsupported sidx version.");
        var flags = versionAndFlags & 0x00FFFFFF;
        var referenceId = Read32(ref box);
        var timescale = Read32(ref box);
        if (timescale == 0) throw new InvalidDataException("sidx timescale is zero.");
        var time = version == 0 ? Read32(ref box) : Read64(ref box);
        var firstOffset = version == 0 ? Read32(ref box) : Read64(ref box);
        if (!box.TryReadBigEndian(out int reservedAndCount)) throw new InvalidDataException("Truncated sidx reference count.");
        var count = (ushort)reservedAndCount;
        if (count == 0 || box.Remaining != count * 12) throw new InvalidDataException("Invalid sidx reference count.");

        try
        {
            var offset = checked(indexRange.First + (long)boxSize + (long)firstOffset);
            var fragments = new DashFragment[count];
            for (var i = 0; i < count; i++)
            {
                var fragmentSize = Read32(ref box);
                if ((fragmentSize & 0x80000000) != 0) throw new NotSupportedException("Hierarchical sidx references are not supported.");
                var duration = Read32(ref box);
                var sap = Read32(ref box);
                if (fragmentSize == 0 || duration == 0) throw new InvalidDataException("sidx contains an empty fragment.");
                fragments[i] = new(time, duration, timescale, offset, fragmentSize, sap);
                time = checked(time + duration);
                offset = checked(offset + fragmentSize);
            }

            return new(checked((int)initialization.Length), version, flags, referenceId, timescale, fragments);
        }
        catch (OverflowException)
        {
            throw new InvalidDataException("sidx offsets or timestamps overflow.");
        }
    }

    /// <summary>
    /// Finds the last fragment starting at or before seconds. Values outside the indexed time
    /// interval clamp to the first or last fragment; NaN and infinity are rejected.
    /// </summary>
    public int FragmentAt(double seconds)
    {
        if (!double.IsFinite(seconds)) throw new ArgumentOutOfRangeException(nameof(seconds));
        var lo = 0;
        var hi = Fragments.Count - 1;
        while (lo < hi)
        {
            var mid = lo + ((hi - lo + 1) / 2);
            if (Fragments[mid].Time <= seconds) lo = mid;
            else hi = mid - 1;
        }

        return lo;
    }

    /// <summary>
    /// Returns a version 1 sidx containing firstFragment onward. Exact original
    /// timestamps and SAP flags are retained; earliest_presentation_time is that fragment's time
    /// and first_offset is zero. Original media fragments themselves must not be rewritten.
    /// </summary>
    internal ChunkedPayload BuildIndexBox(int firstFragment)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(firstFragment);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(firstFragment, Fragments.Count);
        var count = Fragments.Count - firstFragment;
        var size = 40 + (12 * count);
        var result = new ChunkedPayload(size);
        try
        {
            Span<byte> box = stackalloc byte[40];
            BinaryPrimitives.WriteUInt32BigEndian(box, (uint)size);
            "sidx"u8.CopyTo(box[4..]);
            BinaryPrimitives.WriteUInt32BigEndian(box[8..], 0x01000000 | _flags);
            BinaryPrimitives.WriteUInt32BigEndian(box[12..], ReferenceId);
            BinaryPrimitives.WriteUInt32BigEndian(box[16..], Timescale);
            BinaryPrimitives.WriteUInt64BigEndian(box[20..], Fragments[firstFragment].PresentationTime);
            box[28..38].Clear(); // first_offset and reserved
            BinaryPrimitives.WriteUInt16BigEndian(box[38..], checked((ushort)count));
            result.CopyFrom(0, box);
            var entry = box[..12];
            for (var i = 0; i < count; i++)
            {
                var fragment = Fragments[firstFragment + i];
                BinaryPrimitives.WriteUInt32BigEndian(entry, fragment.Size);
                BinaryPrimitives.WriteUInt32BigEndian(entry[4..], fragment.DurationTicks);
                BinaryPrimitives.WriteUInt32BigEndian(entry[8..], fragment.Sap);
                result.CopyFrom(40 + (12 * i), entry);
            }

            return result;
        }
        catch
        {
            result.Dispose();
            throw;
        }
    }

    private static uint Read32(ref SequenceReader<byte> box)
        => box.TryReadBigEndian(out int value) ? (uint)value : throw new InvalidDataException("Truncated sidx field.");

    private static ulong Read64(ref SequenceReader<byte> box)
        => box.TryReadBigEndian(out long value) ? (ulong)value : throw new InvalidDataException("Truncated sidx field.");
}
