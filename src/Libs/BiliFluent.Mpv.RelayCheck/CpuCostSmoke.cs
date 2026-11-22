// Copyright (c) BiliFluent. All rights reserved.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using Richasy.MpvKernel.Relay;
using static BiliFluent.Mpv.RelayCheck.PlaybackSmokeSupport;

namespace BiliFluent.Mpv.RelayCheck;

/// <summary>Measures thread CPU milliseconds per played second with paced local DASH-like streams.</summary>
internal static partial class CpuCostSmoke
{
    private const int Width = 1920;
    private const int Height = 1280;
    private const double DurationSeconds = 120;
    private const long CacheBytes = 64 * 1024 * 1024;
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private static readonly string[] CadenceProperties = ["display-fps", "estimated-display-fps", "estimated-vf-fps", "container-fps", "vsync-ratio", "vsync-jitter", "avsync", "video-sync", "current-vo", "current-gpu-context"];

    internal static Task RunAsync(Report report, Dictionary<string, string> options)
    {
        if (!OperatingSystem.IsWindows() || !options.TryGetValue("dll", out var dll) || !File.Exists(dll)
            || !options.TryGetValue("media", out var media) || !options.TryGetValue("out", out var output)
            || !options.TryGetValue("lock", out var lease))
        {
            report.Check("cpu-cost: Windows, dll=, media=, out=, and lock= are required", false);
            return Task.CompletedTask;
        }

        Settings settings;
        try { settings = ReadSettings(options); }
        catch (Exception ex) when (ex is ArgumentException or FormatException or OverflowException)
        {
            report.Check("cpu-cost: unsupported sample, variant, or pass", false);
            return Task.CompletedTask;
        }

        var directory = Path.Combine(output, settings.Key);
        Directory.CreateDirectory(directory);
        if (File.Exists(Path.Combine(directory, "result.json")))
        {
            report.Check("cpu-cost: this pass already has data; choose a new pass", false);
            return Task.CompletedTask;
        }

        var row = new CaseResult
        {
            Key = settings.Key, Sample = settings.Sample, Variant = settings.Variant, Pass = settings.Pass,
            StartedUtc = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture),
        };
        try
        {
            VerifyLease(lease, settings.Key);
            row.Exclusive = true;
            Thread.CurrentThread.Name ??= "cpu-cost-controller";
            var video = File.ReadAllBytes(Path.Combine(media, settings.Sample + ".m4s"));
            var audio = File.ReadAllBytes(Path.Combine(media, "audio.m4a"));
            row.Environment["runtime"] = RuntimeInformation.FrameworkDescription;
            row.Environment["os-version"] = Environment.OSVersion.Version.ToString();
            row.Environment["video-bytes"] = video.Length.ToString(CultureInfo.InvariantCulture);
            row.Environment["audio-bytes"] = audio.Length.ToString(CultureInfo.InvariantCulture);
            row.Environment["duration-seconds"] = DurationSeconds.ToString(CultureInfo.InvariantCulture);
            row.Environment["video-average-bps"] = Number(video.Length * 8 / DurationSeconds);
            row.Environment["audio-average-bps"] = Number(audio.Length * 8 / DurationSeconds);
            row.Environment["upstream-rate-multiple"] = "4";
            row.Environment["sample-period-ms"] = "250";
            row.Environment["thread-enumeration-period-ms"] = "1000; retained handles include exited threads";
            row.Environment["unnamed-thread-attribution"] = "NtQueryInformationThread class 9 start address matched to process module ranges; unmatched addresses stay unknown";
            row.Environment["diagnostic-cache-node-period-ms"] = settings.Variant == "node-off" ? "disabled (probe-cost control); application observations unchanged" : "1000; separate from application property observations";
            row.Environment["reported-cost-basis"] = "raw process and per-group CPU; playback-and-probe excludes only synthetic upstream and window message pump; probe-control delta is not subtracted";
            row.Environment["measurement-revision"] = "2: cached module ranges, no JSON serialization or percentile calculation inside timed windows";
            Persist(row, directory);
            RunCase(report, settings, dll, video, audio, lease, row, directory);
            row.Status = "complete";
            report.Check("cpu-cost: " + settings.Key + " complete", true);
        }
        catch (Exception ex)
        {
            row.Status = "halted";
            // File/native exceptions can contain private paths; retain only intentional stop reasons.
            row.Failure = ex is InvalidOperationException ? ex.Message : ex.GetType().Name;
            report.Check("cpu-cost: " + settings.Key + " halted", false, row.Failure);
        }
        finally
        {
            row.EndedUtc = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);
            Persist(row, directory);
        }

        return Task.CompletedTask;
    }

    private static void RunCase(Report report, Settings settings, string dll, byte[] video, byte[] audio,
        string lease, CaseResult row, string directory)
    {
        using var upstream = new PacedUpstream(video, audio, DurationSeconds);
        var roles = new ThreadRoles();
        var relay = settings.Variant == "direct" ? null : LoopbackMediaRelay.Start(new() { VerifyTls = true }, roles.RelayLogger);
        try
        {
            using var storage = settings.Variant == "danmaku" ? new DanmakuStorage() : null;
            var ass = storage is not null ? PrepareDanmaku(directory, row, storage) : null;
            using var window = new OffscreenWindow(Width, Height);
            // The constructor has read back physical window/client rectangles and rejected desktop intersection.
            row.WindowRectangle = window.WindowRectangle;
            row.DesktopRectangle = window.DesktopRectangle;
            row.Environment["remote-desktop-session-at-start"] = GetSystemMetrics(0x1000) != 0 ? "yes" : "no";
            using var player = new CpuCostPlayer(dll, settings, window, roles);
            using var threads = new ThreadCpuSampler(roles);
            var videoUrl = relay?.Register("cpu-video", new() { Upstreams = [new(upstream.VideoUrl, "synthetic-video")] }) ?? upstream.VideoUrl;
            var audioUrl = relay?.Register("cpu-audio", new() { Upstreams = [new(upstream.AudioUrl, "synthetic-audio")] }) ?? upstream.AudioUrl;
            var samples = new List<PlaybackSample>();
            row.Samples = samples;
            var origin = Stopwatch.GetTimestamp();
            row.ClockOriginUtc = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);
            using var gpu = new GpuEngineSampler(origin, row);
            row.Environment["gpu-counter-path"] = gpu.CounterPath;
            row.Environment["gpu-counter-method"] = "PDH English per-process GPU Engine wildcard; 1 Hz; sum instance percentages by engine type; dedicated harness-gpu-counters thread";
            var nextCacheRead = 1d;
            var before = TakeSnapshot(player, threads, upstream, relay, origin);
            row.ThreadInventory = before.Threads;
            player.Load(videoUrl, audioUrl, ass);
            if (settings.Variant == "cadence")
            {
                RunCadence(report, player, settings, window, threads, upstream, relay, row, lease, origin);
                return;
            }
            Snapshot? full = null;
            var lastEnumeration = before.WallSeconds;
            while (Stopwatch.GetElapsedTime(origin).TotalSeconds < 70)
            {
                Thread.Sleep(250);
                ReadCacheOnSchedule(player, settings, row, origin, ref nextCacheRead);
                if (Stopwatch.GetElapsedTime(origin).TotalSeconds - lastEnumeration >= 1)
                {
                    threads.Discover();
                    lastEnumeration = Stopwatch.GetElapsedTime(origin).TotalSeconds;
                }

                var sample = player.Sample(origin, upstream, relay);
                samples.Add(sample);
                if (player.Failure is { } failure) throw new InvalidOperationException(failure);
                if (sample.Position is > 1 && sample.CoreIdle == false)
                {
                    if (sample.CacheEof) throw new InvalidOperationException("The synthetic stream reached EOF before its forward cache cap.");
                    if (sample.CacheIdle && (sample.ForwardCacheSeconds is >= 59.5 || sample.ForwardBytes >= CacheBytes * 0.95))
                    {
                        full = TakeSnapshot(player, threads, upstream, relay, origin);
                        row.ThreadInventory = full.Threads;
                        row.CacheBoundary = sample.ForwardCacheSeconds >= 59.5 ? "60-second readahead cap" : "64-MiB packet cap";
                        break;
                    }
                }
            }

            if (full is null) throw new InvalidOperationException("The forward cache did not reach either configured cap within 70 seconds.");
            CaptureEnvironment(player, window, row);
            VerifyOutput(player, settings, row);
            if (!threads.HasNamedMpvThreads()) throw new InvalidOperationException("GetThreadDescription did not expose named mpv threads; functional grouping requires a decision.");
            var steadyStart = full;
            while (Stopwatch.GetElapsedTime(origin).TotalSeconds - steadyStart.WallSeconds < 30)
            {
                Thread.Sleep(250);
                ReadCacheOnSchedule(player, settings, row, origin, ref nextCacheRead);
                VerifyLease(lease, settings.Key);
                if (Stopwatch.GetElapsedTime(origin).TotalSeconds - lastEnumeration >= 1)
                {
                    threads.Discover();
                    lastEnumeration = Stopwatch.GetElapsedTime(origin).TotalSeconds;
                }

                var sample = player.Sample(origin, upstream, relay);
                samples.Add(sample);
                if (player.Failure is { } failure) throw new InvalidOperationException(failure);
                if (sample.CacheEof) throw new InvalidOperationException("The synthetic stream reached cache EOF during the steady window.");
                if (sample.PausedForCache || sample.CoreIdle == true) row.SteadyInterrupted = true;
            }

            var after = TakeSnapshot(player, threads, upstream, relay, origin);
            row.ThreadInventory = after.Threads;
            row.Phases.Add(Finish("fill", before, full, settings));
            row.Phases.Add(Finish("steady", steadyStart, after, settings));
            CaptureGpu(gpu, row);
            row.MissingThreads = threads.Errors;
            CaptureEnvironment(player, window, row);
            VerifyOutput(player, settings, row);
            VerifyLease(lease, settings.Key);
            window.Verify();
            foreach (var phase in row.Phases)
            {
                report.Note(FormattableString.Invariant($"CPU_COST key={settings.Key} phase={phase.Name} played-s={phase.PlayedSeconds:0.000} process-ms-per-s={phase.ProcessMsPerSecond:0.000} playback-and-probe-ms-per-s={phase.PlaybackAndProbeMsPerSecond:0.000} thread-sum-gap-percent={phase.ThreadSumGapPercent:0.000} comparable={phase.Comparable}"));
            }

            report.Check("cpu-cost: " + settings.Key + " steady window has uninterrupted playback", !row.SteadyInterrupted);
        }
        finally
        {
            if (relay is not null) relay.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }

    private static void RunCadence(Report report, CpuCostPlayer player, Settings settings, OffscreenWindow window,
        ThreadCpuSampler threads, PacedUpstream upstream, LoopbackMediaRelay? relay, CaseResult row, string lease, long origin)
    {
        while (player.GetNumber("time-pos") is not > 0.1 || player.GetFlag("core-idle") != false)
        {
            if (player.Failure is { } failure) throw new InvalidOperationException(failure);
            if (Stopwatch.GetElapsedTime(origin).TotalSeconds > 60) throw new InvalidOperationException("The cadence check did not start playback within 60 seconds.");
            Thread.Sleep(250);
        }

        CaptureEnvironment(player, window, row);
        VerifyOutput(player, settings, row);
        var before = TakeSnapshot(player, threads, upstream, relay, origin);
        var nextRead = Math.Floor(before.WallSeconds) + 1;
        while (Stopwatch.GetElapsedTime(origin).TotalSeconds - before.WallSeconds < 30)
        {
            Thread.Sleep(250);
            VerifyLease(lease, settings.Key);
            var sample = player.Sample(origin, upstream, relay);
            row.Samples.Add(sample);
            if (player.Failure is { } failure) throw new InvalidOperationException(failure);
            if (Stopwatch.GetElapsedTime(origin).TotalSeconds < nextRead) continue;
            row.DiagnosticCacheReads.Add(player.ReadDiagnosticCache(origin));
            row.CadenceSamples.Add(new(sample.WallSeconds, sample.Position, sample.Drops,
                CadenceProperties.ToDictionary(property => property, player.GetString, StringComparer.Ordinal)));
            threads.Discover();
            nextRead = Math.Floor(Stopwatch.GetElapsedTime(origin).TotalSeconds) + 1;
        }

        var after = TakeSnapshot(player, threads, upstream, relay, origin);
        row.ThreadInventory = after.Threads;
        row.Phases.Add(Finish("cadence", before, after, settings));
        row.MissingThreads = threads.Errors;
        CaptureEnvironment(player, window, row);
        report.Note(FormattableString.Invariant($"CADENCE key={settings.Key} samples={row.CadenceSamples.Count} played-s={after.Position - before.Position:0.000} frame-drop-delta={row.Phases[0].Drops.FrameDrop}"));
        report.Check("cpu-cost: cadence properties recorded without changing playback parameters", true);
    }

    private static void CaptureGpu(GpuEngineSampler gpu, CaseResult row)
    {
        row.GpuSamples = gpu.Copy();
        foreach (var phase in row.Phases) phase.Gpu = MeasureGpu(row.GpuSamples, phase.StartWallSeconds, phase.EndWallSeconds);
    }

    private static void ReadCacheOnSchedule(CpuCostPlayer player, Settings settings, CaseResult row, long origin, ref double nextRead)
    {
        if (settings.Variant == "node-off") return;
        var elapsed = Stopwatch.GetElapsedTime(origin).TotalSeconds;
        if (elapsed < nextRead) return;
        row.DiagnosticCacheReads.Add(player.ReadDiagnosticCache(origin));
        // One read per elapsed second, never burst to catch up after a delayed controller iteration.
        nextRead = Math.Floor(Stopwatch.GetElapsedTime(origin).TotalSeconds) + 1;
    }

    private static void VerifyLease(string lease, string key)
    {
        if (!File.ReadAllText(Path.Combine(lease, "owner")).StartsWith("cpucost " + key + " ", StringComparison.Ordinal))
            throw new InvalidOperationException("The exclusive smoke lease does not belong to this pass.");
    }

    private static void VerifyOutput(CpuCostPlayer player, Settings settings, CaseResult row)
    {
        var hwdec = player.GetString("hwdec-current");
        if (player.GetString("current-vo") != "gpu-next" || player.GetNumber("estimated-vf-fps") is not > 0
            || player.GetNumber("osd-width") != Width || player.GetNumber("osd-height") != Height)
            throw new InvalidOperationException("The 1920x1280 offscreen gpu-next video contract was not met.");
        if (settings.Variant == "software" ? hwdec != "no" : hwdec is null or "no")
            throw new InvalidOperationException("The requested hardware/software decoding was not active: hwdec-current=" + (hwdec ?? "unavailable"));
        if (settings.Variant == "copy" && hwdec != "d3d11va-copy")
            throw new InvalidOperationException("The requested d3d11va-copy decoder was not active.");
        var expected = ExpectedMedia(settings.Sample);
        if (player.GetNumber("video-params/w") != expected.Width || player.GetNumber("video-params/h") != expected.Height
            || player.GetNumber("container-fps") is not { } fps || Math.Abs(fps - expected.Fps) > 0.1
            || player.GetString("video-format") != expected.Codec)
            throw new InvalidOperationException("The synthetic source codec, dimensions, or frame rate did not match its sample.");
        if (settings.Variant == "wasapi" && (player.GetString("current-ao") != "wasapi" || player.GetString("mute") != "yes"))
            throw new InvalidOperationException("Muted real WASAPI output was not available.");
        row.HardwareVerified = settings.Variant != "software";
    }

    private static void CaptureEnvironment(CpuCostPlayer player, OffscreenWindow window, CaseResult row)
    {
        foreach (var property in new[] { "mpv-version", "current-vo", "current-ao", "hwdec-current", "video-codec", "video-format", "container-fps", "estimated-vf-fps",
            "video-params/w", "video-params/h", "osd-width", "osd-height", "video-sync", "display-fps", "options/profile", "options/scale", "options/dscale",
            "options/cscale", "options/load-scripts", "options/demuxer-max-bytes", "options/demuxer-max-back-bytes", "options/demuxer-readahead-secs",
            "sid", "secondary-sid", "secondary-sub-visibility", "mute", "options/cache-secs" })
            row.Environment[property] = player.GetString(property);
        row.Environment["desktop-refresh-hz"] = Number(window.DesktopHertz);
        row.Environment["remote-desktop-session"] = GetSystemMetrics(0x1000) != 0 ? "yes" : "no";
        row.Environment["window-contract"] = "WS_POPUP; WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE; SW_SHOWNOACTIVATE; 1920x1280 physical pixels; outside virtual desktop";
        row.Environment["observation-processing"] = player.Observing ? "production MpvClient event loop, node reader, cache DTO, managed callbacks; no WinUI" : "no property registrations; native event loop retained";
    }

    private static Settings ReadSettings(Dictionary<string, string> options)
    {
        var sample = options.GetValueOrDefault("sample", "A");
        var variant = options.GetValueOrDefault("variant", "baseline");
        var pass = int.Parse(options.GetValueOrDefault("pass", "1"), CultureInfo.InvariantCulture);
        if (sample is not ("A" or "B" or "C" or "D" or "E" or "B-high" or "D-low" or "E120")
            || variant is not ("baseline" or "copy" or "software" or "direct" or "observe-off" or "danmaku" or "fast" or "wasapi" or "node-off" or "bilinear" or "cadence")
            || (variant == "node-off" && sample is not ("A" or "B"))
            || (variant == "bilinear" && sample is not ("C" or "D"))
            || (variant == "cadence" && sample != "B")
            || pass is < 1 or > 99) throw new ArgumentException("Unsupported CPU measurement settings.");
        return new(sample, variant, pass);
    }

    private static (int Width, int Height, int Fps, string Codec) ExpectedMedia(string sample)
        => (sample is "A" or "B" or "B-high" ? 1920 : 3840, sample is "A" or "B" or "B-high" ? 1080 : 2160,
            sample is "A" or "C" ? 30 : sample == "E120" ? 120 : 60, sample is "E" or "E120" ? "hevc" : "h264");

    private static string? Number(double? value) => value?.ToString("0.000000", CultureInfo.InvariantCulture);

    private static void Persist(CaseResult row, string directory)
    {
        var temporary = Path.Combine(directory, "result.tmp.json");
        File.WriteAllText(temporary, JsonSerializer.Serialize(row, JsonOptions));
        File.Move(temporary, Path.Combine(directory, "result.json"), true);
    }

    private sealed record Settings(string Sample, string Variant, int Pass)
    {
        internal string Key => FormattableString.Invariant($"{Sample}-{Variant}-p{Pass}");
    }

    private sealed record CadencePoint(double WallSeconds, double? Position, DropCounters Drops, Dictionary<string, string?> Properties);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int GetSystemMetrics(int index);

    private sealed class CaseResult
    {
        public string Key { get; set; } = string.Empty;
        public string Sample { get; set; } = string.Empty;
        public string Variant { get; set; } = string.Empty;
        public int Pass { get; set; }
        public string StartedUtc { get; set; } = string.Empty;
        public string? EndedUtc { get; set; }
        public string? ClockOriginUtc { get; set; }
        public Rectangle? WindowRectangle { get; set; }
        public Rectangle? DesktopRectangle { get; set; }
        public string Status { get; set; } = "in-progress";
        public string? Failure { get; set; }
        public bool Exclusive { get; set; }
        public bool HardwareVerified { get; set; }
        public bool SteadyInterrupted { get; set; }
        public string? CacheBoundary { get; set; }
        public Dictionary<string, string?> Environment { get; set; } = new(StringComparer.Ordinal);
        public List<PhaseResult> Phases { get; set; } = [];
        public List<PlaybackSample> Samples { get; set; } = [];
        public List<CacheDiagnostic> DiagnosticCacheReads { get; set; } = [];
        public List<CadencePoint> CadenceSamples { get; set; } = [];
        public List<GpuPoint> GpuSamples { get; set; } = [];
        public List<string> MissingThreads { get; set; } = [];
        public List<ThreadPoint> ThreadInventory { get; set; } = [];
        public int DanmakuInputCount { get; set; }
        public int DanmakuEventCount { get; set; }
    }
}
