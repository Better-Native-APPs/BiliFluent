// Copyright (c) BiliFluent. All rights reserved.

using BiliCopilot.UI.Models.Constants;

namespace BiliCopilot.UI.Features.Playback;

internal enum ShaderEnhancementMode
{
    Off = 0,
    Auto = 1,
    Custom = 2,
}

internal enum ShaderContentScope
{
    AllVideos = 0,
    AnimeAndPgcOnly = 1,
    RegularVideosOnly = 2,
}

internal enum ShaderMaxSourceHeight
{
    Unlimited = 0,
    UpTo1080p = 1080,
    UpTo720p = 720,
}

internal readonly record struct ShaderSelection(
    Anime4KMode Anime4K = Anime4KMode.None,
    ArtCNNMode ArtCNN = ArtCNNMode.None,
    Nnedi3Mode Nnedi3 = Nnedi3Mode.None,
    RavuMode Ravu = RavuMode.None,
    bool AdaptiveSharpen = false,
    CuNNyMode CuNNy = CuNNyMode.None,
    string? CustomShaderFile = null);

internal readonly record struct ShaderPolicyInput(
    ShaderEnhancementMode Mode,
    ShaderContentScope Scope,
    ShaderMaxSourceHeight MaxSourceHeight,
    bool IsLive,
    bool IsPgc,
    bool IsAnimePartition,
    int VideoHeight,
    bool IsLowPowerGpu,
    HardwareVsrVendor VsrVendor,
    ShaderSelection CustomSelection,
    VsrScale HardwareVsr)
{
    internal bool IsAnime => IsPgc || IsAnimePartition;
}

internal readonly record struct ShaderPolicyResult(ShaderSelection Shaders, VsrScale HardwareVsr, string Reason);

internal static class ShaderEnhancementPolicy
{
    internal static ShaderPolicyResult Resolve(ShaderPolicyInput input)
    {
        var vsr = HardwareVsrPolicy.GetScalingMode(input.VsrVendor) is not null ? input.HardwareVsr : VsrScale.None;

        if (input.Mode == ShaderEnhancementMode.Off)
            return new(default, vsr, "off");

        if (input.Mode == ShaderEnhancementMode.Auto && input.IsLive)
            return new(default, vsr, "live");

        if ((input.Scope == ShaderContentScope.AnimeAndPgcOnly && !input.IsAnime)
            || (input.Scope == ShaderContentScope.RegularVideosOnly && input.IsPgc))
            return new(default, vsr, "scope-excluded");

        if (input.MaxSourceHeight != ShaderMaxSourceHeight.Unlimited)
        {
            if (input.VideoHeight <= 0)
                return new(default, vsr, "unknown-height");
            if (input.VideoHeight > (int)input.MaxSourceHeight)
                return new(default, vsr, "above-height-threshold");
        }

        if (input.Mode == ShaderEnhancementMode.Custom)
            return new(input.CustomSelection, vsr, input.CustomSelection == default ? "no-selection" : "custom");

        if (input.IsLowPowerGpu)
            return new(default, vsr, "low-vram-gpu");

        return input.IsAnime
            ? new(new(Anime4K: Anime4KMode.LowA), vsr, "auto-anime")
            : new(new(Ravu: RavuMode.LiteArR2), vsr, "auto-general");
    }
}
