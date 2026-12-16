// Copyright (c) Bili Copilot. All rights reserved.

using System.Globalization;
using System.Security.Cryptography;

namespace BiliCopilot.UI.Controls.Components;

/// <summary>Formats card semantics without requiring WinUI or an application resource loader.</summary>
internal static class CardAccessibilityFormatter
{
    private static bool IsChinese => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "zh";

    internal static string Id(string cardType, string? id, params string?[] identityParts)
    {
        var key = id?.Trim();
        if (!string.IsNullOrEmpty(key))
        {
            return key.Length <= 96 && key.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')
                ? $"{cardType}_{key}"
                : $"{cardType}_encoded_{Hash([key])}";
        }

        return $"{cardType}_missing_{Hash(identityParts)}";
    }

    internal static string VideoName(string? title, string? author, double? plays, string? duration, string? favoriteStatus)
        => Join(
            MissingTitle(title, "无标题视频", "Untitled video"),
            Label("UP 主", "Uploader", author),
            Label("播放量", "Plays", Count(plays)),
            Label("时长", "Duration", duration),
            favoriteStatus);

    internal static string VideoStatus(string? watchMark, string? progress, string? favoriteStatus, bool isSelected)
        => Join(
            isSelected ? Text("正在播放", "Playing") : null,
            !string.IsNullOrWhiteSpace(watchMark)
                ? watchMark
                : string.IsNullOrWhiteSpace(progress) ? null : Text($"看到 {progress}", $"Watched to {progress}"),
            favoriteStatus);

    internal static string InvalidFavoriteStatus(bool invalid, bool restoring, bool restored)
        => !invalid ? string.Empty
            : restoring ? Text("失效收藏，正在恢复视频信息", "Unavailable favorite, restoring video information")
            : restored ? Text("失效收藏，视频信息已恢复", "Unavailable favorite, video information restored")
            : Text("失效收藏", "Unavailable favorite");

    internal static string SeasonName(string? title, string? subtitle, string? progress, string? badge, double? score)
        => Join(
            MissingTitle(title, "无标题剧集", "Untitled series"),
            subtitle,
            progress,
            badge,
            Label("评分", "Rating", score is > 0 and <= 10 ? score.Value.ToString("0.##", CultureInfo.CurrentUICulture) : null));

    internal static string SeasonStatus(bool isSelected, bool? isFollowing, bool wantWatch, bool watching, bool watched)
        => Join(
            isSelected ? Text("正在播放", "Playing") : null,
            wantWatch ? Text("想看", "Want to watch")
            : watching ? Text("在看", "Watching")
            : watched ? Text("已看", "Watched")
            : isFollowing is true ? Text("已追番或追剧", "Following")
            : isFollowing is false ? Text("未追番或追剧", "Not following") : null);

    internal static string EpisodeName(string? title, string? subtitle, int? index, string? badge, bool isPreview, string? duration)
        => Join(
            MissingTitle(title, "无标题分集", "Untitled episode"),
            subtitle,
            index is > 0 ? Text($"第 {index.Value.ToString(CultureInfo.CurrentUICulture)} 集", $"Episode {index.Value.ToString(CultureInfo.CurrentUICulture)}") : null,
            !string.IsNullOrWhiteSpace(badge) ? badge : isPreview ? Text("预告", "Preview") : null,
            Label("时长", "Duration", duration));

    internal static string EpisodeStatus(bool isSelected, string? watchMark)
        => Join(isSelected ? Text("正在播放", "Playing") : null, watchMark);

    internal static string LiveName(string? title, string? author, string? category, double? viewers)
        => Join(
            MissingTitle(title, "无标题直播间", "Untitled live room"),
            Label("主播", "Streamer", author),
            Label("分区", "Category", category),
            Label("观看人数", "Viewers", Count(viewers)));

    internal static string LiveStatus(bool? isLive)
        => isLive switch { true => Text("直播中", "Live"), false => Text("未开播", "Offline"), _ => string.Empty };

    internal static string ArticleName(string? title, string? author, double? reads, double? likes)
        => Join(
            MissingTitle(title, "无标题专栏", "Untitled article"),
            Label("作者", "Author", author),
            Label("阅读量", "Reads", Count(reads)),
            Label("点赞数", "Likes", Count(likes)));

    internal static string MomentName(string? title, string? author, string? description)
    {
        var name = Join(string.IsNullOrWhiteSpace(title) ? description : title, Label("发布者", "Posted by", author));
        return name.Length == 0 ? Text("动态", "Post") : name;
    }

    internal static string MomentStatus(string? watchMark) => Join(watchMark);

    internal static string MomentLikeName(bool isLiked, double? likes)
        => Join(
            isLiked ? Text("已点赞", "Liked") : Text("点赞", "Like"),
            Count(likes) is { } count ? Text($"当前 {count} 赞", $"{count} likes") : null);

    internal static string MomentCommentName(double? comments)
        => Join(Text("评论", "Comments"), Count(comments) is { } count ? Text($"当前 {count} 条", $"{count} comments") : null);

    internal static string UserFollowName(bool isFollowed, string? name)
    {
        var action = isFollowed ? Text("已关注", "Following") : Text("关注", "Follow");
        return string.IsNullOrWhiteSpace(name) ? action : $"{action} {name.Trim()}";
    }

    internal static string UserStatus(bool isVip, int? level)
        => Join(isVip ? Text("大会员", "VIP") : null, Label("等级", "Level", Count(level)));

    internal static string NotifyName(string? subtitle, string? actor, string? message, string? source)
    {
        var name = Join(string.IsNullOrWhiteSpace(subtitle) ? actor : subtitle, message, source);
        return name.Length == 0 ? Text("通知", "Notification") : name;
    }

    private static string Text(string chinese, string english) => IsChinese ? chinese : english;

    private static string MissingTitle(string? title, string chinese, string english)
        => string.IsNullOrWhiteSpace(title) ? Text(chinese, english) : title;

    private static string? Label(string chinese, string english, string? value)
        => string.IsNullOrWhiteSpace(value) ? null : Text($"{chinese} {value.Trim()}", $"{english}: {value.Trim()}");

    private static string? Count(double? value)
        => value is >= 0 && double.IsFinite(value.Value) ? value.Value.ToString("N0", CultureInfo.CurrentUICulture) : null;

    private static string Join(params string?[] parts)
        => string.Join(Text("，", ", "), parts.Select(p => p?.Trim()).Where(p => !string.IsNullOrEmpty(p)).Distinct(StringComparer.Ordinal));

    private static string Hash(string?[] parts)
    {
        // Length-prefix the fields so different tuples cannot hash from the same input.
        var input = string.Concat(parts.Select(part => part is null ? "-:" : $"{part.Length.ToString(CultureInfo.InvariantCulture)}:{part}"));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(input)).AsSpan(0, 12));
    }
}
