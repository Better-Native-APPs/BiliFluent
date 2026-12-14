// Copyright (c) BiliFluent. All rights reserved.

namespace BiliCopilot.UI.ViewModels.Core;

internal static class WindowTitlePolicy
{
    public static string Format(string? contentTitle, string appName = "BiliFluent")
    {
        var trimmed = string.Join(" ", (contentTitle ?? string.Empty)
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        var suffix = " - " + appName;
        while (trimmed.EndsWith(suffix, StringComparison.Ordinal))
            trimmed = trimmed[..^suffix.Length].TrimEnd();
        return string.IsNullOrWhiteSpace(trimmed) || trimmed == appName ? appName : $"{trimmed} - {appName}";
    }
}
