// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.Models.Constants;
using Richasy.BiliKernel.Models.Media;

namespace BiliCopilot.UI.Models;

/// <summary>
/// Decides which video quality plays. A quality chosen by hand wins; without one the quality is automatic.
/// </summary>
public static class VideoQualityPreference
{
    /// <summary>
    /// Picks the quality to play among <paramref name="playable"/>.
    /// </summary>
    /// <param name="playable">The qualities of the media that this account can play.</param>
    /// <param name="manualQuality">The quality chosen by hand. Zero or less means automatic.</param>
    /// <param name="preference">The quality preference of the settings, which the automatic choice follows.</param>
    /// <returns>The quality to play, or null when there is none.</returns>
    public static PlayerFormatInformation? Pick(IEnumerable<PlayerFormatInformation> playable, int manualQuality, PreferQualityType preference)
    {
        if (manualQuality <= 0)
        {
            return PickAutomatic(playable, preference);
        }

        return PickUpTo(playable, manualQuality);
    }

    /// <summary>
    /// The automatic choice. This is the only place that decides what "automatic" plays.
    /// It is the highest playable quality, or the highest one up to the preferred tier.
    /// </summary>
    /// <param name="playable">The qualities of the media that this account can play.</param>
    /// <param name="preference">The quality preference of the settings.</param>
    /// <returns>The quality to play, or null when there is none.</returns>
    public static PlayerFormatInformation? PickAutomatic(IEnumerable<PlayerFormatInformation> playable, PreferQualityType preference)
        => PickUpTo(playable, preference switch
        {
            PreferQualityType.UHD => 120,
            PreferQualityType.HD => 80,
            PreferQualityType.UHD8K or PreferQualityType.DolbyVision or PreferQualityType.HDR
                or PreferQualityType.HD1080P60 or PreferQualityType.HD1080PPlus
                or PreferQualityType.HD720P60 or PreferQualityType.HD720P
                or PreferQualityType.SD480P or PreferQualityType.SD360P or PreferQualityType.SD240P => (int)preference,
            _ => int.MaxValue,
        });

    private static PlayerFormatInformation? PickUpTo(IEnumerable<PlayerFormatInformation> playable, int limit)
    {
        var formats = playable.OrderByDescending(format => format.Quality).ToList();
        // If every available tier is above the target, play the lowest one instead.
        return formats.Find(format => format.Quality <= limit) ?? formats.LastOrDefault();
    }
}
