// Copyright (c) BiliFluent. All rights reserved.

namespace Richasy.BiliKernel.Models.User;

/// <summary>Normalizes the optional region label published by Bilibili.</summary>
public static class IpLocationText
{
    /// <summary>Returns the region without the display prefix, or null when no region is supplied.</summary>
    public static string? Normalize(string? value)
    {
        var region = value?.Trim();
        if (region is null || region.Length == 0)
        {
            return null;
        }

        foreach (var prefix in new[] { "IP属地", "IP 属地", "IP location" })
        {
            if (region.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                region = region.Substring(prefix.Length).TrimStart();
                if (region.Length > 0 && region[0] is ':' or '：')
                {
                    region = region.Substring(1).Trim();
                }

                break;
            }
        }

        return region.Length == 0 ? null : region;
    }
}
