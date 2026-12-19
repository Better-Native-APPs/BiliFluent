// Copyright (c) BiliFluent. All rights reserved.

using BiliCopilot.UI.Resolvers;
using Richasy.BiliKernel.Models.Media;
using Richasy.MpvKernel.Core;

namespace BiliFluent.Mpv.RelayCheck;

internal static class VolumeNormalizationChecks
{
    internal static AudioLoudnessInformation Metadata(double measured, double target = -14, double? undersized = null)
        => new(measured, 0, 0, 0, 0, target, 0, UndersizedTargetLoudness: undersized);

    internal static void Run(Report report)
    {
        var off = VolumeNormalizationPolicy.Build(false, Metadata(-19.5));
        report.Check("volnorm: disabled", !off.IsEnabled && off.Mode == VolumeNormalizationMode.Off && off.GainDb == 0 && off.FilterSpec is null);
        CheckGain(report, "quiet", Metadata(-19.5), 5.5);
        CheckGain(report, "loud", Metadata(-9.4), -4.6);
        CheckGain(report, "lower clamp", Metadata(-1, -24), -18);
        CheckGain(report, "upper clamp", Metadata(-40, -14, -50), 15);
        CheckGain(report, "target lower clamp", Metadata(-19.5, -50), -4.5);
        CheckGain(report, "target upper clamp", Metadata(-19.5, -1), 9.5);
        CheckGain(report, "normal target preferred", Metadata(-19.5) with { NormalTargetLoudness = -16 }, 3.5);
        CheckGain(report, "target fallback", Metadata(-19.5, double.NaN) with { NormalTargetLoudness = double.PositiveInfinity }, 5.5);
        CheckGain(report, "threshold fallback", Metadata(-19.5, undersized: double.NaN), 5.5);
        CheckGain(report, "round away from zero", Metadata(-19.125), 5.13);
        foreach (var measured in new[] { -60d, -28, -35, double.NaN, double.NegativeInfinity, 0, 2 })
            report.Equal("volnorm: invalid/undersized " + measured, VolumeNormalizationMode.DynamicFallback,
                VolumeNormalizationPolicy.Build(true, Metadata(measured)).Mode);
        report.Equal("volnorm: missing/live", VolumeNormalizationMode.DynamicFallback, VolumeNormalizationPolicy.Build(true, null).Mode);
        report.Equal("volnorm: rms leveler fixed sample format",
            "lavfi=[dynaudnorm=f=100:g=7:r=0.25:p=0.90:m=12:s=12:t=0.02:n=1:c=1,alimiter=limit=0.95:attack=5:release=50:level=false,aformat=sample_fmts=flt]",
            VolumeNormalizationPolicy.Build(true, null).FilterSpec);
        report.Equal("volnorm: custom undersized threshold", VolumeNormalizationMode.DynamicFallback,
            VolumeNormalizationPolicy.Build(true, Metadata(-19.5, undersized: -18)).Mode);

        // A non-native handle proves invalid input is rejected before dispatching any native work.
        var client = new MpvClient(new MpvCoreHandle(() => { }));
        var nullRejected = false;
        try { _ = client.SetLabeledAudioFilterAsync(null!, null); }
        catch (ArgumentNullException) { nullRejected = true; }
        report.Check("volnorm: reject null label", nullRejected);
        foreach (var label in new[] { "", "@bad", "bad label", "bad,af", "bad:filter", "汉字", "a\nb" })
        {
            var rejected = false;
            try { _ = client.SetLabeledAudioFilterAsync(label, "volume=1"); }
            catch (ArgumentException) { rejected = true; }
            report.Check("volnorm: reject label " + label.Replace('\n', '_'), rejected);
            rejected = false;
            try { _ = client.RemoveLabeledAudioFilterAsync(label); }
            catch (ArgumentException) { rejected = true; }
            report.Check("volnorm: remove rejects label " + label.Replace('\n', '_'), rejected);
        }
    }

    private static void CheckGain(Report report, string name, AudioLoudnessInformation metadata, double gain)
    {
        var plan = VolumeNormalizationPolicy.Build(true, metadata);
        report.Check("volnorm: " + name, plan.IsEnabled && plan.Mode == VolumeNormalizationMode.MetadataStatic && plan.GainDb == gain,
            FormattableString.Invariant($"gain-db={plan.GainDb}"));
        report.Check("volnorm: invariant filter " + name, plan.FilterSpec == FormattableString.Invariant(
            $"lavfi=[volume={gain:0.##}dB:precision=float,dynaudnorm=f=100:g=7:r=0.25:p=0.90:m=12:s=12:t=0.02:n=1:c=1,alimiter=limit=0.95:attack=5:release=50:level=false,aformat=sample_fmts=flt]"));
    }
}
