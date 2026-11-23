// Copyright (c) BiliFluent. All rights reserved.

using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Richasy.MpvKernel.Relay;
using static BiliFluent.Mpv.RelayCheck.PlaybackSmokeSupport;

namespace BiliFluent.Mpv.RelayCheck;

internal static partial class CpuCostSmoke
{
    private static readonly string[] StallFontOptions = ["sub-font-provider", "sub-fonts-dir", "sub-ass-shaper", "sub-ass-hinting", "sub-ass-override",
        "secondary-sub-ass-override", "sub-ass-prune-delay", "sub-ass-vsfilter-aspect-compat"];

    internal static Task RunDanmakuStallAsync(Report report, Dictionary<string, string> options)
    {
        var arm = options.GetValueOrDefault("arm", "baseline");
        if (!OperatingSystem.IsWindows() || arm is not ("baseline" or "none" or "warmup" or "font"))
        {
            report.Check("danmaku-stall: Windows and a supported arm are required", false);
            return Task.CompletedTask;
        }

        var directory = options["out"];
        Directory.CreateDirectory(directory);
        var result = new StallResult { Arm = arm, Session = ReadCoreSession(), StartedUtc = DateTimeOffset.UtcNow };
        StallProbe? probe = null;
        try
        {
            VerifyStallLease(options["lock"]);
            result.Exclusive = true;
            using var storage = new DanmakuStorage();
            var generated = new CaseResult();
            var ass = options.TryGetValue("ass", out var supplied)
                ? File.ReadAllText(supplied) : File.ReadAllText(PrepareDanmaku(directory, generated, storage));
            result.InputAssSha256 = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(ass)));
            result.DanmakuEventCount = ass.Split('\n').Count(line => line.StartsWith("Dialogue:", StringComparison.Ordinal));
            if (arm == "font") ass = ass.Replace("Microsoft YaHei UI", "Microsoft YaHei", StringComparison.Ordinal);
            if (arm == "warmup") ass = AddStallWarmup(ass);
            File.WriteAllText(Path.Combine(directory, "danmaku.ass"), ass, new UTF8Encoding(true));
            File.WriteAllText(storage.File, ass, new UTF8Encoding(true));
            var media = options["media"];
            using var upstream = new PacedUpstream(File.ReadAllBytes(Path.Combine(media, "B.m4s")),
                File.ReadAllBytes(Path.Combine(media, "audio.m4a")), DurationSeconds);
            var roles = new ThreadRoles();
            var relay = LoopbackMediaRelay.Start(new() { VerifyTls = true }, roles.RelayLogger);
            try
            {
                using var window = new OffscreenWindow(Width, Height);
                var settings = new Settings("B", "danmaku", 1);
                using var player = new CpuCostPlayer(options["dll"], settings, window, roles, new Dictionary<string, string>
                {
                    ["msg-level"] = "all=v", ["log-file"] = Path.Combine(directory, "mpv.log"),
                });
                using var threads = new ThreadCpuSampler(roles);
                var video = relay.Register("cpu-video", new() { Upstreams = [new(upstream.VideoUrl, "synthetic-video")] });
                var audio = relay.Register("cpu-audio", new() { Upstreams = [new(upstream.AudioUrl, "synthetic-audio")] });
                var loadStartedTicks = Stopwatch.GetTimestamp();
                player.Load(video, audio, arm == "none" ? null : storage.File, paused: true);
                var loadStart = Stopwatch.GetTimestamp();
                while (player.GetNumber("video-params/w") is null)
                {
                    if (player.Failure is { } failure) throw new InvalidOperationException(failure);
                    if (Stopwatch.GetElapsedTime(loadStart).TotalSeconds > 20) throw new InvalidOperationException("Paused media load timed out.");
                    Thread.Sleep(20);
                }
                if (arm == "warmup")
                {
                    var warmStart = Stopwatch.GetTimestamp();
                    player.SeekPaused(61);
                    Thread.Sleep(750);
                    player.CaptureWindow(Path.Combine(directory, "warmup.png"));
                    player.SeekPaused(0);
                    result.WarmupMs = Stopwatch.GetElapsedTime(warmStart).TotalMilliseconds;
                }
                result.Threads = threads.Capture();
                var environment = new CaseResult();
                CaptureEnvironment(player, window, environment);
                result.Environment = environment.Environment;
                result.FontOptions = StallFontOptions
                    .ToDictionary(name => name, name => player.GetString("options/" + name), StringComparer.Ordinal);
                // Font provider and directory are deliberately not set in any arm.
                using var activeProbe = new StallProbe(player, directory, loadStartedTicks);
                probe = activeProbe;
                probe.Start();
                player.SetPaused(false);
                var started = Stopwatch.GetTimestamp();
                while (probe.Position is not >= 60)
                {
                    if (probe.Failure is not null) throw new InvalidOperationException(probe.Failure);
                    if (player.Failure is { } failure) throw new InvalidOperationException(failure);
                    if (Stopwatch.GetElapsedTime(started).TotalSeconds > 100) throw new InvalidOperationException("Playback did not reach 60 seconds within 100 seconds.");
                    VerifyStallLease(options["lock"]);
                    Thread.Sleep(100);
                }
                probe.Dispose();
                if (probe.Failure is not null) throw new InvalidOperationException(probe.Failure);
                result.Probes = probe.Reads;
                result.Stalls = probe.Stalls;
                result.Threads = threads.Capture();
                VerifyOutput(player, settings, environment);
                CaptureEnvironment(player, window, environment);
                window.Verify();
                result.Environment["final-time-pos"] = Number(player.GetNumber("time-pos"));
                result.Environment["final-cache-seconds"] = Number(player.GetNumber("demuxer-cache-duration"));
                result.Environment["final-frame-drop-count"] = player.GetCounter("frame-drop-count")?.ToString(CultureInfo.InvariantCulture);
                result.Status = "complete";
            }
            finally { relay.DisposeAsync().AsTask().GetAwaiter().GetResult(); }
            report.Check("danmaku-stall: " + arm + " played 0 to 60 seconds", true);
        }
        catch (Exception ex)
        {
            result.Failure = ex is InvalidOperationException ? ex.Message : ex.GetType().Name;
            report.Check("danmaku-stall: " + arm + " failed", false, result.Failure);
        }
        finally
        {
            probe?.Dispose();
            if (probe is not null) { result.Probes = probe.Reads; result.Stalls = probe.Stalls; }
            result.EndedUtc = DateTimeOffset.UtcNow;
            File.WriteAllText(Path.Combine(directory, "result.json"), JsonSerializer.Serialize(result, JsonOptions));
        }
        return Task.CompletedTask;
    }

    private static void VerifyStallLease(string lease)
    {
        if (!File.ReadAllText(Path.Combine(lease, "owner")).StartsWith("dmstall ", StringComparison.Ordinal))
            throw new InvalidOperationException("The exclusive smoke lease does not belong to dmstall.");
    }

    private static string AddStallWarmup(string ass)
    {
        // Keep the same ASS decoder/renderer and font/glyph cache across the paused seek back to zero.
        // The extra event is beyond the measured interval, so measured frames are unchanged.
        var characters = ass.Where(character => character is >= '\u4e00' and <= '\u9fff').Distinct().Order().ToArray();
        var sizes = Regex.Matches(ass, @"\\fs([0-9.]+)").Select(match => match.Groups[1].Value).Distinct(StringComparer.Ordinal).ToArray();
        var builder = new StringBuilder(ass.TrimEnd()).AppendLine();
        foreach (var size in sizes)
            foreach (var chunk in characters.Chunk(60))
                builder.Append("Dialogue: 0,0:01:01.00,0:01:03.00,Danmaku,,0,0,0,,{\\an7\\pos(0,0)\\fs").Append(size).Append('}').Append(chunk).AppendLine();
        return builder.ToString();
    }

    private sealed class StallResult
    {
        public string Arm { get; init; } = string.Empty;
        public string Status { get; set; } = "failed";
        public string? Failure { get; set; }
        public DateTimeOffset StartedUtc { get; init; }
        public DateTimeOffset EndedUtc { get; set; }
        public CoreSession Session { get; init; } = null!;
        public bool Exclusive { get; set; }
        public string InputAssSha256 { get; set; } = string.Empty;
        public int DanmakuEventCount { get; set; }
        public double? WarmupMs { get; set; }
        public Dictionary<string, string?> Environment { get; set; } = [];
        public Dictionary<string, string?> FontOptions { get; set; } = [];
        public List<ThreadPoint> Threads { get; set; } = [];
        public List<StallRead> Probes { get; set; } = [];
        public List<StallCapture> Stalls { get; set; } = [];
    }
}
