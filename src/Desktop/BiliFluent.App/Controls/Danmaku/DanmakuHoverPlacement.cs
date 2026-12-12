// Copyright (c) Bili Copilot. All rights reserved.

namespace BiliCopilot.UI.Controls.Danmaku;

/// <summary>Places the hover bar in the visible player area, in XamlRoot-relative DIPs.</summary>
internal static class DanmakuHoverPlacement
{
    private const double Gap = 4;

    internal static (double X, double Y) Place(
        double anchorX, (double Top, double Bottom) item, (double Width, double Height) bar,
        (double Left, double Top, double Right, double Bottom) visible)
    {
        var above = item.Top - Gap - bar.Height;
        var below = item.Bottom + Gap;
        // Prefer above, then below. If neither fits, use the side with more room before clamping.
        var y = above >= visible.Top || (below + bar.Height > visible.Bottom
            && item.Top - visible.Top >= visible.Bottom - item.Bottom) ? above : below;
        return (
            Math.Clamp(anchorX - bar.Width / 2, visible.Left, Math.Max(visible.Left, visible.Right - bar.Width)),
            Math.Clamp(y, visible.Top, Math.Max(visible.Top, visible.Bottom - bar.Height)));
    }
}
