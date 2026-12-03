// Copyright (c) BiliFluent. All rights reserved.

using Microsoft.Extensions.Logging;
using Richasy.MpvKernel.Relay;
using System.Globalization;

namespace BiliCopilot.UI.Resolvers;

internal static class AdaptiveQualityDiagnostics
{
    public static void LogDecision(ILogger logger, AdaptiveQualityDecision decision)
    {
        if (!logger.IsEnabled(LogLevel.Information)) return;
        if (decision.ReportCap)
        {
            logger.LogInformation("Playback | abr capped qn={Quality} switches={Switches}",
                decision.FromQuality, AdaptiveQualityThresholds.MaxSwitchesPerMedia);
            return;
        }

        if (decision.Action is not (AdaptiveQualityAction.Start or AdaptiveQualityAction.Up or AdaptiveQualityAction.Down)) return;
        var action = decision.Action switch
        {
            AdaptiveQualityAction.Up => "up",
            AdaptiveQualityAction.Down => "down",
            _ => "start",
        };
        var reason = decision.Reason switch
        {
            AdaptiveQualityReason.NoEvidence => "no-evidence",
            AdaptiveQualityReason.RebufferCount => "rebuffer-count",
            AdaptiveQualityReason.RebufferDuration => "rebuffer-duration",
            AdaptiveQualityReason.BandwidthLimited => "bandwidth-limited",
            AdaptiveQualityReason.Initial => "initial",
            AdaptiveQualityReason.Direct => "direct",
            AdaptiveQualityReason.DisplayCap => "display-cap",
            AdaptiveQualityReason.DeviceCap => "device-cap",
            _ => "affordable",
        };
        var evidence = decision.Estimate.Source switch
        {
            AdaptiveBandwidthSource.Session => "session",
            AdaptiveBandwidthSource.Previous => "previous",
            _ => "none",
        };
        logger.LogInformation("Playback | abr decision={Decision} from={FromQuality} to={ToQuality} reason={Reason} est-kbps={EstimateKbps} need-kbps={NeedKbps} cache-secs={CacheSeconds} evidence={Evidence}",
            action, decision.FromQuality, decision.ToQuality, reason,
            (decision.Estimate.BitsPerSecond / AdaptiveQualityThresholds.BitsPerKilobit).ToString("0", CultureInfo.InvariantCulture),
            (decision.RequiredBitsPerSecond / AdaptiveQualityThresholds.BitsPerKilobit).ToString("0", CultureInfo.InvariantCulture),
            decision.CacheSeconds.ToString("0.###", CultureInfo.InvariantCulture), evidence);
    }

    public static void LogCap(ILogger logger, AdaptiveQualityCap cap)
    {
        if (!logger.IsEnabled(LogLevel.Information)) return;
        var display = cap.Display;
        logger.LogInformation("Playback | abr cap display={Width}x{Height} fit={FitWidth}x{FitHeight} display-cap={DisplayCap} device-cap={DeviceCap}",
            display.Width, display.Height, display.FitWidth.ToString("0.###", CultureInfo.InvariantCulture),
            display.FitHeight.ToString("0.###", CultureInfo.InvariantCulture),
            display.Quality?.ToString(CultureInfo.InvariantCulture) ?? "none", cap.Device.Quality?.ToString(CultureInfo.InvariantCulture) ?? "none");
    }

    public static void LogDeviceWindow(ILogger logger, AdaptiveDeviceWindowResult window)
    {
        if (!logger.IsEnabled(LogLevel.Information)) return;
        logger.LogInformation("Playback | abr device window drop-pct={DropPercent} avsync-med={AvsyncMedian} avsync-first={AvsyncFirst} avsync-last={AvsyncLast} fps={Fps} speed={Speed} verdict={Verdict}",
            Number(window.DropPercent), Number(window.AvsyncMedian), Number(window.AvsyncFirst), Number(window.AvsyncLast),
            Number(window.FramesPerSecond), Number(window.Speed), window.Verdict switch
            {
                AdaptiveDeviceVerdict.Overloaded => "overloaded",
                AdaptiveDeviceVerdict.DisplayLimited => "display-limited",
                _ => "ok",
            });
    }

    private static string Number(double value) => value.ToString("0.######", CultureInfo.InvariantCulture);

    public static void LogDeviceMemory(ILogger logger, AdaptiveDeviceMemoryEvent item)
    {
        if (!logger.IsEnabled(LogLevel.Information)) return;
        logger.LogInformation("Playback | abr device memory action={Action} codec={Codec} hw={Hardware} pixel-rate={PixelRate}",
            item.Action, item.Codec, item.Hardware ? "hw" : "sw", Number(item.PixelRate));
    }

    public static void LogEvidence(ILogger logger, AdaptiveBandwidthEstimate estimate, RelayThroughputObservation? observation, bool nodeChanged)
    {
        if (!logger.IsEnabled(LogLevel.Information)) return;
        logger.LogInformation("Playback | abr evidence kbps={EvidenceKbps} bytes={Bytes} ms={Milliseconds} kind={Kind} stream=video node-changed={NodeChanged}",
            (estimate.BitsPerSecond / AdaptiveQualityThresholds.BitsPerKilobit).ToString("0", CultureInfo.InvariantCulture),
            observation?.Bytes ?? 0, (observation?.Duration.TotalMilliseconds ?? 0).ToString("0", CultureInfo.InvariantCulture),
            observation is { IsNetworkLimited: true } ? "network" : "floor", nodeChanged);
    }
}
