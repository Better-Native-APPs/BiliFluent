// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.Controls.Comment;
using BiliCopilot.UI.Models.Constants;
using BiliCopilot.UI.Toolkits;

namespace BiliCopilot.UI.ViewModels.Items;

public sealed partial class CommentItemViewModel
{
    /// <summary>Author, body, current likes and publication time of this comment.</summary>
    public string AccessibleName => CommentAccessibilityFormatter.FormatName(
        Text(StringNames.CommentNameFormat),
        AccessibleAuthor,
        string.IsNullOrWhiteSpace(Content.Text) ? Text(StringNames.CommentEmptyContent) : Content.Text,
        LikeCount,
        string.IsNullOrWhiteSpace(ActualTime) ? Text(StringNames.CommentUnknownTime) : ActualTime);

    /// <summary>A stable identifier based on the platform comment id.</summary>
    public string AccessibleAutomationId
        => CommentAccessibilityFormatter.FormatAutomationId(Data.Id, UserName, Content.Text, ActualTime);

    /// <summary>Comment and reply-tree state, without concealing child actions.</summary>
    public string AccessibleItemStatus => CommentAccessibilityFormatter.FormatItemStatus(
        IsTop,
        IsUpAuthor,
        IsLiked,
        ChildCount,
        HasTreeChildren,
        IsSubtreeCollapsed,
        new CommentAccessibilityLabels(
            Text(StringNames.CommentPinnedStatus),
            Text(StringNames.CommentUpAuthorStatus),
            Text(StringNames.CommentLikedStatus),
            Text(StringNames.CommentReplyCountStatusFormat),
            Text(StringNames.CommentRepliesCollapsedStatus),
            Text(StringNames.CommentRepliesExpandedStatus)));

    /// <summary>Like action and current count; updates with the like state.</summary>
    public string AccessibleLikeButtonName => CommentAccessibilityFormatter.FormatLikeButtonName(
        IsLiked, LikeCount, Text(StringNames.CommentLikeButtonNameFormat), Text(StringNames.CommentLikedButtonNameFormat));

    /// <summary>Avatar action, including the author's name.</summary>
    public string AccessibleAvatarName
        => CommentAccessibilityFormatter.FormatAvatarName(Text(StringNames.CommentAvatarNameFormat), AccessibleAuthor);

    private string AccessibleAuthor
        => string.IsNullOrWhiteSpace(UserName) ? Text(StringNames.CommentUnknownAuthor) : UserName;

    partial void OnIsLikedChanged(bool value)
    {
        OnPropertyChanged(nameof(AccessibleLikeButtonName));
        OnPropertyChanged(nameof(AccessibleItemStatus));
    }

    partial void OnLikeCountChanged(int value)
    {
        OnPropertyChanged(nameof(AccessibleName));
        OnPropertyChanged(nameof(AccessibleLikeButtonName));
    }

    partial void OnIsSubtreeCollapsedChanged(bool value) => OnPropertyChanged(nameof(AccessibleItemStatus));

    private static string Text(StringNames key) => ResourceToolkit.GetLocalizedString(key);
}
