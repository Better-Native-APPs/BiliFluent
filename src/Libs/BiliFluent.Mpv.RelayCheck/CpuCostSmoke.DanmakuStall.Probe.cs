// Copyright (c) BiliFluent. All rights reserved.

using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace BiliFluent.Mpv.RelayCheck;

internal static partial class CpuCostSmoke
{
    private sealed class StallProbe(CpuCostPlayer player, string directory, long loadStartedTicks) : IDisposable
    {
        private readonly ManualResetEventSlim _stop = new(false);
        private readonly long _origin = Stopwatch.GetTimestamp();
        private Thread? _reader;
        private Thread? _watchdog;
        private Thread? _counter;
        private readonly List<StallCounter> _counters = [];
        private StallRead? _active;
        private double _position = -1;
        private string? _failure;
        private bool _disposed;
        internal List<StallRead> Reads { get; } = [];
        internal List<StallCapture> Stalls { get; } = [];
        internal double Position => Volatile.Read(ref _position);
        internal string? Failure => Volatile.Read(ref _failure);

        internal void Start()
        {
            _reader = new Thread(Read) { IsBackground = true, Name = "dmstall-20ms-probe" };
            _watchdog = new Thread(Watch) { IsBackground = true, Name = "dmstall-inflight-dump" };
            _counter = new Thread(ReadCounters) { IsBackground = true, Name = "dmstall-side-counters" };
            _watchdog.Start();
            _counter.Start();
            _reader.Start();
        }

        private void Read()
        {
            try
            {
                while (!_stop.IsSet)
                {
                    var previousPosition = Position;
                    var sinceLoad = Stopwatch.GetElapsedTime(loadStartedTicks).TotalSeconds;
                    var read = new StallRead { Index = Reads.Count, StartedUtc = DateTimeOffset.UtcNow,
                        WallSeconds = Stopwatch.GetElapsedTime(_origin).TotalSeconds, PreviousPosition = previousPosition,
                        SecondsSinceLoad = sinceLoad, Phase = previousPosition < 5 || sinceLoad < 5 ? "startup" : "steady" };
                    read.StartedTicks = Stopwatch.GetTimestamp();
                    Volatile.Write(ref _active, read);
                    read.Position = player.GetNumber("time-pos");
                    read.EndedTicks = Stopwatch.GetTimestamp();
                    read.Milliseconds = Stopwatch.GetElapsedTime(read.StartedTicks, read.EndedTicks).TotalMilliseconds;
                    Interlocked.Exchange(ref read.Completed, 1);
                    Volatile.Write(ref _active, null);
                    Reads.Add(read);
                    if (read.Position is { } position) Volatile.Write(ref _position, position);
                    // Fixed 20 ms start-to-start target; never burst to catch up after a stall.
                    _stop.Wait(TimeSpan.FromMilliseconds(Math.Max(0, 20 - Stopwatch.GetElapsedTime(read.StartedTicks).TotalMilliseconds)));
                }
            }
            catch (Exception ex) { Volatile.Write(ref _failure, "Probe failed: " + ex.GetType().Name); }
        }

        private void ReadCounter()
        {
            var started = Stopwatch.GetTimestamp();
            var drops = player.GetCounter("frame-drop-count");
            var cache = player.GetNumber("demuxer-cache-duration");
            _counters.Add(new(started, Stopwatch.GetTimestamp(), drops, cache));
        }

        private void ReadCounters()
        {
            try
            {
                do { ReadCounter(); } while (!_stop.Wait(20));
            }
            catch (Exception ex) { Volatile.Write(ref _failure, "Counter probe failed: " + ex.GetType().Name); }
        }

        private void Watch()
        {
            while (!_stop.Wait(5))
            {
                var read = Volatile.Read(ref _active);
                if (read is null || read.Phase != "steady" || Volatile.Read(ref read.Completed) != 0 || read.CaptureAttempted
                    || Stopwatch.GetElapsedTime(read.StartedTicks).TotalMilliseconds < 100) continue;
                read.CaptureAttempted = true;
                if (Stalls.Count >= 3) continue;
                var capture = new StallCapture { ProbeIndex = read.Index, TriggerUtc = DateTimeOffset.UtcNow,
                    TriggerElapsedMs = Stopwatch.GetElapsedTime(read.StartedTicks).TotalMilliseconds,
                    File = "stall-" + read.Index + ".dmp" };
                var started = Stopwatch.GetTimestamp();
                try
                {
                    using var stream = new FileStream(Path.Combine(directory, capture.File), FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    // MiniDumpNormal | MiniDumpWithThreadInfo: no heap. Capture while the native read is still blocked.
                    capture.Success = StallMiniDumpWriteDump(GetCurrentProcess(), (uint)Environment.ProcessId, stream.SafeFileHandle, 0x1000, 0, 0, 0);
                    if (!capture.Success) capture.Error = "Win32=" + Marshal.GetLastPInvokeError();
                    capture.Bytes = stream.Length;
                    capture.ReadStillActiveAfterDump = Volatile.Read(ref read.Completed) == 0;
                }
                catch (Exception ex) { capture.Error = ex.GetType().Name; }
                capture.WriteMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                Stalls.Add(capture);
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _stop.Set();
            _reader?.Join();
            _watchdog?.Join();
            _counter?.Join();
            // Counters must never run on the timed reader: an untimed call could swallow the entire core stall.
            if (Failure is null) ReadCounter();
            foreach (var read in Reads)
            {
                var before = _counters.LastOrDefault(point => point.EndedTicks <= read.StartedTicks);
                var after = _counters.FirstOrDefault(point => point.StartedTicks >= read.EndedTicks);
                read.DropsBefore = before?.Drops;
                read.DropsAfter = after?.Drops;
                read.DropsBeforeWallSeconds = before is null ? null : Stopwatch.GetElapsedTime(_origin, before.EndedTicks).TotalSeconds;
                read.DropsAfterWallSeconds = after is null ? null : Stopwatch.GetElapsedTime(_origin, after.EndedTicks).TotalSeconds;
                read.CacheSecondsBefore = before?.CacheSeconds;
                read.CacheSecondsAfter = after?.CacheSeconds;
            }
            _stop.Dispose();
        }
    }

    private sealed class StallRead
    {
        internal long StartedTicks;
        internal long EndedTicks;
        internal int Completed;
        public int Index { get; init; }
        public DateTimeOffset StartedUtc { get; init; }
        public double WallSeconds { get; init; }
        public double SecondsSinceLoad { get; init; }
        public string Phase { get; init; } = string.Empty;
        public double PreviousPosition { get; init; }
        public double? Position { get; set; }
        public double Milliseconds { get; set; }
        public long? DropsBefore { get; set; }
        public long? DropsAfter { get; set; }
        public double? DropsBeforeWallSeconds { get; set; }
        public double? DropsAfterWallSeconds { get; set; }
        public double? CacheSecondsBefore { get; set; }
        public double? CacheSecondsAfter { get; set; }
        public bool CaptureAttempted { get; set; }
    }

    private sealed record StallCounter(long StartedTicks, long EndedTicks, long? Drops, double? CacheSeconds);

    private sealed class StallCapture
    {
        public int ProbeIndex { get; init; }
        public DateTimeOffset TriggerUtc { get; init; }
        public double TriggerElapsedMs { get; init; }
        public string File { get; init; } = string.Empty;
        public bool Success { get; set; }
        public string? Error { get; set; }
        public double WriteMs { get; set; }
        public long Bytes { get; set; }
        public bool ReadStillActiveAfterDump { get; set; }
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("dbghelp.dll", EntryPoint = "MiniDumpWriteDump", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool StallMiniDumpWriteDump(nint process, uint processId, SafeFileHandle file, uint dumpType,
        nint exception, nint userStreams, nint callback);
}
