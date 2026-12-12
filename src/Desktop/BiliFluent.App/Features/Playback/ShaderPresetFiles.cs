// Copyright (c) BiliFluent. All rights reserved.

using BiliCopilot.UI.Models.Constants;

namespace BiliCopilot.UI.Features.Playback;

internal static class ShaderPresetFiles
{
    private const string Clamp = "Anime4K_Clamp_Highlights.glsl";
    private const string Down2 = "Anime4K_AutoDownscalePre_x2.glsl";
    private const string Down4 = "Anime4K_AutoDownscalePre_x4.glsl";
    private const string RestoreS = "Anime4K_Restore_CNN_S.glsl";
    private const string RestoreM = "Anime4K_Restore_CNN_M.glsl";
    private const string RestoreVL = "Anime4K_Restore_CNN_VL.glsl";
    private const string SoftS = "Anime4K_Restore_CNN_Soft_S.glsl";
    private const string SoftM = "Anime4K_Restore_CNN_Soft_M.glsl";
    private const string SoftVL = "Anime4K_Restore_CNN_Soft_VL.glsl";
    private const string UpscaleS = "Anime4K_Upscale_CNN_x2_S.glsl";
    private const string UpscaleM = "Anime4K_Upscale_CNN_x2_M.glsl";
    private const string UpscaleVL = "Anime4K_Upscale_CNN_x2_VL.glsl";
    private const string DenoiseM = "Anime4K_Upscale_Denoise_CNN_x2_M.glsl";
    private const string DenoiseVL = "Anime4K_Upscale_Denoise_CNN_x2_VL.glsl";

    internal static (string[] Paths, ShaderSelection Selection) Resolve(ShaderPackStore store, ShaderSelection selection)
    {
        var shaders = new List<string>();
        var resolved = new ShaderSelection();
        var anime = Anime4KFiles(selection.Anime4K)
            .Select(name => store.ResolveShaderFile(ShaderPackCatalog.Anime4K, $"Anime4K/{name}")).ToArray();
        // A preset is a chain of passes. Do not run a partial Anime4K chain without its download.
        if (anime.All(path => path is not null))
        {
            shaders.AddRange(anime.OfType<string>());
            resolved = resolved with { Anime4K = selection.Anime4K };
        }

        if (Add(ShaderPackCatalog.ArtCNN, selection.ArtCNN switch
        {
            ArtCNNMode.C4F16 => "ArtCNN/ArtCNN_C4F16.glsl",
            ArtCNNMode.C4F16DN => "ArtCNN/ArtCNN_C4F16_DN.glsl",
            ArtCNNMode.C4F16DS => "ArtCNN/ArtCNN_C4F16_DS.glsl",
            ArtCNNMode.C4F32 => "ArtCNN/ArtCNN_C4F32.glsl",
            ArtCNNMode.C4F32DN => "ArtCNN/ArtCNN_C4F32_DN.glsl",
            ArtCNNMode.C4F32DS => "ArtCNN/ArtCNN_C4F32_DS.glsl",
            _ => null,
        }))
            resolved = resolved with { ArtCNN = selection.ArtCNN };
        if (Add(ShaderPackCatalog.Classic, selection.Ravu switch
        {
            RavuMode.LiteArR2 => "Ravu/ravu-lite-ar-r2.hook",
            RavuMode.LiteArR3 => "Ravu/ravu-lite-ar-r3.hook",
            RavuMode.LiteArR4 => "Ravu/ravu-lite-ar-r4.hook",
            RavuMode.LiteR2 => "Ravu/ravu-lite-r2.hook",
            RavuMode.LiteR3 => "Ravu/ravu-lite-r3.hook",
            RavuMode.LiteR4 => "Ravu/ravu-lite-r4.hook",
            _ => null,
        }))
            resolved = resolved with { Ravu = selection.Ravu };
        if (Add(ShaderPackCatalog.Classic, selection.Nnedi3 switch
        {
            Nnedi3Mode.Basic => "nnedi3/nnedi3-nns32-win8x4.hook",
            Nnedi3Mode.Plus => "nnedi3/nnedi3-nns64-win8x4.hook",
            Nnedi3Mode.Pro => "nnedi3/nnedi3-nns128-win8x4.hook",
            Nnedi3Mode.ProMax => "nnedi3/nnedi3-nns256-win8x4.hook",
            _ => null,
        }))
            resolved = resolved with { Nnedi3 = selection.Nnedi3 };
        if (Add(ShaderPackCatalog.CuNNy, selection.CuNNy switch
        {
            CuNNyMode.VeryFastSoft => "CuNNy/CuNNy-veryfast-SOFT.glsl",
            CuNNyMode.FastSoft => "CuNNy/CuNNy-fast-SOFT.glsl",
            CuNNyMode.C4x12Soft => "CuNNy/CuNNy-4x12-SOFT.glsl",
            CuNNyMode.C4x12DS => "CuNNy/CuNNy-4x12-DS.glsl",
            _ => null,
        }))
            resolved = resolved with { CuNNy = selection.CuNNy };
        if (selection.AdaptiveSharpen && Add(null, "igv/adaptive-sharpen_luma.glsl"))
            resolved = resolved with { AdaptiveSharpen = true };
        if (store.ResolveCustomShader(selection.CustomShaderFile) is { } customShader)
        {
            shaders.Add(customShader);
            resolved = resolved with { CustomShaderFile = selection.CustomShaderFile };
        }
        return ([.. shaders.Distinct(StringComparer.OrdinalIgnoreCase)], resolved);

        bool Add(string? pack, string? relativePath)
        {
            if (relativePath is null || store.ResolveShaderFile(pack, relativePath) is not { } path) return false;
            shaders.Add(path);
            return true;
        }
    }

    private static string[] Anime4KFiles(Anime4KMode mode) => mode switch
    {
        Anime4KMode.LowA => [Clamp, RestoreM, UpscaleM, Down2, Down4, UpscaleS],
        Anime4KMode.LowB => [Clamp, SoftM, UpscaleM, Down2, Down4, UpscaleS],
        Anime4KMode.LowC => [Clamp, DenoiseM, Down2, Down4, UpscaleS],
        Anime4KMode.LowAA => [Clamp, RestoreM, UpscaleM, RestoreS, Down2, Down4, UpscaleS],
        Anime4KMode.LowBB => [Clamp, SoftM, UpscaleM, Down2, Down4, SoftS, UpscaleS],
        Anime4KMode.LowCA => [Clamp, DenoiseM, Down2, Down4, RestoreS, UpscaleS],
        Anime4KMode.HighA => [Clamp, RestoreVL, UpscaleVL, Down2, Down4, UpscaleM],
        Anime4KMode.HighB => [Clamp, SoftVL, UpscaleVL, Down2, Down4, UpscaleM],
        Anime4KMode.HighC => [Clamp, DenoiseVL, Down2, Down4, UpscaleM],
        Anime4KMode.HighAA => [Clamp, RestoreVL, UpscaleVL, Down2, Down4, RestoreM, UpscaleM],
        Anime4KMode.HighBB => [Clamp, SoftVL, UpscaleVL, Down2, Down4, SoftM, UpscaleM],
        Anime4KMode.HighCA => [Clamp, DenoiseVL, Down2, Down4, RestoreM, UpscaleM],
        _ => [],
    };
}
