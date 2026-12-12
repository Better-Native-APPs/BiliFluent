// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.Models.Constants;
using BiliCopilot.UI.SponsorBlock.Content;
using BiliCopilot.UI.Toolkits;
using BiliCopilot.UI.ViewModels.Items;
using Microsoft.UI.Xaml.Automation;
using Richasy.BiliKernel.Models;
using Richasy.WinUIKernel.Share.Base;
using System.ComponentModel;
using System.Windows.Input;

namespace BiliCopilot.UI.Controls.Comment;

/// <summary>
/// 评论控件.
/// </summary>
public sealed partial class CommentItemControl : CommentItemControlBase
{
    /// <summary>
    /// <see cref="ShowMoreCommand"/> 的依赖属性.
    /// </summary>
    public static readonly DependencyProperty ShowMoreCommandProperty =
        DependencyProperty.Register(nameof(ShowMoreCommand), typeof(ICommand), typeof(CommentItemControl), new PropertyMetadata(default));

    /// <summary>
    /// <see cref="IsMoreEnabled"/> 的依赖属性.
    /// </summary>
    public static readonly DependencyProperty IsMoreEnabledProperty =
        DependencyProperty.Register(nameof(IsMoreEnabled), typeof(bool), typeof(CommentItemControl), new PropertyMetadata(true));

    /// <summary>
    /// <see cref="IsReplyEnabled"/> 的依赖属性.
    /// </summary>
    public static readonly DependencyProperty IsReplyEnabledProperty =
        DependencyProperty.Register(nameof(IsReplyEnabled), typeof(bool), typeof(CommentItemControl), new PropertyMetadata(true));

    /// <summary>
    /// <see cref="ShowRootRail"/> 的依赖属性.
    /// </summary>
    public static readonly DependencyProperty ShowRootRailProperty =
        DependencyProperty.Register(nameof(ShowRootRail), typeof(bool), typeof(CommentItemControl), new PropertyMetadata(false, OnTreeLayoutPropertyChanged));

    /// <summary>
    /// <see cref="ShowBottomDivider"/> 的依赖属性.
    /// </summary>
    public static readonly DependencyProperty ShowBottomDividerProperty =
        DependencyProperty.Register(nameof(ShowBottomDivider), typeof(bool), typeof(CommentItemControl), new PropertyMetadata(false, OnTreeLayoutPropertyChanged));

    /// <summary>
    /// <see cref="ChildContent"/> 的依赖属性.
    /// </summary>
    public static readonly DependencyProperty ChildContentProperty =
        DependencyProperty.Register(nameof(ChildContent), typeof(object), typeof(CommentItemControl), new PropertyMetadata(default));

    /// <summary>
    /// <see cref="SponsorSurface"/> 的依赖属性.
    /// </summary>
    public static readonly DependencyProperty SponsorSurfaceProperty =
        DependencyProperty.Register(nameof(SponsorSurface), typeof(ContentSurface), typeof(CommentItemControl), new PropertyMetadata(ContentSurface.Unknown));

    private CommentItemViewModel? _observedViewModel;

    /// <summary>
    /// Initializes a new instance of the <see cref="CommentItemControl"/> class.
    /// </summary>
    public CommentItemControl()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            ObserveViewModel(ViewModel);
            UpdateTimestampSupport(ViewModel);
            UpdateTreeVisuals();
        };
        Unloaded += (_, _) =>
        {
            ObserveViewModel(null);
            DismissItemFlyouts();
        };
    }

    /// <summary>
    /// 显示更多命令.
    /// </summary>
    public ICommand ShowMoreCommand
    {
        get => (ICommand)GetValue(ShowMoreCommandProperty);
        set => SetValue(ShowMoreCommandProperty, value);
    }

    /// <summary>
    /// 是否启用更多.
    /// </summary>
    public bool IsMoreEnabled
    {
        get => (bool)GetValue(IsMoreEnabledProperty);
        set => SetValue(IsMoreEnabledProperty, value);
    }

    /// <summary>
    /// 是否显示回复操作按钮.
    /// </summary>
    public bool IsReplyEnabled
    {
        get => (bool)GetValue(IsReplyEnabledProperty);
        set => SetValue(IsReplyEnabledProperty, value);
    }

    /// <summary>
    /// 是否为回复行左侧绘制根级纵线（用于详情页平铺树列表对齐根评论头像纵线）.
    /// </summary>
    public bool ShowRootRail
    {
        get => (bool)GetValue(ShowRootRailProperty);
        set => SetValue(ShowRootRailProperty, value);
    }

    /// <summary>
    /// 是否在评论底部显示通栏分割线.
    /// </summary>
    public bool ShowBottomDivider
    {
        get => (bool)GetValue(ShowBottomDividerProperty);
        set => SetValue(ShowBottomDividerProperty, value);
    }

    /// <summary>
    /// 附加在内容列底部的子内容（如主列表中的树状预览回复和查看全部回复入口）.
    /// </summary>
    public object? ChildContent
    {
        get => GetValue(ChildContentProperty);
        set => SetValue(ChildContentProperty, value);
    }

    /// <summary>
    /// 空降助手推广标记所用的内容界面（评论 / 回复），由所在面板明确设置；默认未知，不判断.
    /// </summary>
    public ContentSurface SponsorSurface
    {
        get => (ContentSurface)GetValue(SponsorSurfaceProperty);
        set => SetValue(SponsorSurfaceProperty, value);
    }

    /// <inheritdoc/>
    protected override void OnViewModelChanged(CommentItemViewModel? oldValue, CommentItemViewModel? newValue)
    {
        DismissItemFlyouts();
        ObserveViewModel(IsLoaded ? newValue : null);
        UpdateTimestampSupport(newValue);
        UpdateTreeVisuals();
    }

    private static void OnTreeLayoutPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((CommentItemControl)d).UpdateTreeVisuals();

    private void ObserveViewModel(CommentItemViewModel? model)
    {
        if (ReferenceEquals(_observedViewModel, model))
        {
            return;
        }

        if (_observedViewModel is not null)
        {
            _observedViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        }

        _observedViewModel = model;
        if (model is not null)
        {
            model.PropertyChanged += OnViewModelPropertyChanged;
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(CommentItemViewModel.Depth)
            or nameof(CommentItemViewModel.HasTreeChildren)
            or nameof(CommentItemViewModel.IsSubtreeCollapsed)
            or nameof(CommentItemViewModel.CollapsedSummaryText)
            or null or "")
        {
            UpdateTreeVisuals();
        }
    }

    private void UpdateTreeVisuals()
    {
        if (NodeGrid is null || ContentGrid is null || GutterColumn is null || AvatarImage is null)
        {
            return;
        }

        var model = ViewModel;
        var depth = model?.Depth ?? 0;
        var isReply = depth > 0;
        var hasChildren = model?.HasTreeChildren == true;
        var isCollapsed = model?.IsSubtreeCollapsed == true;
        var hasSummary = isCollapsed && !string.IsNullOrEmpty(model?.CollapsedSummaryText);

        RootAncestorRail.Visibility = ShowRootRail && depth >= 1 ? Visibility.Visible : Visibility.Collapsed;
        Depth1AncestorRail.Visibility = depth >= 2 ? Visibility.Visible : Visibility.Collapsed;
        Depth2AncestorRail.Visibility = depth >= 3 ? Visibility.Visible : Visibility.Collapsed;

        var avatarSize = isReply ? 22d : 28d;
        GutterColumn.Width = new GridLength(avatarSize);
        NodeGrid.ColumnSpacing = isReply ? 7d : 8d;
        NodeGrid.Margin = isReply ? new Thickness(0, 6, 0, 0) : new Thickness(0, 10, 0, 0);

        AvatarImage.Width = avatarSize;
        AvatarImage.Height = avatarSize;
        AvatarImage.CornerRadius = new CornerRadius(avatarSize / 2d);
        AvatarImage.DecodeWidth = avatarSize * 2d;

        var vipSize = isReply ? 10d : 12d;
        VipBadge.Width = vipSize;
        VipBadge.Height = vipSize;

        var bottomContentMargin = isReply ? 4d : (ShowBottomDivider ? 10d : 6d);
        ContentGrid.Margin = new Thickness(0, 0, 0, bottomContentMargin);

        ThreadRailButton.Margin = ShowBottomDivider
            ? new Thickness(0, 4, 0, 10)
            : new Thickness(0, 4, 0, 0);
        ThreadRailButton.Visibility = hasChildren && !isCollapsed ? Visibility.Visible : Visibility.Collapsed;

        SubtreeToggleButton.Visibility = hasChildren ? Visibility.Visible : Visibility.Collapsed;
        if (hasChildren)
        {
            var actionLabel = ResourceToolkit.GetLocalizedString(isCollapsed ? StringNames.ExpandReplies : StringNames.CollapseReplies);
            SubtreeToggleIcon.Symbol = isCollapsed
                ? FluentIcons.Common.Symbol.ChevronDown
                : FluentIcons.Common.Symbol.ChevronUp;
            ToolTipService.SetToolTip(SubtreeToggleButton, actionLabel);
            AutomationProperties.SetName(SubtreeToggleButton, actionLabel);
        }

        CollapsedSummaryButton.Visibility = hasSummary ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateTimestampSupport(CommentItemViewModel? model)
    {
        if (ReplyContentBlock is not null)
        {
            ReplyContentBlock.EnableTimestamps = model?.Data.CommentType == CommentTargetType.Video;
        }
    }

    private void DismissItemFlyouts()
    {
        VoteEntry?.Flyout?.Hide();
        ReplyContentBlock?.DismissOverflow();
    }

    // Fetch the poll each time it is opened, so the counts and the user's own vote are current.
    private void OnVoteFlyoutOpening(object sender, object e)
        => ViewModel?.Vote?.LoadCommand.Execute(default);
}

/// <summary>
/// Comment item control base.
/// </summary>
public abstract class CommentItemControlBase : LayoutUserControlBase<CommentItemViewModel>;
