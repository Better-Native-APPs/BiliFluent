// Copyright (c) BiliFluent. All rights reserved.

using BiliCopilot.UI.Models.Constants;
using BiliCopilot.UI.Platform.Settings;

namespace BiliCopilot.UI.Features.Playback;

internal readonly record struct PlaybackRenderingPreferences(
    ShaderEnhancementMode Mode,
    ShaderContentScope Scope,
    ShaderMaxSourceHeight MaxSourceHeight,
    ShaderSelection CustomSelection,
    VsrScale HardwareVsr)
{
    private const string Anime4KKey = "PlaybackAnime4KMode";
    private const string ArtCNNKey = "PlaybackArtCNNMode";
    private const string Nnedi3Key = "PlaybackNnedi3Mode";
    private const string RavuKey = "PlaybackRavuMode";
    private const string CuNNyKey = "PlaybackCuNNyMode";
    private const string CustomShaderKey = "PlaybackCustomShaderFile";
    // Keep the original persisted key when sharing the scale preference with Intel.
    private const string NvidiaVsrKey = "PlaybackNvidiaVsrScale";

    internal static PlaybackRenderingPreferences Defaults => new(
        ShaderEnhancementMode.Off, ShaderContentScope.AnimeAndPgcOnly, ShaderMaxSourceHeight.UpTo1080p, default, VsrScale.None);

    internal static PlaybackRenderingPreferences Read(IAppSettingsService settings)
    {
        var custom = new ShaderSelection(
            ReadMode(settings, Anime4KKey, Anime4KMode.None),
            ReadMode(settings, ArtCNNKey, ArtCNNMode.None),
            ReadMode(settings, Nnedi3Key, Nnedi3Mode.None),
            ReadMode(settings, RavuKey, RavuMode.None));
        var legacy = !settings.IsSettingKeyExist(SettingNames.ShaderEnhancementMode) && custom != default;
        var customShader = settings.ReadLocalSetting(CustomShaderKey, string.Empty);

        // NNEDI3 previously always appended this pass. Keep that exact chain for upgraded installations.
        custom = custom with
        {
            ArtCNN = custom.ArtCNN is ArtCNNMode.C4F32Ani4KI2 or ArtCNNMode.C4F32AniSDI4 ? ArtCNNMode.None : custom.ArtCNN,
            AdaptiveSharpen = settings.ReadLocalSetting(SettingNames.ShaderAdaptiveSharpen, legacy && custom.Nnedi3 != Nnedi3Mode.None),
            CuNNy = ReadMode(settings, CuNNyKey, CuNNyMode.None),
            CustomShaderFile = string.IsNullOrEmpty(customShader) ? null : customShader,
        };
        return new(
            ReadMode(settings, SettingNames.ShaderEnhancementMode.ToString(), legacy ? ShaderEnhancementMode.Custom : Defaults.Mode),
            ReadMode(settings, SettingNames.ShaderContentScope.ToString(), legacy ? ShaderContentScope.AllVideos : Defaults.Scope),
            ReadMode(settings, SettingNames.ShaderMaxSourceHeight.ToString(), legacy ? ShaderMaxSourceHeight.Unlimited : Defaults.MaxSourceHeight),
            custom,
            ReadMode(settings, NvidiaVsrKey, VsrScale.None));
    }

    internal static PlaybackRenderingPreferences SelectMode(IAppSettingsService settings, ShaderEnhancementMode mode)
    {
        var current = Read(settings);
        if (mode == ShaderEnhancementMode.Auto && !settings.IsSettingKeyExist(SettingNames.ShaderEnhancementMode))
            current = current with { Scope = Defaults.Scope, MaxSourceHeight = Defaults.MaxSourceHeight };

        var next = current with { Mode = mode };
        next.WriteShaders(settings);
        return next;
    }

    internal void WriteShaders(IAppSettingsService settings)
    {
        settings.WriteLocalSetting(Anime4KKey, CustomSelection.Anime4K);
        settings.WriteLocalSetting(ArtCNNKey, CustomSelection.ArtCNN);
        settings.WriteLocalSetting(Nnedi3Key, CustomSelection.Nnedi3);
        settings.WriteLocalSetting(RavuKey, CustomSelection.Ravu);
        settings.WriteLocalSetting(CuNNyKey, CustomSelection.CuNNy);
        settings.WriteLocalSetting(CustomShaderKey, CustomSelection.CustomShaderFile ?? string.Empty);
        settings.WriteLocalSetting(SettingNames.ShaderAdaptiveSharpen, CustomSelection.AdaptiveSharpen);
        settings.WriteLocalSetting(SettingNames.ShaderContentScope, Scope);
        settings.WriteLocalSetting(SettingNames.ShaderMaxSourceHeight, MaxSourceHeight);
        settings.WriteLocalSetting(SettingNames.ShaderEnhancementMode, Mode);
    }

    internal static void WriteHardwareVsr(IAppSettingsService settings, VsrScale scale)
        => settings.WriteLocalSetting(NvidiaVsrKey, scale);

    private static T ReadMode<T>(IAppSettingsService settings, string key, T defaultValue) where T : struct, Enum
    {
        var mode = settings.ReadLocalSetting(key, defaultValue);
        return Enum.IsDefined(mode) ? mode : defaultValue;
    }
}
