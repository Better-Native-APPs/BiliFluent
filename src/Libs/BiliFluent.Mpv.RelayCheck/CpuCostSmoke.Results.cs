// Copyright (c) BiliFluent. All rights reserved.

using System.Diagnostics;
using Richasy.MpvKernel.Relay;

namespace BiliFluent.Mpv.RelayCheck;

internal static partial class CpuCostSmoke
{
    private static Snapshot TakeSnapshot(CpuCostPlayer player, ThreadCpuSampler threads, PacedUpstream upstream,
        LoopbackMediaRelay? relay, long origin)
    {
        var started = Stopwatch.GetTimestamp();
        var sample = player.Sample(origin, upstream, relay);
        var points = threads.Capture();
        if (!GetProcessTimes(GetCurrentProcess(), out _, out _, out var kernel, out var user))
            throw new InvalidOperationException("GetProcessTimes failed for this process.");
        return new(Stopwatch.GetElapsedTime(origin).TotalSeconds, sample.Position ?? 0, (kernel + user) / 10000d,
            points, sample, player.PositionNotifications, player.CacheNotifications, player.OtherNotifications,
            GC.GetTotalPauseDuration().TotalMilliseconds, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
    }

    private static PhaseResult Finish(string name, Snapshot before, Snapshot after, Settings settings)
    {
        var played = after.Position - before.Position;
        if (played <= 0) throw new InvalidOperationException("A measurement phase did not advance playback time.");
        var initial = before.Threads.ToDictionary(thread => (thread.Id, thread.Created));
        var threads = new List<ThreadCost>();
        foreach (var point in after.Threads)
        {
            initial.TryGetValue((point.Id, point.Created), out var previous);
            var kernel = Math.Max(0, point.KernelMs - (previous?.KernelMs ?? 0));
            var user = Math.Max(0, point.UserMs - (previous?.UserMs ?? 0));
            threads.Add(new(point.Id, point.Created, point.Name, point.Group, kernel, user, (kernel + user) / played, point.Exited));
        }

        var process = after.ProcessCpuMs - before.ProcessCpuMs;
        var grouped = threads.GroupBy(thread => thread.Group).OrderBy(group => group.Key, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Sum(thread => thread.KernelMs + thread.UserMs) / played, StringComparer.Ordinal);
        var harness = threads.Where(thread => thread.Group.StartsWith("harness-", StringComparison.Ordinal)).Sum(thread => thread.KernelMs + thread.UserMs);
        var drops = after.Sample.Drops.Minus(before.Sample.Drops);
        var fps = after.Sample.EstimatedFps ?? ExpectedMedia(settings.Sample).Fps;
        var threshold = Math.Max(3, played * fps * 0.01);
        var issues = new List<string>();
        if (drops.FrameDrop is null || drops.VoDelayed is null || drops.DecoderDrop is null) issues.Add("drop-counter-unavailable");
        if (drops.FrameDrop > threshold || drops.VoDelayed > threshold || drops.DecoderDrop > threshold) issues.Add("more-than-one-percent-dropped-or-delayed-frames");
        if (name == "steady" && Math.Abs((after.WallSeconds - before.WallSeconds) - played) > 1.5) issues.Add("playback-wall-clock-divergence");
        var residual = process - threads.Sum(thread => thread.KernelMs + thread.UserMs);
        return new(name, before.WallSeconds, after.WallSeconds, played, process, process / played,
            Math.Max(0, process - harness) / played, grouped, residual, drops, issues.Count == 0, issues,
            after.Sample.UpstreamVideoBytes - before.Sample.UpstreamVideoBytes,
            after.Sample.UpstreamAudioBytes - before.Sample.UpstreamAudioBytes,
            after.Sample.RelayVideoBytes - before.Sample.RelayVideoBytes,
            after.Sample.RelayAudioBytes - before.Sample.RelayAudioBytes,
            before.Sample.ForwardCacheSeconds, after.Sample.ForwardCacheSeconds, before.Sample.ForwardBytes, after.Sample.ForwardBytes,
            after.PositionNotifications - before.PositionNotifications, after.CacheNotifications - before.CacheNotifications,
            after.OtherNotifications - before.OtherNotifications, after.GcPauseMs - before.GcPauseMs,
            Math.Max(before.CaptureMs, after.CaptureMs), threads.OrderByDescending(thread => thread.MsPerSecond).ToList());
    }

    private sealed record Snapshot(double WallSeconds, double Position, double ProcessCpuMs, List<ThreadPoint> Threads,
        PlaybackSample Sample, long PositionNotifications, long CacheNotifications, long OtherNotifications, double GcPauseMs, double CaptureMs);

    private sealed record ThreadCost(uint Id, long Created, string Name, string Group, double KernelMs, double UserMs, double MsPerSecond, bool Exited);

    private sealed record PhaseResult(string Name, double StartWallSeconds, double EndWallSeconds, double PlayedSeconds,
        double ProcessCpuMs, double ProcessMsPerSecond, double ApplicationMsPerSecond, Dictionary<string, double> Groups,
        double UnaccountedProcessCpuMs, DropCounters Drops, bool Comparable, List<string> ComparabilityIssues,
        long UpstreamVideoBytes, long UpstreamAudioBytes, long RelayVideoBytes, long RelayAudioBytes,
        double? BeforeForwardCacheSeconds, double? AfterForwardCacheSeconds, long? BeforeForwardBytes, long? AfterForwardBytes,
        long PositionNotifications, long CacheNotifications, long OtherNotifications, double GcPauseMs, double MaximumSnapshotMs, List<ThreadCost> Threads);
}
