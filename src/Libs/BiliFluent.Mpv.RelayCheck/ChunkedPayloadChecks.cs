// Copyright (c) Bili Copilot. All rights reserved.

using System.Buffers;
using System.Buffers.Binary;
using System.Net;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using Richasy.MpvKernel.Dash;
using Richasy.MpvKernel.Relay;

namespace BiliFluent.Mpv.RelayCheck;

internal static class ChunkedPayloadChecks
{
    public static async Task RunAsync(Report report)
    {
        await report.RunAsync("chunked payload ranges", () => RangesAsync(report));
        await report.RunAsync("chunked payload lifetime", () => LifetimeAsync(report));
        await report.RunAsync("chunked memory compatibility", () => CompatibilityAsync(report));
        await report.RunAsync("chunked payload streamed read", () => StreamedReadAsync(report));
        await report.RunAsync("chunked payload read failure", () => ReadFailureAsync(report));
    }

    private static async Task RangesAsync(Report report)
    {
        const int initLength = (2 * ChunkedPayload.ChunkSize) - 2; // Split the sidx size field.
        const int referenceCount = 7200; // Rewritten sidx itself is over the LOH threshold.
        var box = new byte[40 + (12 * referenceCount)];
        BinaryPrimitives.WriteUInt32BigEndian(box, (uint)box.Length);
        "sidx"u8.CopyTo(box.AsSpan(4));
        box[8] = 1;
        BinaryPrimitives.WriteUInt32BigEndian(box.AsSpan(16), 1000);
        BinaryPrimitives.WriteUInt16BigEndian(box.AsSpan(38), referenceCount);
        for (var i = 0; i < referenceCount; i++)
        {
            var row = box.AsSpan(40 + (12 * i));
            BinaryPrimitives.WriteUInt32BigEndian(row, 100);
            BinaryPrimitives.WriteUInt32BigEndian(row[4..], 100);
            BinaryPrimitives.WriteUInt32BigEndian(row[8..], 0x90000000);
        }

        var pool = new ObservedPool();
        using var head = new ChunkedPayload(initLength + box.Length, pool);
        Fill(head, initLength, 0);
        head.CopyFrom(initLength, box);
        var index = DashIndex.Parse(head.AsSequence(), new(0, initLength - 1), new(initLength, head.Length - 1));
        report.Check("chunked sidx: parse split size and reference fields",
            index.Version == 1 && index.Fragments.Count == referenceCount && index.Fragments[0].Offset == head.Length
            && index.Fragments[^1].Size == 100 && index.Fragments[^1].StartsWithKeyFrame);
        using var rewritten = index.BuildIndexBox(0);
        using var fragments = new ChunkedPayload((2 * ChunkedPayload.ChunkSize) + 3, pool);
        Fill(fragments, fragments.Length, head.Length);
        var map = new RelayVirtualOffsetMap(initLength + rewritten.Length, fragments.Length, head.Length, index.EndOffset);
        await using var relay = LoopbackMediaRelay.Start();
        await using var upstream = new FakeNode("chunked", index.EndOffset);
        var url = relay.Register("chunks", new()
        {
            Upstreams = [new(upstream.Url, "chunked")], Length = map.Length, VirtualMap = map,
            Preloaded = [new(0, head, 0, initLength), new(initLength, rewritten, 0, rewritten.Length), new(map.HeadLength, fragments, 0, fragments.Length)],
        });
        using var client = new HttpClient(new SocketsHttpHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(10) };
        foreach (var (name, start) in new[]
        {
            ("init chunk", ChunkedPayload.ChunkSize - 5),
            ("init + rewritten sidx", initLength - 5),
            ("rewritten sidx chunk", initLength + ChunkedPayload.ChunkSize - 5),
            ("rewritten sidx + fragments", map.HeadLength - 5),
            ("fragment chunk", map.HeadLength + ChunkedPayload.ChunkSize - 5),
            ("fragment + upstream tail", (int)map.PrefixLength - 5),
        })
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Range = new RangeHeaderValue(start, start + 14);
            using var response = await client.SendAsync(request);
            var data = await response.Content.ReadAsByteArrayAsync();
            var matches = response.StatusCode == HttpStatusCode.PartialContent && data.Length == 15;
            for (var i = 0; i < data.Length; i++)
            {
                var offset = start + i;
                var expected = offset >= initLength && offset < map.HeadLength ? box[offset - initLength] : FakeNode.At(offset);
                matches &= expected == data[i];
            }

            report.Check("chunked HTTP range crosses " + name, matches);
        }

        report.Equal("chunked relay: only the tail hits upstream", 1, upstream.Requests);
        report.Check("chunked payload: no rent requested or returned an LOH-sized buffer", pool.Rented > 2 && pool.MaxLength == 65_536);
    }

    private static async Task LifetimeAsync(Report report)
    {
        var pool = new ObservedPool();
        const int size = ChunkedPayload.ChunkSize + 19;
        using var payload = new ChunkedPayload(size, pool);
        Fill(payload, size, 101);
        await using var relay = LoopbackMediaRelay.Start();
        var nodes = new[] { new RelayUpstream("http://127.0.0.1:1/media", "unused") };
        relay.RegisterPreloaded("leased", new() { Upstreams = nodes, Length = size, Preloaded = [new(0, payload, 0, size)] });
        payload.Dispose();
        report.Equal("chunked lifetime: relay owns buffers after producer disposes", 0, pool.Returned);
        var retained = payload.TryRetain();
        report.Check("chunked lifetime: a write can lease registered buffers", retained);
        if (!retained) return;
        try
        {
            var memory = payload.GetMemory(ChunkedPayload.ChunkSize - 3, 10);
            var duplicateRejected = false;
            try
            {
                relay.RegisterPreloaded("leased", new() { Upstreams = nodes, Length = size, Preloaded = [new(0, payload, 0, size)] });
            }
            catch (ArgumentException)
            {
                duplicateRejected = true;
            }

            report.Check("chunked lifetime: rejected replacement releases its temporary ownership",
                duplicateRejected && pool.Returned == 0);
            await Task.Run(() => relay.Unregister("leased"));
            report.Check("chunked lifetime: concurrent unregister preserves an active write",
                pool.Returned == 0 && memory.Length == 3 && memory.Span[0] == FakeNode.At(ChunkedPayload.ChunkSize + 98));
        }
        finally
        {
            payload.Release();
        }

        report.Equal("chunked lifetime: final release returns each chunk once", 2, pool.Returned);
        report.Check("chunked lifetime: disposed storage cannot be retained again", !payload.TryRetain());
        using var replacement = new ChunkedPayload(size, pool);
        Fill(replacement, size, 500);
        relay.RegisterPreloaded("leased", new() { Upstreams = nodes, Length = size, Preloaded = [new(0, replacement, 0, size)] });
        replacement.Dispose();
        report.Equal("chunked lifetime: a replacement owns a different set of chunks", 2, pool.Returned);
        await relay.DisposeAsync();
        report.Equal("chunked lifetime: relay disposal releases the replacement deterministically", 4, pool.Returned);
    }

    private static async Task CompatibilityAsync(Report report)
    {
        var source = new byte[(2 * ChunkedPayload.ChunkSize) + 7];
        FakeNode.Fill(source, 300);
        await using var relay = LoopbackMediaRelay.Start();
        var url = relay.RegisterPreloaded("copy", new()
        {
            Upstreams = [new("http://127.0.0.1:1/media", "unused")], Length = source.Length, Preloaded = [new(0, source)],
        });
        // The legacy large-memory input was normalized to pooled chunks, not retained.
        Array.Clear(source);
        using var client = new HttpClient(new SocketsHttpHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(10) };
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Range = new RangeHeaderValue(ChunkedPayload.ChunkSize - 3, ChunkedPayload.ChunkSize + 5);
        using var response = await client.SendAsync(request);
        var bytes = await response.Content.ReadAsByteArrayAsync();
        report.Check("chunked compatibility: large caller memory is copied into independent chunks",
            response.StatusCode == HttpStatusCode.PartialContent && bytes.Length == 9
            && bytes.Select((value, i) => value == FakeNode.At(300 + ChunkedPayload.ChunkSize - 3 + i)).All(match => match));
    }

    private static async Task ReadFailureAsync(Report report)
    {
        var pool = new ObservedPool();
        using var shortBody = new MemoryStream(new byte[ChunkedPayload.ChunkSize]);
        var rejected = false;
        try
        {
            using var _ = await ChunkedPayload.ReadAsync(shortBody, ChunkedPayload.ChunkSize + 1, CancellationToken.None, pool);
        }
        catch (EndOfStreamException)
        {
            rejected = true;
        }

        report.Check("chunked fetch: short body returns all rented chunks", rejected && pool.Rented == 2 && pool.Returned == 2);
        using var stopped = new CancellationTokenSource();
        await stopped.CancelAsync();
        var canceled = false;
        try
        {
            using var _ = await ChunkedPayload.ReadAsync(shortBody, 1, stopped.Token, pool);
        }
        catch (OperationCanceledException)
        {
            canceled = true;
        }

        report.Check("chunked fetch: cancellation does not rent unused chunks", canceled && pool.Rented == 2 && pool.Returned == 2);
    }

    private static async Task StreamedReadAsync(Report report)
    {
        var input = new byte[ChunkedPayload.ChunkSize + 19];
        FakeNode.Fill(input, 700);
        using var stream = new MemoryStream(input);
        using var payload = await ChunkedPayload.ReadAsync(stream, input.Length, CancellationToken.None);
        var first = payload.GetMemory(0, payload.Length);
        var second = payload.GetMemory(first.Length, payload.Length);
        report.Check("chunked fetch: streamed bytes preserve exact boundaries and final short chunk",
            first.Length == ChunkedPayload.ChunkSize && first.Span.SequenceEqual(input.AsSpan(0, first.Length))
            && second.Length == 19 && second.Span.SequenceEqual(input.AsSpan(first.Length)));
        report.Check("chunked fetch: actual shared-pool array capacities are below LOH size",
            MemoryMarshal.TryGetArray(first, out var firstBuffer) && firstBuffer.Array is { Length: 65_536 }
            && MemoryMarshal.TryGetArray(second, out var secondBuffer) && secondBuffer.Array is { Length: 65_536 });
    }

    private static void Fill(ChunkedPayload payload, int length, long origin)
    {
        var buffer = new byte[ChunkedPayload.ChunkSize];
        for (var offset = 0; offset < length; offset += buffer.Length)
        {
            var bytes = buffer.AsSpan(0, Math.Min(buffer.Length, length - offset));
            FakeNode.Fill(bytes, origin + offset);
            payload.CopyFrom(offset, bytes);
        }
    }

    private sealed class ObservedPool : ArrayPool<byte>
    {
        private int _returned;

        public int Rented { get; private set; }

        public int Returned => Volatile.Read(ref _returned);

        public int MaxLength { get; private set; }

        public override byte[] Rent(int minimumLength)
        {
            var buffer = new byte[minimumLength];
            Rented++;
            MaxLength = Math.Max(MaxLength, buffer.Length);
            return buffer;
        }

        public override void Return(byte[] array, bool clearArray = false)
        {
            Array.Clear(array);
            Interlocked.Increment(ref _returned);
        }
    }
}
