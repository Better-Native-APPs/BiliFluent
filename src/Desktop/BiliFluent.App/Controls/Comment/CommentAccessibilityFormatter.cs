// Copyright (c) Bili Copilot. All rights reserved.

using System.Globalization;
using System.Security.Cryptography;

namespace BiliCopilot.UI.Controls.Comment;

/// <summary>Localized state labels supplied by the comment view model.</summary>
internal sealed record CommentAccessibilityLabels(
    string Pinned,
    string UpAuthor,
    string Liked,
    string ReplyCountFormat,
    string Collapsed,
    string Expanded);

/// <summary>Pure formatting for comment groups and their actions.</summary>
internal static class CommentAccessibilityFormatter
{
    internal const int MaximumBodyTextElements = 240;

    public static string Normalize(string? text)
        => string.Join(' ', (text ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    public static string FormatName(string template, string author, string body, int likeCount, string publishTime)
    {
        var normalizedBody = Normalize(body);
        var elements = new StringInfo(normalizedBody);
        if (elements.LengthInTextElements > MaximumBodyTextElements)
        {
            normalizedBody = elements.SubstringByTextElements(0, MaximumBodyTextElements) + "…";
        }

        return string.Format(CultureInfo.CurrentCulture, template, Normalize(author), normalizedBody, likeCount, Normalize(publishTime));
    }

    public static string FormatAutomationId(string? id, string author, string body, string publishTime)
    {
        if (!string.IsNullOrWhiteSpace(id) && id.Trim() != "0")
        {
            return $"CommentItem_{id.Trim()}";
        }

        var identity = $"{Normalize(author)}\n{Normalize(body)}\n{Normalize(publishTime)}";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(identity));
        return $"CommentItem_Fallback_{Convert.ToHexString(hash.AsSpan(0, 8))}";
    }

    public static string FormatItemStatus(
        bool isTop,
        bool isUpAuthor,
        bool isLiked,
        int replyCount,
        bool hasTreeChildren,
        bool isCollapsed,
        CommentAccessibilityLabels labels)
    {
        var status = new List<string>();
        if (isTop)
        {
            status.Add(labels.Pinned);
        }

        if (isUpAuthor)
        {
            status.Add(labels.UpAuthor);
        }

        if (isLiked)
        {
            status.Add(labels.Liked);
        }

        if (replyCount > 0)
        {
            status.Add(string.Format(CultureInfo.CurrentCulture, labels.ReplyCountFormat, replyCount));
        }

        if (hasTreeChildren)
        {
            status.Add(isCollapsed ? labels.Collapsed : labels.Expanded);
        }

        return string.Join(", ", status);
    }

    public static string FormatLikeButtonName(bool isLiked, int likeCount, string likeTemplate, string likedTemplate)
        => string.Format(CultureInfo.CurrentCulture, isLiked ? likedTemplate : likeTemplate, likeCount);

    public static string FormatAvatarName(string template, string author)
        => string.Format(CultureInfo.CurrentCulture, template, Normalize(author));
}
