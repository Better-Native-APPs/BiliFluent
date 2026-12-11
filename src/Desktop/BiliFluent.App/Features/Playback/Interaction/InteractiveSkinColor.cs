// Copyright (c) BiliFluent. All rights reserved.

using System.Globalization;

namespace BiliCopilot.UI.Features.Playback.Interaction;

internal readonly record struct InteractiveRgbaColor(byte A, byte R, byte G, byte B);

/// <summary>Parses Bilibili Stein skin hex colors (RRGGBBAA or RRGGBB) into ARGB channels.</summary>
internal static class InteractiveSkinColor
{
    internal static bool TryParse(string? hex, out InteractiveRgbaColor color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(hex)) return false;
        var span = hex.AsSpan().Trim();
        if (span.Length > 0 && span[0] == '#') span = span[1..];
        if (span.Length is not (6 or 8)) return false;
        if (!TryParseByte(span[..2], out var r)
            || !TryParseByte(span.Slice(2, 2), out var g)
            || !TryParseByte(span.Slice(4, 2), out var b))
        {
            return false;
        }

        byte a = 255;
        if (span.Length == 8 && !TryParseByte(span.Slice(6, 2), out a)) return false;
        color = new(a, r, g, b);
        return true;
    }

    private static bool TryParseByte(ReadOnlySpan<char> pair, out byte value)
        => byte.TryParse(pair, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value);
}
