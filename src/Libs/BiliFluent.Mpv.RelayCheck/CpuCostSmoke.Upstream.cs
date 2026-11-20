// Copyright (c) BiliFluent. All rights reserved.

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace BiliFluent.Mpv.RelayCheck;

internal static partial class CpuCostSmoke
{
    /// <summary>Synchronous, named fixture threads keep fake-CDN CPU separate from the real async relay.</summary>
    private sealed class PacedUpstream : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly ManualResetEventSlim _stop = new(false);
        private readonly ConcurrentBag<TcpClient> _clients = [];
        private readonly ConcurrentBag<Thread> _workers = [];
        private readonly Thread _accept;
        private readonly byte[] _video;
        private readonly byte[] _audio;
        private readonly double _duration;
        private long _videoServed;
        private long _audioServed;

        internal PacedUpstream(byte[] video, byte[] audio, double duration)
        {
            _video = video;
            _audio = audio;
            _duration = duration;
            _listener.Start();
            var port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            VideoUrl = FormattableString.Invariant($"http://127.0.0.1:{port}/video.m4s");
            AudioUrl = FormattableString.Invariant($"http://127.0.0.1:{port}/audio.m4a");
            _accept = new Thread(Accept) { IsBackground = true, Name = "cpu-cost-upstream-accept" };
            _accept.Start();
        }

        internal string VideoUrl { get; }
        internal string AudioUrl { get; }
        internal long VideoServed => Interlocked.Read(ref _videoServed);
        internal long AudioServed => Interlocked.Read(ref _audioServed);

        private void Accept()
        {
            while (!_stop.IsSet)
            {
                TcpClient client;
                try { client = _listener.AcceptTcpClient(); }
                catch (Exception ex) when (ex is SocketException or ObjectDisposedException) { return; }
                _clients.Add(client);
                var worker = new Thread(() => Serve(client)) { IsBackground = true, Name = "cpu-cost-upstream-transfer" };
                _workers.Add(worker);
                worker.Start();
            }
        }

        private void Serve(TcpClient client)
        {
            try
            {
                using (client)
                {
                    client.NoDelay = true;
                    var stream = client.GetStream();
                    var bytes = new byte[8192];
                    var length = 0;
                    var head = string.Empty;
                    while (!head.Contains("\r\n\r\n", StringComparison.Ordinal))
                    {
                        if (length == bytes.Length) return;
                        var read = stream.Read(bytes, length, bytes.Length - length);
                        if (read <= 0) return;
                        length += read;
                        head = Encoding.ASCII.GetString(bytes, 0, length);
                    }

                    var audio = head.Split("\r\n", 2)[0].Contains("/audio.m4a", StringComparison.Ordinal);
                    var body = audio ? _audio : _video;
                    long from = 0;
                    long to = body.Length - 1;
                    foreach (var line in head.Split("\r\n"))
                    {
                        if (!line.StartsWith("Range: bytes=", StringComparison.OrdinalIgnoreCase)) continue;
                        var range = line["Range: bytes=".Length..].Split('-', 2);
                        from = long.Parse(range[0], CultureInfo.InvariantCulture);
                        if (range[1].Length != 0) to = Math.Min(to, long.Parse(range[1], CultureInfo.InvariantCulture));
                    }

                    if (from < 0 || from >= body.Length || to < from)
                    {
                        stream.Write(Encoding.ASCII.GetBytes(FormattableString.Invariant($"HTTP/1.1 416 Range Not Satisfiable\r\nContent-Range: bytes */{body.Length}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n")));
                        return;
                    }

                    stream.Write(Encoding.ASCII.GetBytes(FormattableString.Invariant($"HTTP/1.1 206 Partial Content\r\nContent-Type: video/mp4\r\nAccept-Ranges: bytes\r\nContent-Range: bytes {from}-{to}/{body.Length}\r\nContent-Length: {to - from + 1}\r\nConnection: close\r\n\r\n")));
                    if (head.StartsWith("HEAD ", StringComparison.Ordinal)) return;
                    var rate = body.Length / _duration * 4;
                    var origin = Stopwatch.GetTimestamp();
                    var deadline = 0d;
                    var offset = from;
                    while (offset <= to && !_stop.IsSet)
                    {
                        var count = (int)Math.Min(128 * 1024, to - offset + 1);
                        var interval = count / rate;
                        deadline += interval;
                        var wait = deadline - Stopwatch.GetElapsedTime(origin).TotalSeconds;
                        if (wait > 0 && _stop.Wait(TimeSpan.FromSeconds(wait))) return;
                        var started = Stopwatch.GetTimestamp();
                        stream.Write(body.AsSpan((int)offset, count));
                        if (Stopwatch.GetElapsedTime(started).TotalSeconds > interval)
                            deadline = Stopwatch.GetElapsedTime(origin).TotalSeconds; // A blocked socket earns no later burst credit.
                        if (audio) Interlocked.Add(ref _audioServed, count);
                        else Interlocked.Add(ref _videoServed, count);
                        offset += count;
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException)
            {
                // The native reader closed a probe/range or the measured pass ended.
            }
        }

        public void Dispose()
        {
            _stop.Set();
            _listener.Dispose();
            _accept.Join();
            foreach (var client in _clients) client.Dispose();
            foreach (var worker in _workers) worker.Join();
            _stop.Dispose();
        }
    }
}
