// Copyright (c) BiliFluent. All rights reserved.

using System.Globalization;
using Richasy.BiliKernel.Models.Media;

namespace BiliCopilot.UI.Resolvers;

internal enum VolumeNormalizationMode { Off, MetadataStatic, DynamicFallback }

internal sealed record VolumeNormalizationPlan(bool IsEnabled, VolumeNormalizationMode Mode, double GainDb, string? FilterSpec, string Summary);

internal static class VolumeNormalizationPolicy
{
    public const string FilterLabel = "bf_volnorm";

    // Target perceptual RMS (~-15 dBFS) instead of peak amplitude so quiet/loud sections within
    // a video and streams with or without Bilibili loudness metadata converge to the same perceived
    // level (<= ~0.5 dB spread) without pumping room noise (t=0.02). Both chains end in flt so a
    // hot mode change does not rebuild mpv's downstream speed resampler.
    private const string RmsLevelerStage =
        "dynaudnorm=f=100:g=7:r=0.25:p=0.90:m=12:s=12:t=0.02:n=1:c=1,alimiter=limit=0.95:attack=5:release=50:level=false,aformat=sample_fmts=flt";

    public static VolumeNormalizationPlan Build(bool enabled, AudioLoudnessInformation? loudness)
    {
        if (!enabled) return new(false, VolumeNormalizationMode.Off, 0, null, "off");
        var threshold = loudness?.UndersizedTargetLoudness is { } undersized && double.IsFinite(undersized) ? undersized : -28.0;
        if (loudness is { } metadata && double.IsFinite(metadata.MeasuredLoudness)
            && metadata.MeasuredLoudness is > -60 and < 0 && metadata.MeasuredLoudness > threshold)
        {
            var target = metadata.NormalTargetLoudness is { } normal && double.IsFinite(normal) ? normal
                : double.IsFinite(metadata.TargetLoudness) && metadata.TargetLoudness < 0 ? metadata.TargetLoudness : -14.0;
            var gain = Math.Round(Math.Clamp(Math.Clamp(target, -24.0, -10.0) - metadata.MeasuredLoudness, -18.0, 15.0), 2, MidpointRounding.AwayFromZero);
            return new(true, VolumeNormalizationMode.MetadataStatic, gain,
                $"lavfi=[volume={gain.ToString("0.##", CultureInfo.InvariantCulture)}dB:precision=float,{RmsLevelerStage}]", "metadata-rms");
        }

        return new(true, VolumeNormalizationMode.DynamicFallback, 0,
            $"lavfi=[{RmsLevelerStage}]", "dynamic-rms");
    }
}
