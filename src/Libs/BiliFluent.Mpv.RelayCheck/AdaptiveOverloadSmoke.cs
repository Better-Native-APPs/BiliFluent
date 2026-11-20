// Copyright (c) BiliFluent. All rights reserved.

using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using static BiliFluent.Mpv.RelayCheck.PlaybackSmokeSupport;

namespace BiliFluent.Mpv.RelayCheck;

/// <summary>Separates decoder/rendering overload from presentation-only frame loss.</summary>
internal static class AdaptiveOverloadSmoke
{
    private static readonly string[] Counters = ["frame-drop-count", "decoder-frame-drop-count", "vo-delayed-frame-count", "mistimed-frame-count"];
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    internal static async Task RunAsync(Report report, Dictionary<string, string> options)
    {
        if (!OperatingSystem.IsWindows() || !HasFile(options, "dll") || !HasFile(options, "stable") || !HasFile(options, "stress")
            || !HasFile(options, "limited") || !options.TryGetValue("out", out var output) || !options.TryGetValue("lock", out var lease))
        {
            report.Check("abr-overload: Windows, dll=, stable=, stress=, limited=, out=, and lock= are required", false);
            return;
        }

        var rows = new List<CaseResult>();
        try
        {
            var owner = await File.ReadAllTextAsync(Path.Combine(lease, "owner")).ConfigureAwait(false);
            if (!owner.StartsWith("abrcap overload-smoke ", StringComparison.Ordinal))
                throw new InvalidOperationException("The exclusive smoke lease does not belong to this check.");
            Directory.CreateDirectory(output);
            using var window = new OffscreenWindow();
            var cases = new List<string> { "stable", "stress", "limited" };
            if (HasFile(options, "shader")) cases.Add("render");
            foreach (var name in cases)
            {
                var row = await RunCaseAsync(options["dll"], options[name == "render" ? "stable" : name], name, window,
                    options.GetValueOrDefault("shader")).ConfigureAwait(false);
                rows.Add(row);
                await File.WriteAllTextAsync(Path.Combine(output, "result.json"), JsonSerializer.Serialize(rows, JsonOptions)).ConfigureAwait(false);
                report.Note(FormattableString.Invariant($"ABR_CLOCK case={name} current-ao={row.Ao} aid={row.Aid} video-sync={row.VideoSync} audio-pts-before={row.ClockBefore:0.######} audio-pts-after={row.ClockAfter:0.######} advancing={row.ClockAdvancing.ToString().ToLowerInvariant()}"));
                report.Check("abr-overload: " + name + " has adequate cache and steady playback", row.ValidWindow);
                var drops = row.Deltas;
                report.Note(FormattableString.Invariant($"ABR_OVERLOAD case={name} seconds=10 width={row.Width} height={row.Height} fps={row.Fps:0.###} speed={row.Speed:0.###} codec={row.Codec} hwdec={row.Hwdec} threads={(name == "stress" ? "1" : "auto")} vo={row.Vo} ao={row.Ao} frame-drop={Text(drops[0])} decoder-drop={Text(drops[1])} vo-delayed={Text(drops[2])} mistimed={Text(drops[3])} frame-pct={Percent(drops[0], row.ExpectedFrames)} decoder-pct={Percent(drops[1], row.ExpectedFrames)} vo-delayed-pct={Percent(drops[2], row.ExpectedFrames)} mistimed-pct={Percent(drops[3], row.ExpectedFrames)} decoder-or-render-candidate={row.Overload.ToString().ToLowerInvariant()}"));
                foreach (var sample in row.Samples.Where(sample => sample.Seconds == 0 || sample == row.Samples[^1]))
                    report.Note(FormattableString.Invariant($"ABR_SIGNALS case={name} seconds={sample.Seconds:0.###} estimated-vf-fps={Number(sample.VfFps)} avsync={Number(sample.AvSync)} display-fps={Number(sample.DisplayFps)} estimated-display-fps={Number(sample.EstimatedDisplayFps)} vo-fresh-last-ns={Number(sample.RenderNanoseconds)}"));
                report.Note(FormattableString.Invariant($"ABR_SUMMARY case={name} expected-frames={row.ExpectedFrames:0.###} vf-fps-median={Number(row.VfFpsMedian)} vf-fps-max-abs={Number(row.VfFpsMaxAbsolute)} avsync-median={Number(row.AvSyncMedian)} avsync-max-abs={Number(row.AvSyncMaxAbsolute)}"));
                report.Check("abr-overload: " + name + " drop counters are readable", drops[0] is not null && drops[1] is not null);
                if (name != "render") report.Check("abr-overload: " + name + " candidate matches its expected load", row.ValidWindow && row.Overload == (name == "stress"));
                window.Verify();
            }
        }
        catch (Exception ex)
        {
            // Native loader and I/O messages may contain private local paths.
            report.Check("abr-overload: halted", false, ex is InvalidOperationException ? ex.Message : ex.GetType().Name);
        }
    }

    private static async Task<CaseResult> RunCaseAsync(string dll, string source, string name, OffscreenWindow window, string? shader)
    {
        using var mpv = new NativeMpv(dll);
        foreach (var (key, value) in new (string, string)[]
        {
            ("config", "no"), ("load-scripts", "no"), ("terminal", "no"), ("msg-level", "all=no"),
            ("vo", "gpu-next"), ("gpu-api", "d3d11"), ("hwdec", name == "stress" ? "no" : "auto"), ("vd-lavc-threads", name == "stress" ? "1" : "0"),
            ("ao", "null"), ("ao-null-untimed", "no"), ("aid", "auto"), ("mute", "yes"), ("video-sync", "audio"),
            ("framedrop", "decoder+vo"), ("speed", "1"), ("cache", "yes"), ("demuxer-readahead-secs", "60"),
            ("demuxer-max-bytes", "128MiB"), ("cache-pause-wait", "3"), ("keep-open", "yes"), ("idle", "yes"), ("ytdl", "no"),
            ("wid", window.Handle.ToString(CultureInfo.InvariantCulture)),
        }) mpv.SetOption(key, value);
        if (name == "render" && shader is not null) mpv.SetOption("glsl-shaders", shader.Replace('\\', '/'));
        mpv.Initialize();
        RequireSuccess(mpv.Command("loadfile", source, "replace").Error, "loadfile");
        var ready = Stopwatch.StartNew();
        while (mpv.GetNumber("time-pos") is not > 0.1 || mpv.GetString("core-idle") != "no")
        {
            if (ready.Elapsed.TotalSeconds >= 15) throw new InvalidOperationException("Playback did not reach a steady playing state.");
            await Task.Delay(50).ConfigureAwait(false);
        }
        ready.Restart();
        while (mpv.GetString("current-ao") != "null" || mpv.GetNumber("audio-pts") is not > 0.1)
        {
            if (ready.Elapsed.TotalSeconds >= 15) throw new InvalidOperationException("Timed null audio did not establish a playback clock: ao="
                + (mpv.GetString("current-ao") ?? "none") + " aid=" + (mpv.GetString("aid") ?? "none") + " codec=" + (mpv.GetString("audio-codec-name") ?? "none"));
            await Task.Delay(50).ConfigureAwait(false);
        }
        var clockBefore = mpv.GetNumber("audio-pts") ?? throw new InvalidOperationException("The audio clock is unavailable.");
        var aid = mpv.GetString("aid");
        var videoSync = mpv.GetString("video-sync");
        await Task.Delay(250).ConfigureAwait(false);
        var clockAfter = mpv.GetNumber("audio-pts") ?? throw new InvalidOperationException("The audio clock is unavailable.");
        var clockAdvancing = clockAfter > clockBefore && aid is not (null or "no") && mpv.GetString("current-ao") == "null" && videoSync == "audio";
        if (!clockAdvancing) throw new InvalidOperationException("The timed null audio clock did not advance; this pass cannot be used.");
        await Task.Delay(TimeSpan.FromSeconds(5.25)).ConfigureAwait(false);
        var fps = mpv.GetNumber("container-fps") ?? throw new InvalidOperationException("The source frame rate is unavailable.");
        var speed = mpv.GetNumber("speed") ?? throw new InvalidOperationException("The playback speed is unavailable.");
        var samples = new List<CounterSample>(11) { Read(mpv, 0) };
        var measured = Stopwatch.StartNew();
        for (var second = 1; second <= 10; second++)
        {
            var delay = TimeSpan.FromSeconds(second) - measured.Elapsed;
            if (delay > TimeSpan.Zero) await Task.Delay(delay).ConfigureAwait(false);
            samples.Add(Read(mpv, measured.Elapsed.TotalSeconds));
        }
        var first = samples[0];
        var last = samples[^1];
        var deltas = first.Counts.Zip(last.Counts, (before, after) => before is { } b && after is { } a && a >= b ? (long?)(a - b) : null).ToArray();
        var expected = fps * speed * 10;
        // This is a candidate for comparison, not the application's final overload rule.
        var overload = expected > 0 && Math.Max(deltas[1] ?? 0, deltas[2] ?? 0) / expected >= 0.05;
        var audioAdvanced = samples.Zip(samples.Skip(1), (before, after) => before.AudioPts is { } b && after.AudioPts is { } a && a > b).All(value => value);
        return new(name, mpv.GetString("mpv-version"), (int)(mpv.GetNumber("video-params/w") ?? 0), (int)(mpv.GetNumber("video-params/h") ?? 0), fps, speed,
            mpv.GetString("video-codec"), mpv.GetString("hwdec-current"), mpv.GetString("current-vo"), mpv.GetString("current-ao"), expected, deltas,
            clockAdvancing && audioAdvanced && samples.All(sample => sample.Playing && sample.CacheSeconds >= 5), overload, samples,
            aid, videoSync, clockBefore, clockAfter, clockAdvancing, Median(samples.Select(sample => sample.VfFps)), MaxAbsolute(samples.Select(sample => sample.VfFps)),
            Median(samples.Select(sample => sample.AvSync)), MaxAbsolute(samples.Select(sample => sample.AvSync)));
    }

    private static CounterSample Read(NativeMpv mpv, double seconds)
        => new(seconds, Counters.Select(mpv.GetCounter).ToArray(), mpv.GetNumber("demuxer-cache-duration") ?? 0,
            mpv.GetString("pause") == "no" && mpv.GetString("paused-for-cache") == "no" && mpv.GetString("seeking") == "no" && mpv.GetString("core-idle") == "no"
                && mpv.GetString("current-ao") == "null" && mpv.GetString("mute") == "yes" && mpv.GetNumber("audio-pts") is not null,
            mpv.GetNumber("estimated-vf-fps"), mpv.GetNumber("avsync"), mpv.GetNumber("display-fps"), mpv.GetNumber("estimated-display-fps"), ReadRenderNanoseconds(mpv), mpv.GetNumber("audio-pts"));

    private static double? ReadRenderNanoseconds(NativeMpv mpv)
    {
        var text = mpv.GetString("vo-passes");
        if (text is null) return null;
        using var document = JsonDocument.Parse(text);
        if (!document.RootElement.TryGetProperty("fresh", out var passes) || passes.ValueKind != JsonValueKind.Array) return null;
        return passes.EnumerateArray().Sum(pass => pass.GetProperty("last").GetDouble());
    }

    private static bool HasFile(Dictionary<string, string> options, string key) => options.TryGetValue(key, out var value) && File.Exists(value);
    private static string Text(long? value) => value?.ToString(CultureInfo.InvariantCulture) ?? "na";
    private static string Number(double? value) => value?.ToString("0.######", CultureInfo.InvariantCulture) ?? "na";
    private static string Percent(long? value, double expected) => value is { } count && expected > 0 ? (count / expected * 100).ToString("0.###", CultureInfo.InvariantCulture) : "na";

    private static double? Median(IEnumerable<double?> values)
    {
        var sorted = values.Where(value => value.HasValue).Select(value => value!.Value).Order().ToArray();
        if (sorted.Length == 0) return null;
        var middle = sorted.Length / 2;
        return sorted.Length % 2 == 0 ? (sorted[middle - 1] + sorted[middle]) / 2 : sorted[middle];
    }

    private static double? MaxAbsolute(IEnumerable<double?> values)
        => values.Where(value => value.HasValue).Select(value => (double?)Math.Abs(value!.Value)).Max();

    private sealed record CounterSample(double Seconds, long?[] Counts, double CacheSeconds, bool Playing, double? VfFps,
        double? AvSync, double? DisplayFps, double? EstimatedDisplayFps, double? RenderNanoseconds, double? AudioPts);
    private sealed record CaseResult(string Case, string? MpvVersion, int Width, int Height, double Fps, double Speed, string? Codec, string? Hwdec,
        string? Vo, string? Ao, double ExpectedFrames, long?[] Deltas, bool ValidWindow, bool Overload, List<CounterSample> Samples,
        string? Aid, string? VideoSync, double ClockBefore, double ClockAfter, bool ClockAdvancing,
        double? VfFpsMedian, double? VfFpsMaxAbsolute, double? AvSyncMedian, double? AvSyncMaxAbsolute);
}
