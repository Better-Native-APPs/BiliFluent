// Copyright (c) BiliFluent. All rights reserved.

using BiliCopilot.UI.Models;
using BiliCopilot.UI.Models.Constants;
using Richasy.BiliKernel.Models.Media;
using System.Globalization;

namespace BiliCopilot.UI.Resolvers;

internal interface IAdaptiveQualityResolver
{
    IReadOnlyList<AdaptiveQualityCandidate> GetAdaptiveCandidates();

    AdaptiveQualityDecision? AdaptiveStartDecision { get; }

    Func<bool>? WillRelayNextLoad { get; set; }

    // A resolver without an attached playback host keeps the existing, unrestricted behavior.
    Func<IReadOnlyList<AdaptiveQualityCandidate>, double, bool, AdaptiveQualityCap>? AutomaticCapProvider { get => null; set { } }
}

/// <summary>Reuses account/stream filtering and the existing automatic ranking, with actual codec bitrates.</summary>
internal static class AdaptiveQualitySelection
{
    public static bool IsEnabled(OnDemandSelectionRequest request, PreferQualityType preference)
        => preference == PreferQualityType.Auto && request.Preferences.VideoQuality is not > 0 && request.ResolvedVideoQuality is null;

    public static IReadOnlyList<AdaptiveQualityCandidate> BuildCandidates(IEnumerable<PlayerFormatInformation> playable, Func<int, DashSegmentInformation?> selectVideo)
    {
        var remaining = playable.ToList();
        var candidates = new List<AdaptiveQualityCandidate>();
        while (VideoQualityPreference.PickAutomatic(remaining, PreferQualityType.Auto) is { } format)
        {
            remaining.RemoveAll(item => item.Quality == format.Quality);
            if (selectVideo(format.Quality) is not { } stream) continue;
            var candidate = new AdaptiveQualityCandidate(format.Quality, stream.Bandwidth, format.IsHdr,
                stream.Codecs.Contains("dvh1", StringComparison.OrdinalIgnoreCase) || stream.Codecs.Contains("dvhe", StringComparison.OrdinalIgnoreCase),
                stream.Width >= AdaptiveQualityThresholds.EightKWidth || stream.Height >= AdaptiveQualityThresholds.EightKHeight,
                stream.Width, stream.Height, ParseFrameRate(stream.FrameRate), NormalizeCodec(stream.Codecs));
            if (candidate.IsEligible) candidates.Add(candidate);
        }

        return candidates;
    }

    public static IEnumerable<PlayerFormatInformation> ApplyCap(IEnumerable<PlayerFormatInformation> playable,
        IReadOnlyList<AdaptiveQualityCandidate> candidates, AdaptiveQualityCap cap)
        => cap.Display.MaximumPixels <= 0 && cap.Device.MaximumPixelRate <= 0 ? playable
            : playable.Where(format => candidates.Any(candidate => candidate.Quality == format.Quality && cap.Allows(candidate)));

    public static double ParseFrameRate(string? value)
    {
        var parts = value?.Split('/');
        if (parts is null || parts.Length > 2 || !double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var numerator)) return 0;
        var denominator = 1d;
        if (parts.Length == 2 && !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out denominator)) return 0;
        var rate = numerator / denominator;
        return double.IsFinite(rate) && rate > 0 ? rate : 0;
    }

    public static string NormalizeCodec(string? value)
        => value == "13" || value?.Contains("av01", StringComparison.OrdinalIgnoreCase) == true || value?.Contains("av1", StringComparison.OrdinalIgnoreCase) == true ? "av1"
        : value?.Contains("hev", StringComparison.OrdinalIgnoreCase) == true || value?.Contains("hvc", StringComparison.OrdinalIgnoreCase) == true
            || value == "12" || value?.Contains("265", StringComparison.OrdinalIgnoreCase) == true ? "hevc"
        : value == "7" || value?.Contains("avc", StringComparison.OrdinalIgnoreCase) == true || value?.Contains("264", StringComparison.OrdinalIgnoreCase) == true ? "avc" : "";

    public static PlayerFormatInformation? PickStartFormat(IEnumerable<PlayerFormatInformation> playable, AdaptiveQualityDecision decision)
        => decision.Action == AdaptiveQualityAction.Start
            ? VideoQualityPreference.PickAutomatic(playable.Where(format => format.Quality == decision.ToQuality), PreferQualityType.Auto)
            : null;
}
