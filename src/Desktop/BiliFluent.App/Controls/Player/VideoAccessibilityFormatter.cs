// Copyright (c) Bili Copilot. All rights reserved.

using Richasy.BiliKernel;
using System.Globalization;

namespace BiliCopilot.UI.Controls.Player;

/// <summary>Pure formatting for video UI Automation metadata.</summary>
internal static class VideoAccessibilityFormatter
{
    public static string GetBvid(string? bvid, string? avId)
    {
        if (!string.IsNullOrWhiteSpace(bvid))
        {
            return bvid.Trim();
        }

        return long.TryParse(avId, NumberStyles.None, CultureInfo.InvariantCulture, out var aid) && aid > 0
            ? AvBvConverter.Av2Bv(aid)
            : string.Empty;
    }

    public static string FormatDetails(string? bvid, string? partition, string bvidTemplate, string partitionTemplate)
    {
        var details = new List<string>(2);
        if (!string.IsNullOrWhiteSpace(bvid))
        {
            details.Add(FormatLabel(bvidTemplate, bvid.Trim()));
        }

        if (!string.IsNullOrWhiteSpace(partition))
        {
            details.Add(FormatLabel(partitionTemplate, partition.Trim()));
        }

        return string.Join(", ", details);
    }

    public static string FormatPartName(int index, string? title)
        => $"P{index.ToString(CultureInfo.InvariantCulture)} {title?.Trim()}".TrimEnd();

    public static string FormatLabel(string template, string? value)
        => string.Format(CultureInfo.CurrentCulture, template, value ?? string.Empty);
}
