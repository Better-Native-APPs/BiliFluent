// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.Models.Constants;

namespace BiliCopilot.UI.Resolvers;

internal readonly record struct RenderAdapterInfo(bool QuerySucceeded, uint VendorId, ulong DedicatedVideoMemory)
{
    public ulong DedicatedMebibytes => DedicatedVideoMemory / (1024 * 1024);
}

internal readonly record struct RenderProfileDecision(bool UseFast, string Reason);

internal static class MpvRenderProfilePolicy
{
    internal const ulong WeakGpuMemoryThreshold = 1536UL * 1024 * 1024;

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
