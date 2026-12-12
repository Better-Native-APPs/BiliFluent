// Copyright (c) BiliFluent. All rights reserved.

namespace BiliCopilot.UI.Features.Playback;

internal enum HardwareVsrVendor
{
    Unknown,
    Nvidia,
    Intel,
    Amd,
}

internal static class HardwareVsrPolicy
{
    internal static HardwareVsrVendor ResolveVendor(uint vendorId) => vendorId switch
    {
        0x10DE => HardwareVsrVendor.Nvidia,
        0x8086 => HardwareVsrVendor.Intel,
        0x1002 => HardwareVsrVendor.Amd,
        _ => HardwareVsrVendor.Unknown,
    };

    internal static string? GetScalingMode(HardwareVsrVendor vendor) => vendor switch
    {
        HardwareVsrVendor.Nvidia => "nvidia",
        HardwareVsrVendor.Intel => "intel",
        _ => null,
    };
}
