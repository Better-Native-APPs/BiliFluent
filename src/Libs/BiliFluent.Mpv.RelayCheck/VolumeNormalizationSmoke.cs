// Copyright (c) BiliFluent. All rights reserved.

using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using BiliCopilot.UI.Resolvers;
using Microsoft.Extensions.Logging;
using Richasy.MpvKernel;
using Richasy.MpvKernel.Core;
using Richasy.MpvKernel.Core.Models;

namespace BiliFluent.Mpv.RelayCheck;

internal static class VolumeNormalizationSmoke
{
    internal static async Task RunAsync(Report report, Dictionary<string, string> options)
    {
        if (!OperatingSystem.IsWindows() || !options.TryGetValue("dll", out var dll) || !File.Exists(dll)
            || !options.TryGetValue("out", out var output) || !options.TryGetValue("lock", out var lease)
            || !File.Exists(Path.Combine(lease, "owner"))
            || !(await File.ReadAllTextAsync(Path.Combine(lease, "owner"))).StartsWith("volnorm ", StringComparison.Ordinal))
        {
            report.Check("volnorm-smoke: Windows, dll, out and exclusive volnorm lock required", false);
            return;
        }

        Directory.CreateDirectory(output);
        var video = Path.Combine(output, "synthetic.y4m");
        var audio = Path.Combine(output, "synthetic.wav");
        WriteMedia(video, audio);
        var logger = new LogCollector();
        var mpv = await MpvClient.CreateAsync(dll, new MpvInitializeOptions { UseConfig = false, LoadScripts = false }, logger);
        try
        {
            foreach (var (name, value) in new (string, string)[]
            {
                ("vo", "null"), ("ao", "null"), ("mute", "yes"), ("idle", "yes"),
                ("keep-open", "yes"), ("terminal", "no"), ("audio-display", "no"),
            }) report.Equal("volnorm-smoke: option " + name, MpvError.Success, mpv.SetOptionString(name, value));
            await mpv.SetLogLevelAsync(MpvLogLevel.Trace);
            report.Equal("volnorm-smoke: load synthetic AV", MpvError.Success,
                mpv.Command("loadfile", video, "replace", "0", "audio-file=" + audio));
            report.Check("volnorm-smoke: AV starts", await WaitAsync(() => Position(mpv) > 0.3));
            report.Equal("volnorm-smoke: silent output", "null", mpv.GetPropertyString("current-ao"));
            report.Equal("volnorm-smoke: custom filter", MpvError.Success, mpv.Command("af", "add", "@user_custom:lavfi=[volume=0dB]"));
            var metadata = VolumeNormalizationPolicy.Build(true, VolumeNormalizationChecks.Metadata(-19.5));
            var dynamic = VolumeNormalizationPolicy.Build(true, null);
            foreach (var plan in new[] { metadata, dynamic })
            {
                logger.Lines.Enqueue("VOLNORM stage=hot-apply mode=" + plan.Mode);
                report.Check("volnorm-smoke: hot apply " + plan.Mode,
                    (await mpv.SetLabeledAudioFilterAsync(VolumeNormalizationPolicy.FilterLabel, plan.FilterSpec)).IsSuccess);
                CheckFilters(report, mpv, enabled: true);
                foreach (var speed in new[] { 0.5, 1, 1.5, 2, 3 })
                {
                    logger.Lines.Enqueue(FormattableString.Invariant($"VOLNORM stage=speed mode={plan.Mode} speed={speed}"));
                    report.Equal("volnorm-smoke: speed " + speed, MpvError.Success, mpv.SetProperty("speed", speed));
                    var before = Position(mpv);
                    var maxAv = 0d;
                    for (var sample = 0; sample < 36; sample++)
                    {
                        await Task.Delay(50);
                        var sync = ReadNumber(mpv, "avsync");
                        if (double.IsFinite(sync)) maxAv = Math.Max(maxAv, Math.Abs(sync));
                    }
                    var delta = Position(mpv) - before;
                    report.Check("volnorm-smoke: advancing " + plan.Mode + " speed=" + speed, delta > speed * 0.5,
                        FormattableString.Invariant($"delta={delta:0.000}"));
                    report.Check("volnorm-smoke: AV sync " + plan.Mode + " speed=" + speed,
                        maxAv < 0.25, FormattableString.Invariant($"max-abs-avsync={maxAv:0.000000}"));
                    var target = 10 + speed;
                    report.Equal("volnorm-smoke: seek", MpvError.Success,
                        mpv.Command("seek", target.ToString(CultureInfo.InvariantCulture), "absolute+exact"));
                    report.Check("volnorm-smoke: seek completes", await WaitAsync(() => Position(mpv) > target && Position(mpv) < target + 8));
                    CheckFilters(report, mpv, enabled: true);
                }
            }

            report.Check("volnorm-smoke: hot off", (await mpv.RemoveLabeledAudioFilterAsync(VolumeNormalizationPolicy.FilterLabel)).IsSuccess);
            CheckFilters(report, mpv, enabled: false);
            report.Check("volnorm-smoke: missing removal is success", (await mpv.RemoveLabeledAudioFilterAsync(VolumeNormalizationPolicy.FilterLabel)).IsSuccess);
            report.Equal("volnorm-smoke: still silent", "null", mpv.GetPropertyString("current-ao"));
            await Task.Delay(300);
        }
        finally { await mpv.DisposeAsync(); }

        var logs = logger.Lines.ToArray();
        await File.WriteAllLinesAsync(Path.Combine(output, "mpv-events.log"), logs);
        var speedWarnings = logs.Count(line => line.Contains("speed changing filters", StringComparison.OrdinalIgnoreCase));
        var filterErrors = logs.Count(line => line.Contains("[MPV] Log message: error", StringComparison.OrdinalIgnoreCase)
            && (line.Contains("lavfi", StringComparison.OrdinalIgnoreCase) || line.Contains("alimiter", StringComparison.OrdinalIgnoreCase)
                || line.Contains("dynaudnorm", StringComparison.OrdinalIgnoreCase)));
        var ptsErrors = logs.Count(line => line.Contains("Invalid audio PTS", StringComparison.OrdinalIgnoreCase)
            || line.Contains("audio timestamp reset", StringComparison.OrdinalIgnoreCase));
        var desyncWarnings = logs.Count(line => line.Contains("Audio/Video desynchronisation detected", StringComparison.OrdinalIgnoreCase));
        var nativeErrors = logs.Count(line => line.Contains("[MPV] Log message: error", StringComparison.OrdinalIgnoreCase)
            || line.Contains("[MPV] Log message: fatal", StringComparison.OrdinalIgnoreCase));
        report.Check("volnorm-smoke: no speed changing filters warnings", speedWarnings == 0, "count=" + speedWarnings);
        report.Check("volnorm-smoke: no lavfi/alimiter/dynaudnorm errors", filterErrors == 0, "count=" + filterErrors);
        report.Check("volnorm-smoke: no AV timestamp errors", ptsErrors == 0, "count=" + ptsErrors);
        report.Check("volnorm-smoke: no AV desynchronisation warnings", desyncWarnings == 0, "count=" + desyncWarnings);
        report.Check("volnorm-smoke: no native errors", nativeErrors == 0, "count=" + nativeErrors);
        report.Note("volnorm-smoke: mpv=" + logs.Length + " log events; ao=null; AV synthetic media; speeds=0.5,1,1.5,2,3");
    }

    private static void CheckFilters(Report report, MpvClient mpv, bool enabled)
    {
        var filters = mpv.GetPropertyString("af") ?? string.Empty;
        report.Check("volnorm-smoke: user filter preserved", filters.Contains("user_custom", StringComparison.Ordinal), filters);
        report.Check("volnorm-smoke: normalization label state", filters.Contains(VolumeNormalizationPolicy.FilterLabel, StringComparison.Ordinal) == enabled);
    }

    private static double Position(MpvClient mpv) => ReadNumber(mpv, "time-pos");
    private static double ReadNumber(MpvClient mpv, string name)
        => mpv.GetProperty(name, out double value) == MpvError.Success ? value : double.NaN;

    private static async Task<bool> WaitAsync(Func<bool> condition)
    {
        for (var i = 0; i < 100; i++)
        {
            if (condition()) return true;
            await Task.Delay(100);
        }
        return false;
    }

    private static void WriteMedia(string video, string audio)
    {
        const int seconds = 90;
        using (var stream = File.Create(video))
        {
            stream.Write(Encoding.ASCII.GetBytes("YUV4MPEG2 W160 H90 F15:1 Ip A1:1 C420jpeg\n"));
            var frame = new byte[160 * 90 * 3 / 2];
            Array.Fill(frame, (byte)128);
            for (var i = 0; i < seconds * 15; i++)
            {
                frame[0] = (byte)(i % 255);
                stream.Write("FRAME\n"u8);
                stream.Write(frame);
            }
        }

        using var writer = new BinaryWriter(File.Create(audio));
        const int rate = 48000;
        const int bytes = rate * seconds * 2;
        writer.Write("RIFF"u8); writer.Write(bytes + 36); writer.Write("WAVEfmt "u8);
        writer.Write(16); writer.Write((short)1); writer.Write((short)1); writer.Write(rate); writer.Write(rate * 2);
        writer.Write((short)2); writer.Write((short)16); writer.Write("data"u8); writer.Write(bytes);
        for (var i = 0; i < rate * seconds; i++) writer.Write((short)(2000 * Math.Sin(2 * Math.PI * 440 * i / rate)));
    }

    private sealed class LogCollector : ILogger
    {
        internal ConcurrentQueue<string> Lines { get; } = new();
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Lines.Enqueue(formatter(state, exception));
    }
}
