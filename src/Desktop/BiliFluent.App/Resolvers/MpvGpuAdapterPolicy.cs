// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.Models.Constants;
using Richasy.MpvKernel.Core.Enums;

namespace BiliCopilot.UI.Resolvers;

internal readonly record struct MpvGpuAdapterPlan(
    GpuApiType? GpuApi,
    string? PreferredAdapterName,
    string? EffectiveD3D11Adapter,
    string? EffectiveVulkanDevice,
    RenderAdapterSelection Selection);

internal static class MpvGpuAdapterPolicy
{
    internal static GpuApiType? ResolveGpuApi(PreferDecodeType decodeType, bool hasCustomConfig)
    {
        if (hasCustomConfig || decodeType == PreferDecodeType.Custom)
        {
            return null;
        }

        return decodeType == PreferDecodeType.Vulkan ? GpuApiType.Vulkan : GpuApiType.D3D11;
    }

    internal static string? SelectPreferredAdapterName(
        PreferDecodeType decodeType,
        bool hasCustomConfig,
        string? d3d11AdapterName,
        string? vulkanDeviceName)
    {
        var gpuApi = ResolveGpuApi(decodeType, hasCustomConfig);
        return gpuApi switch
        {
            GpuApiType.D3D11 => MpvRenderProfilePolicy.NormalizeAdapterPreference(d3d11AdapterName),
            GpuApiType.Vulkan => MpvRenderProfilePolicy.NormalizeAdapterPreference(vulkanDeviceName),
            _ => null,
        };
    }

    internal static MpvGpuAdapterPlan Resolve(
        PreferDecodeType decodeType,
        bool hasCustomConfig,
        string? d3d11AdapterName,
        string? vulkanDeviceName,
        RenderAdapterSelection selection)
    {
        var gpuApi = ResolveGpuApi(decodeType, hasCustomConfig);
        var preferred = SelectPreferredAdapterName(decodeType, hasCustomConfig, d3d11AdapterName, vulkanDeviceName);
        var effectiveName = selection.AdapterMatched ? selection.MatchedAdapterName : null;

        return new MpvGpuAdapterPlan(
            GpuApi: gpuApi,
            PreferredAdapterName: preferred,
            EffectiveD3D11Adapter: gpuApi == GpuApiType.D3D11 ? effectiveName : null,
            EffectiveVulkanDevice: gpuApi == GpuApiType.Vulkan ? effectiveName : null,
            Selection: selection);
    }
}
