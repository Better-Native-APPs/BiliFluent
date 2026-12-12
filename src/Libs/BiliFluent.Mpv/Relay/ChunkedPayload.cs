// Copyright (c) Bili Copilot. All rights reserved.

using System.Buffers;

namespace Richasy.MpvKernel.Relay;

// A construction owner, registration owners and in-flight writes each hold references.
// The bytes are immutable once published; access requires one of those references.
internal sealed class ChunkedPayload : IDisposable
{
    public const int ChunkSize = 65_536;

    private readonly ArrayPool<byte> _pool;
    private readonly byte[][] _chunks;
    private int _references = 1;
    private int _ownerDisposed;

    public ChunkedPayload(int length, ArrayPool<byte>? pool = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(length);
        Length = length;
        _pool = pool ?? ArrayPool<byte>.Shared;
        _chunks = new byte[1 + ((length - 1) / ChunkSize)][];
    }

    public int Length { get; }

    public static async Task<ChunkedPayload> ReadAsync(Stream stream, int length, CancellationToken token, ArrayPool<byte>? pool = null)
    {
        var payload = new ChunkedPayload(length, pool);
        try
        {
            for (var i = 0; i < payload._chunks.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                var buffer = payload.RentChunk(i);
                await stream.ReadExactlyAsync(buffer.AsMemory(0, Math.Min(ChunkSize, length - (i * ChunkSize))), token).ConfigureAwait(false);
            }

            return payload;
        }
        catch
        {
            payload.Dispose();
            throw;
        }
    }

    public bool TryRetain()
    {
        var count = Volatile.Read(ref _references);
        while (count != 0)
        {
            var previous = Interlocked.CompareExchange(ref _references, count + 1, count);
            if (previous == count) return true;
            count = previous;
        }

        return false;
    }

    public void Release()
    {
        if (Interlocked.Decrement(ref _references) != 0) return;
        foreach (var chunk in _chunks)
        {
            if (chunk is not null) _pool.Return(chunk);
        }

        Array.Clear(_chunks);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _ownerDisposed, 1) == 0) Release();
    }

    // Used only while constructing the payload.
    public void CopyFrom(int offset, ReadOnlySpan<byte> source)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(source.Length, Length - offset);
        while (!source.IsEmpty)
        {
            var start = offset % ChunkSize;
            var count = Math.Min(source.Length, ChunkSize - start);
            source[..count].CopyTo(RentChunk(offset / ChunkSize).AsSpan(start, count));
            offset += count;
            source = source[count..];
        }
    }

    // Returns at most the bytes remaining in this chunk. The caller holds a reference.
    public ReadOnlyMemory<byte> GetMemory(int offset, int maxLength)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(offset, Length);
        var start = offset % ChunkSize;
        var count = Math.Min(Math.Min(ChunkSize - start, Length - offset), maxLength);
        return _chunks[offset / ChunkSize].AsMemory(start, count);
    }

    // The parser only needs this for the bounded DASH head. Relay reads use direct indexing.
    public ReadOnlySequence<byte> AsSequence()
    {
        if (_chunks.Length == 1) return new(GetMemory(0, Length));
        var first = new Segment(GetMemory(0, Length));
        var last = first;
        for (var i = 1; i < _chunks.Length; i++)
        {
            last = last.Append(GetMemory(i * ChunkSize, ChunkSize));
        }

        return new(first, 0, last, last.Memory.Length);
    }

    private byte[] RentChunk(int index) => _chunks[index] ??= _pool.Rent(ChunkSize);

    private sealed class Segment : ReadOnlySequenceSegment<byte>
    {
        public Segment(ReadOnlyMemory<byte> memory)
            => Memory = memory;

        public Segment Append(ReadOnlyMemory<byte> memory)
        {
            var next = new Segment(memory) { RunningIndex = RunningIndex + Memory.Length };
            Next = next;
            return next;
        }
    }
}
