// Copyright (c) Bili Copilot. All rights reserved.

using System.Globalization;

namespace BiliCopilot.UI.Controls.Danmaku;

internal sealed record MpvAssDanmakuItem(double Start, int Mode, double FontSize, string Text, uint Color)
{
    internal double StartX { get; init; }
    internal double StartY { get; init; }
    internal double EndX { get; init; }
    internal double EndY { get; init; }
    internal bool IsStartXRelative { get; init; }
    internal bool IsStartYRelative { get; init; }
    internal bool IsEndXRelative { get; init; }
    internal bool IsEndYRelative { get; init; }
    internal byte StartAlpha { get; init; } = byte.MaxValue;
    internal byte EndAlpha { get; init; } = byte.MaxValue;
    internal ulong DurationMs { get; init; }
    internal ulong TranslationDurationMs { get; init; }
    internal ulong TranslationDelayMs { get; init; }
    internal double RotateZ { get; init; }
    internal double RotateY { get; init; }
    internal bool HasOutline { get; init; } = true;
    internal bool KeepDefinedFontSize { get; init; }
    internal string? FontFamily { get; init; }
}

internal sealed record MpvAssDanmakuStyle(
    string FontFamily,
    double FontScale,
    bool Bold,
    double Opacity,
    double Outline,
    double Area,
    double Speed,
    bool Rolling,
    bool Top,
    bool Bottom,
    bool Limit,
    double PanelWidth,
    double PanelHeight,
    double RasterizationScale)
{
    internal bool Advanced { get; init; } = true;
}

/// <summary>
/// Creates positioned ASS events using independent lane admission and linear collision tests.
/// All sizes are converted from panel DIPs to the video's script coordinate system.
/// </summary>
internal static class MpvAssDanmakuDocument
{
    private const int ScriptHeight = 1080;
    // danmaku2ass uses BiliPlayerSize = (672, 438) for Bilibili's Flash positioning canvas.
    private const int AdvancedReferenceWidth = 672;
    private const int AdvancedReferenceHeight = 438;

    internal static string Build(
        IEnumerable<MpvAssDanmakuItem> items,
        MpvAssDanmakuStyle style,
        double aspect,
        CancellationToken token,
        out int eventCount)
    {
        aspect = double.IsFinite(aspect) && aspect > 0 ? aspect : 16d / 9;
        var width = Math.Max(1, (int)Math.Round(ScriptHeight * aspect));
        var videoHeight = Math.Min(style.PanelHeight, style.PanelWidth / aspect);
        var scale = ScriptHeight / Math.Max(1, videoHeight);
        var outline = style.Outline * scale;
        // Normal Bilibili size 25 has already been adjusted to 22 by the common parser.
        var normalFontSize = GetDipFontSize(22, style) * scale;
        var laneHeight = Math.Max(1, (normalFontSize * 1.2) + (2 * outline));
        var areaHeight = ScriptHeight * Math.Clamp(style.Area, 0.05, 1);
        var laneCount = Math.Max(1, (int)Math.Floor(areaHeight / laneHeight));
        var scrolling = new RollingEvent?[laneCount];
        var top = new double[laneCount];
        var bottom = new double[laneCount];
        var active = new PriorityQueue<double, double>();
        var rollingSpeed = 100 * Math.Max(0.1, style.Speed) * scale;
        var alpha = (int)Math.Round((1 - Math.Clamp(style.Opacity, 0, 1)) * 255);
        var font = style.FontFamily.Replace(',', ' ').Replace('\r', ' ').Replace('\n', ' ');
        var builder = new StringBuilder();
        builder.AppendLine("[Script Info]")
            .AppendLine("ScriptType: v4.00+")
            .AppendLine(FormattableString.Invariant($"PlayResX: {width}"))
            .AppendLine("PlayResY: 1080")
            .AppendLine("WrapStyle: 2")
            .AppendLine("ScaledBorderAndShadow: yes")
            .AppendLine("[V4+ Styles]")
            .AppendLine("Format: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, OutlineColour, BackColour, Bold, Italic, Underline, StrikeOut, ScaleX, ScaleY, Spacing, Angle, BorderStyle, Outline, Shadow, Alignment, MarginL, MarginR, MarginV, Encoding")
            .AppendLine(FormattableString.Invariant($"Style: Danmaku,{font},{Number(normalFontSize)},&H{alpha:X2}FFFFFF,&H{alpha:X2}FFFFFF,&H{alpha:X2}000000,&HFF000000,{(style.Bold ? -1 : 0)},0,0,0,100,100,0,0,1,{Number(outline)},0,7,0,0,0,1"))
            .AppendLine("[Events]")
            .AppendLine("Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text");

        eventCount = 0;
        foreach (var item in items.OrderBy(p => p.Start))
        {
            token.ThrowIfCancellationRequested();
            var advanced = item.Mode == 7;
            var rolling = item.Mode is 1 or 6;
            if (advanced && !style.Advanced) continue;
            if (!advanced && (!rolling || !style.Rolling) && (item.Mode != 5 || !style.Top) && (item.Mode != 4 || !style.Bottom)) continue;
            var text = Escape(item.Text, advanced);
            if (text.Length == 0) continue;
            var start = Math.Max(0, item.Start);
            var fontSize = GetDipFontSize(item.FontSize, style, advanced && item.KeepDefinedFontSize) * scale;
            var span = Math.Min(laneCount, Math.Max(1, (int)Math.Ceiling(((fontSize * 1.2) + (2 * outline)) / laneHeight)));
            var end = start + 4;
            string position;
            if (advanced)
            {
                if (item.DurationMs == 0) continue;
                end = start + (item.DurationMs / 1000d);
                position = AdvancedOverrides(item, width, style.Opacity);
            }
            else if (rolling)
            {
                while (active.TryPeek(out var expiry, out _) && expiry <= start) active.Dequeue();
                if (style.Limit && active.Count >= 20) continue;
                var textWidth = EstimateWidth(text, fontSize, style.Bold) + (2 * outline);
                // Match Win2D's 100 DIPs/s per speed unit and its capped rasterized-width boost.
                var widthBoost = 1 + Math.Min((textWidth / scale) * style.RasterizationScale * 0.0015, 0.2);
                var duration = (width + textWidth) / (rollingSpeed * widthBoost);
                end = start + duration;
                var current = new RollingEvent(start, end, textWidth, (width + textWidth) / duration, item.Mode);
                var lane = FindRollingLane(scrolling, span, current, width, outline + 2);
                if (lane < 0) continue;
                for (var row = lane; row < lane + span; row++) scrolling[row] = current;
                active.Enqueue(end, end);
                var y = (lane * laneHeight) + outline;
                position = item.Mode == 6
                    ? $"\\an7\\move({Number(-textWidth)},{Number(y)},{width.ToString(CultureInfo.InvariantCulture)},{Number(y)})"
                    : $"\\an7\\move({width.ToString(CultureInfo.InvariantCulture)},{Number(y)},{Number(-textWidth)},{Number(y)})";
            }
            else
            {
                var lanes = item.Mode == 5 ? top : bottom;
                var lane = FindFixedLane(lanes, span, start);
                if (lane < 0) continue;
                for (var row = lane; row < lane + span; row++) lanes[row] = end;
                var y = item.Mode == 5 ? (lane * laneHeight) + outline : ScriptHeight - (lane * laneHeight) - outline;
                position = $"\\an{(item.Mode == 5 ? 8 : 2)}\\pos({Number(width / 2d)},{Number(y)})";
            }

            var color = item.Color & 0xFFFFFF;
            var red = (color >> 16) & 255;
            var green = (color >> 8) & 255;
            var blue = color & 255;
            var border = ((red * 299) + (green * 587) + (blue * 114)) < 60000 ? "FFFFFF" : "000000";
            var primary = color == 0xFFFFFF ? string.Empty : FormattableString.Invariant($"\\c&H{blue:X2}{green:X2}{red:X2}&");
            builder.Append(advanced ? "Dialogue: 1," : "Dialogue: 0,").Append(Time(start)).Append(',').Append(Time(end))
                .Append(",Danmaku,,0,0,0,,{").Append(position)
                .Append("\\fs").Append(Number(fontSize)).Append(primary)
                .Append("\\3c&H").Append(border).Append("&}").AppendLine(text);
            eventCount++;
        }

        return builder.ToString();
    }

    private static string AdvancedOverrides(MpvAssDanmakuItem item, int width, double opacity)
    {
        var startX = AdvancedCoordinate(item.StartX, item.IsStartXRelative, width, AdvancedReferenceWidth);
        var startY = AdvancedCoordinate(item.StartY, item.IsStartYRelative, ScriptHeight, AdvancedReferenceHeight);
        var endX = AdvancedCoordinate(item.EndX, item.IsEndXRelative, width, AdvancedReferenceWidth);
        var endY = AdvancedCoordinate(item.EndY, item.IsEndYRelative, ScriptHeight, AdvancedReferenceHeight);
        var position = startX == endX && startY == endY
            ? $"\\an7\\pos({Number(startX)},{Number(startY)})"
            : $"\\an7\\move({Number(startX)},{Number(startY)},{Number(endX)},{Number(endY)},{Number(item.TranslationDelayMs)},{Number((double)item.TranslationDelayMs + item.TranslationDurationMs)})";
        opacity = Math.Clamp(opacity, 0, 1);
        var startAlpha = (int)Math.Round(255 - (item.StartAlpha * opacity));
        var endAlpha = (int)Math.Round(255 - (item.EndAlpha * opacity));
        // Win2D initialization only stores the Flash angles; it does not render them.
        // Use the simple-axis sign convention from danmaku2ass's ConvertFlashRotation:
        // Flash +Z is clockwise on a Y-down screen, unlike ASS +frz; Y is also inverted.
        // Combined-axis Euler conversion and perspective scaling are not included.
        var builder = new StringBuilder(position)
            .Append("\\frz").Append(Number(-item.RotateZ))
            .Append("\\fry").Append(Number(-item.RotateY))
            .Append("\\alpha&H").Append(startAlpha.ToString("X2", CultureInfo.InvariantCulture)).Append('&');
        if (startAlpha != endAlpha)
        {
            builder.Append("\\t(0,").Append(item.DurationMs.ToString(CultureInfo.InvariantCulture))
                .Append(",\\alpha&H").Append(endAlpha.ToString("X2", CultureInfo.InvariantCulture)).Append("&)");
        }

        if (!item.HasOutline) builder.Append("\\bord0");
        if (!string.IsNullOrWhiteSpace(item.FontFamily)) builder.Append("\\fn").Append(Escape(item.FontFamily));
        return builder.ToString();
    }

    private static double AdvancedCoordinate(double value, bool relative, int resolution, int reference)
        => relative ? value * resolution : value * resolution / reference;

    private static int FindRollingLane(RollingEvent?[] lanes, int span, RollingEvent current, double width, double gap)
    {
        for (var lane = 0; lane <= lanes.Length - span; lane++)
        {
            var fits = true;
            for (var row = lane; row < lane + span; row++)
            {
                var previous = lanes[row];
                if (previous is null || previous.End <= current.Start) continue;
                // Opposite directions cannot safely share a lane until the earlier event exits.
                // In a common direction the gap is linear, so testing both endpoints is sufficient.
                var until = Math.Min(previous.End, current.End);
                if (previous.Mode != current.Mode || Separation(current.Start) < gap || Separation(until) < gap)
                {
                    fits = false;
                    break;
                }

                double Separation(double time)
                    => (width - (current.Speed * (time - current.Start)))
                        - (width + previous.Width - (previous.Speed * (time - previous.Start)));
            }

            if (fits) return lane;
        }

        return -1;
    }

    private static int FindFixedLane(double[] lanes, int span, double start)
    {
        for (var lane = 0; lane <= lanes.Length - span; lane++)
        {
            var fits = true;
            for (var row = lane; row < lane + span; row++)
            {
                if (lanes[row] > start) { fits = false; break; }
            }

            if (fits) return lane;
        }

        return -1;
    }

    private static double EstimateWidth(string text, double fontSize, bool bold)
    {
        var em = 0d;
        foreach (var rune in text.EnumerateRunes())
        {
            em += rune.Value <= 0x7F ? 0.55
                : rune.Value is >= 0x2E80 and <= 0xA4CF or >= 0xAC00 and <= 0xD7AF or >= 0xF900 and <= 0xFAFF
                    or >= 0xFE10 and <= 0xFE6F or >= 0xFF01 and <= 0xFF60 or >= 0x1F000 ? 1 : 0.7;
        }

        return em * fontSize * (bold ? 1.05 : 1);
    }

    private static double GetDipFontSize(double baseSize, MpvAssDanmakuStyle style, bool keepDefinedFontSize = false)
    {
        // Match the Win2D renderer's 800-pixel narrow-window adjustment, integer font
        // rounding and final inverse-rasterization drawing transform without creating a canvas.
        var raster = style.RasterizationScale;
        var canvasWidth = style.PanelWidth * raster;
        var size = baseSize;
        if (!keepDefinedFontSize)
        {
            size *= style.FontScale;
            if (canvasWidth < 800)
            {
                size *= canvasWidth / 800;
                if (size >= 30) size *= 0.75;
            }
        }

        size = Math.Max(2, (int)size);
        if (canvasWidth > 800) size *= raster;
        return size / raster;
    }

    private static string Escape(string text, bool preserveLineBreaks = false)
    {
        if (preserveLineBreaks)
        {
            text = text.Replace("/n", "\n", StringComparison.Ordinal).Replace("\\n", "\n", StringComparison.Ordinal)
                .Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        }

        text = text.Replace('\\', '＼').Replace('{', '｛').Replace('}', '｝');
        return preserveLineBreaks ? text.Trim().Replace("\n", "\\N", StringComparison.Ordinal)
            : text.Replace('\r', ' ').Replace('\n', ' ').Trim();
    }

    private static string Number(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    private static string Time(double seconds)
    {
        var centiseconds = (long)Math.Round(seconds * 100);
        return FormattableString.Invariant($"{centiseconds / 360000}:{centiseconds / 6000 % 60:00}:{centiseconds / 100 % 60:00}.{centiseconds % 100:00}");
    }

    private sealed record RollingEvent(double Start, double End, double Width, double Speed, int Mode);
}
