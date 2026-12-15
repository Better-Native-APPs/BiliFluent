// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.Controls.Comment;
using BiliCopilot.UI.Models.Constants;
using BiliCopilot.UI.Toolkits;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.Globalization;

namespace BiliCopilot.UI.ViewModels.Items;

public sealed partial class CommentItemViewModel
{
    private int _descendantCount;

    internal event EventHandler? SubtreeCollapseChanged;

    /// <summary>平台提供的直接父评论 Id.</summary>
    public string? ParentId => Data.ParentId;

    /// <summary>作者是否为内容发布者.</summary>
    public bool IsUpAuthor => Data.IsUpAuthor is true;

    /// <summary>显示层级；实际树关系不受显示层级限制.</summary>
    [ObservableProperty]
    public partial int Depth { get; private set; }

    /// <summary>已加载的回复中是否存在子节点.</summary>
    public bool HasTreeChildren => _descendantCount > 0;

    /// <summary>此节点是否收起后代.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HiddenDescendantCount), nameof(CollapsedSummaryText), nameof(ViewAllRepliesText))]
    public partial bool IsSubtreeCollapsed { get; private set; }

    /// <summary>收起后隐藏的已加载回复数.</summary>
    public int HiddenDescendantCount => IsSubtreeCollapsed ? _descendantCount : 0;

    /// <summary>收起后显示的摘要.</summary>
    public string CollapsedSummaryText => HiddenDescendantCount > 0
        ? FormatReplyCount(StringNames.CollapsedRepliesFormat, HiddenDescendantCount)
        : string.Empty;

    /// <summary>发布时间与属地（不带多余「IP属地：」前缀）.</summary>
    public string MetaLineText => CommentTreeBuilder.FormatTimeAndLocation(RelativeTime, Data.IpLocation);

    /// <summary>主列表当前可见的回复预览，按树序排列.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<CommentItemViewModel> PreviewReplies { get; internal set; } = [];

    /// <summary>查看全部回复的入口文本：仅在未收起且存在尚未内联展示的更多回复时显示，避免与收起摘要或已全量展示的预览重复.</summary>
    public string ViewAllRepliesText => !IsSubtreeCollapsed && ChildCount > _descendantCount
        ? FormatReplyCount(StringNames.ViewAllRepliesFormat, ChildCount)
        : string.Empty;

    internal void SetTreePosition(int depth, int descendantCount)
    {
        Depth = depth;
        if (_descendantCount == descendantCount)
        {
            return;
        }

        var hadChildren = HasTreeChildren;
        _descendantCount = descendantCount;
        OnPropertyChanged(nameof(AccessibleItemStatus));
        OnPropertyChanged(nameof(ViewAllRepliesText));
        if (hadChildren != HasTreeChildren)
        {
            OnPropertyChanged(nameof(HasTreeChildren));
            ToggleSubtreeCollapsedCommand.NotifyCanExecuteChanged();
        }

        if (!HasTreeChildren && IsSubtreeCollapsed)
        {
            IsSubtreeCollapsed = false;
        }
        else if (IsSubtreeCollapsed)
        {
            OnPropertyChanged(nameof(HiddenDescendantCount));
            OnPropertyChanged(nameof(CollapsedSummaryText));
        }
    }

    private bool CanToggleSubtreeCollapsed() => HasTreeChildren;

    [RelayCommand(CanExecute = nameof(CanToggleSubtreeCollapsed))]
    private void ToggleSubtreeCollapsed()
    {
        if (HasTreeChildren)
        {
            IsSubtreeCollapsed = !IsSubtreeCollapsed;
            SubtreeCollapseChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private static string FormatReplyCount(StringNames key, int count)
        => string.Format(CultureInfo.CurrentCulture, ResourceToolkit.GetLocalizedString(key), count);
}
