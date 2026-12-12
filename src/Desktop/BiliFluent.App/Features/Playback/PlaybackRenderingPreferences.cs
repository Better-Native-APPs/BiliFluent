// Copyright (c) BiliFluent. All rights reserved.

using BiliCopilot.UI.Models.Constants;
using BiliCopilot.UI.Platform.Settings;

namespace BiliCopilot.UI.Features.Playback;

internal readonly record struct PlaybackRenderingPreferences(
    Anime4KMode Anime4K, ArtCNNMode ArtCNN, Nnedi3Mode Nnedi3, RavuMode Ravu, VsrScale NvidiaVsr)
{
    internal const string Anime4KKey = "PlaybackAnime4KMode";
    internal const string ArtCNNKey = "PlaybackArtCNNMode";
    internal const string Nnedi3Key = "PlaybackNnedi3Mode";
    internal const string RavuKey = "PlaybackRavuMode";
    internal const string NvidiaVsrKey = "PlaybackNvidiaVsrScale";

    internal static PlaybackRenderingPreferences Read(IAppSettingsService settings)
        => new(
            ReadMode(settings, Anime4KKey, Anime4KMode.None),
            ReadMode(settings, ArtCNNKey, ArtCNNMode.None),
            ReadMode(settings, Nnedi3Key, Nnedi3Mode.None),
            ReadMode(settings, RavuKey, RavuMode.None),
            ReadMode(settings, NvidiaVsrKey, VsrScale.None));

    internal static bool IsNvidiaAdapter(string? name)
        => name?.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) == true;

    private static T ReadMode<T>(IAppSettingsService settings, string key, T defaultValue) where T : struct, Enum
    {
        var mode = settings.ReadLocalSetting(key, defaultValue);
        return Enum.IsDefined(mode) ? mode : defaultValue;
    }
}
