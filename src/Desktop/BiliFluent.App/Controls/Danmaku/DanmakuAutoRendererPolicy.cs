using BiliCopilot.UI.Models.Constants;
using Richasy.Danmaku.Enums;
using Richasy.Danmaku.Models;

namespace BiliCopilot.UI.Controls.Danmaku;

internal static class DanmakuAutoRendererPolicy
{
    internal static DanmakuRendererType ResolveEffectiveRenderer(DanmakuRendererType configured, IReadOnlyList<DanmakuItem> filteredItems)
        => configured == DanmakuRendererType.Auto
            ? ResolveAuto(Measure(filteredItems))
            : NormalizeManual(configured);

    // The parser emits timestamp-ordered items. Windows are [start, start + 10s).
    internal static (int Peak10s, bool HasAdvanced) Measure(IReadOnlyList<DanmakuItem> filteredItems)
    {
        var left = 0;
        var peak = 0;
        var hasAdvanced = false;
        for (var right = 0; right < filteredItems.Count; right++)
        {
            var item = filteredItems[right];
            hasAdvanced |= item.Mode == DanmakuMode.Advanced;
            while (item.StartMs - filteredItems[left].StartMs >= 10_000) left++;
            peak = Math.Max(peak, right - left + 1);
        }

        return (peak, hasAdvanced);
    }

    internal static DanmakuRendererType ResolveEffectiveRenderer(DanmakuRendererType configured, (int Peak10s, bool HasAdvanced) metrics)
        => configured == DanmakuRendererType.Auto ? ResolveAuto(metrics) : NormalizeManual(configured);

    private static DanmakuRendererType ResolveAuto((int Peak10s, bool HasAdvanced) metrics)
        => metrics.HasAdvanced || metrics.Peak10s > 80 ? DanmakuRendererType.Win2D : DanmakuRendererType.Composition;

    private static DanmakuRendererType NormalizeManual(DanmakuRendererType configured)
        => configured is DanmakuRendererType.Mpv or DanmakuRendererType.Composition ? configured : DanmakuRendererType.Win2D;
}
