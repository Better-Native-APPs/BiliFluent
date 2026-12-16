// Copyright (c) BiliFluent. All rights reserved.

using System.Globalization;

namespace BiliCopilot.UI.Controls.Core;

/// <summary>Stable, culture-independent fields for a complete player automation snapshot.</summary>
internal static class PlayerAutomationStatusFormatter
{
    public static string State(string state, bool connecting, bool loading, string? error)
        => !string.IsNullOrWhiteSpace(error) ? "Error"
            : connecting ? "Loading"
            : state is "Buffering" or "Seeking" ? "Buffering"
            : loading ? "Loading" : state;

    public static string Format(string mediaType, string state, bool connecting, bool loading,
        double volume, bool muted, double speed, bool danmaku, string? error)
    {
        var status = string.Create(CultureInfo.InvariantCulture,
            $"Type={mediaType}; State={State(state, connecting, loading, error)}; Volume={volume:0.##}; Muted={muted}; Speed={speed:0.##}x; Danmaku={(danmaku ? "On" : "Off")}");
        return string.IsNullOrWhiteSpace(error) ? status : $"{status}; Error={Clean(error)}";
    }

    private static string Clean(string value)
        => string.Join(" ", value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Replace(';', ',');
}
