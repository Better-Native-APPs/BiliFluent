// Copyright (c) BiliFluent. All rights reserved.

using System.Globalization;

namespace BiliCopilot.UI.Controls.Player;

/// <summary>Pure localized state and count metadata for player actions and live chat.</summary>
internal static class PlayerActionAutomationFormatter
{
    private static bool IsChinese => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "zh";

    public static string ActionStatus(bool selected, string? count)
    {
        var state = IsChinese ? selected ? "已选中" : "未选中" : selected ? "Selected" : "Not selected";
        return string.IsNullOrWhiteSpace(count) ? state : $"{state}; {(IsChinese ? "数量" : "Count")}={count.Trim()}";
    }

    public static string ChatStatus(bool open)
        => IsChinese ? open ? "聊天面板已打开" : "聊天面板已关闭" : open ? "Chat panel open" : "Chat panel closed";

    public static string ChatToggleName(bool open)
        => IsChinese ? open ? "隐藏聊天面板" : "显示聊天面板" : open ? "Hide chat panel" : "Show chat panel";

    public static string Countdown(double remainingMilliseconds)
        => IsChinese ? $"剩余 {Math.Ceiling(remainingMilliseconds / 1000)} 秒" : $"{Math.Ceiling(remainingMilliseconds / 1000)} seconds remaining";

    public static string ActionState(bool selected) => ActionStatus(selected, null);

    public static string PlayCount(double count) => Count(IsChinese ? "播放量" : "Play count", count);
    public static string DanmakuCount(double count) => Count(IsChinese ? "弹幕数" : "Danmaku count", count);
    public static string CommentCount(double count) => Count(IsChinese ? "评论数" : "Comment count", count);
    public static string FollowCount(double count) => Count(IsChinese ? "追番人数" : "Follower count", count);

    private static string Count(string label, double count) => $"{label}: {count.ToString("0", CultureInfo.CurrentCulture)}";

    public static string Thumbnail(int index, int total)
        => IsChinese ? $"图片 {index + 1}，共 {total} 张" : $"Image {index + 1} of {total}";
}
