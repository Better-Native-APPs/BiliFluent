using Richasy.BiliKernel.Models.Media;

namespace Richasy.BiliKernel.Services.Media.Core;

internal static class PlaybackRestrictionPolicy
{
    internal static PlaybackRestriction? FromApiMessage(string? message)
    {
        if (string.IsNullOrWhiteSpace(message)) return null;
        if (ContainsAny(message, "充电专属", "充电专享", "充电后", "专属充电", "充电用户"))
            return PlaybackRestriction.CreatorSupport;
        if (ContainsAny(message, "大会员", "VIP only", "VIP required"))
            return PlaybackRestriction.Vip;
        if (ContainsAny(message, "付费", "购买后", "请购买", "需要购买", "尚未购买", "purchase required"))
            return PlaybackRestriction.Purchase;
        return null;
    }

    internal static PlaybackRestriction? FromVideoDetail(bool creatorExclusive, bool paid)
        => creatorExclusive ? PlaybackRestriction.CreatorSupport : paid ? PlaybackRestriction.Purchase : null;

    private static bool ContainsAny(string message, params string[] values)
#if NETSTANDARD2_0
        => values.Any(value => message.IndexOf(value, StringComparison.OrdinalIgnoreCase) >= 0);
#else
        => values.Any(value => message.Contains(value, StringComparison.OrdinalIgnoreCase));
#endif
}
