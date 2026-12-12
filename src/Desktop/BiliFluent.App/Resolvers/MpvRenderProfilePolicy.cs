// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.Models.Constants;

namespace BiliCopilot.UI.Resolvers;

internal readonly record struct RenderAdapterInfo(bool QuerySucceeded, uint VendorId, ulong DedicatedVideoMemory, bool IsSoftware = false)
{
    public ulong DedicatedMebibytes => DedicatedVideoMemory / (1024 * 1024);
}

internal readonly record struct DxgiAdapterEntry(string Description, uint VendorId, ulong DedicatedVideoMemory, bool IsSoftware)
{
    internal RenderAdapterInfo ToRenderAdapterInfo()
        => new(true, VendorId, DedicatedVideoMemory, IsSoftware);
}

internal readonly record struct RenderAdapterSelection(
    RenderAdapterInfo Adapter,
    string? MatchedAdapterName,
    bool AdapterMatched,
    bool WasPreferredRequested);

internal readonly record struct RenderProfileDecision(bool UseFast, string Reason);

internal static class MpvRenderProfilePolicy
{
    internal const ulong WeakGpuMemoryThreshold = 1536UL * 1024 * 1024;

    internal static bool IsLowPowerForShaders(RenderProfileDecision profile, RenderAdapterInfo adapter)
        => profile.UseFast || !adapter.QuerySucceeded || adapter.IsSoftware || adapter.VendorId == 0x1414
            || adapter.DedicatedVideoMemory < WeakGpuMemoryThreshold;

    internal static string? NormalizeAdapterPreference(string? adapterName)
    {
        if (string.IsNullOrWhiteSpace(adapterName))
        {
            return null;
        }

        var trimmed = adapterName.Trim();
        return string.Equals(trimmed, "Auto", StringComparison.OrdinalIgnoreCase) ? null : trimmed;
    }

    internal static RenderProfileDecision Decide(MpvBuiltInProfile setting, RenderAdapterInfo adapter, bool hasCustomConfig = false)
    {
        if (hasCustomConfig || setting != MpvBuiltInProfile.Auto)
        {
            return new(!hasCustomConfig && setting == MpvBuiltInProfile.Fast, "manual");
        }

        if (!adapter.QuerySucceeded)
        {
            return new(false, "query-failed");
        }

        if (adapter.VendorId == 0x1414)
        {
            return new(true, "software");
        }

        return adapter.DedicatedVideoMemory < WeakGpuMemoryThreshold
            ? new(true, "weak-gpu")
            : new(false, "capable-gpu");
    }

    internal static int ToComboBoxIndex(MpvBuiltInProfile setting)
        => setting switch
        {
            MpvBuiltInProfile.HighQuality => 1,
            MpvBuiltInProfile.Fast => 2,
            _ => 0,
        };

    internal static MpvBuiltInProfile FromComboBoxIndex(int index)
        => index switch
        {
            1 => MpvBuiltInProfile.HighQuality,
            2 => MpvBuiltInProfile.Fast,
            _ => MpvBuiltInProfile.Auto,
        };
}
