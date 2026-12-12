// Copyright (c) BiliFluent. All rights reserved.

namespace BiliCopilot.UI.Features.Playback;

internal readonly record struct PlaybackEnhancementBadge(
    bool IsActive, string SourceTier, string TargetTier, bool IsUpscaledToNative, string MethodLabel);

internal static class PlaybackEnhancementBadgePolicy
{
    internal static PlaybackEnhancementBadge Calculate(int sourceHeight, int displayWidth, int displayHeight,
        string? activeShaderLabel, string? activeVsrLabel, double activeVsrScale, double sourceAspectRatio = 16d / 9)
    {
        var hasShader = !string.IsNullOrWhiteSpace(activeShaderLabel);
        var hasVsr = !string.IsNullOrWhiteSpace(activeVsrLabel) && activeVsrScale > 1 && double.IsFinite(activeVsrScale);
        if (sourceHeight <= 0 || (!hasShader && !hasVsr))
            return new(false, string.Empty, string.Empty, false, string.Empty);

        // Like the adaptive quality cap, fit the picture to the physical display without changing its aspect ratio.
        var aspect = double.IsFinite(sourceAspectRatio) && sourceAspectRatio > 0 ? sourceAspectRatio : 16d / 9;
        var fitHeight = displayWidth > 0 && displayHeight > 0
            ? Math.Round(Math.Min(displayWidth / aspect, displayHeight))
            : 0;
        var targetHeight = hasShader
            ? (fitHeight > 0 ? fitHeight : sourceHeight * 2d)
            : Math.Min(Math.Round(sourceHeight * activeVsrScale), fitHeight > 0 ? fitHeight : double.MaxValue);

        var sourceTier = FormatTier(sourceHeight);
        // A display smaller than the source can still benefit from restoration; never show a downgrade arrow.
        var targetTier = FormatTier(Math.Max(sourceHeight, targetHeight));
        var method = hasShader && hasVsr ? $"{activeShaderLabel} · {activeVsrLabel}"
            : (hasShader ? activeShaderLabel! : activeVsrLabel!);
        return new(true, sourceTier, targetTier, hasShader && sourceTier != targetTier, method);
    }

    private static string FormatTier(double height) => height switch
    {
        <= 360 => "360P",
        <= 480 => "480P",
        <= 720 => "720P",
        <= 1080 => "1080P",
        <= 1440 => "2K",
        <= 2160 => "4K",
        _ => "8K",
    };
}
