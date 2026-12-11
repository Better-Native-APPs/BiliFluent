// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.SponsorBlock.Content;
using BiliCopilot.UI.ViewModels.Items;
using Richasy.BiliKernel.Models;
using Richasy.WinUIKernel.Share.Base;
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
    /// <see cref="SponsorSurface"/> 的依赖属性.
    /// </summary>
    public static readonly DependencyProperty SponsorSurfaceProperty =
        DependencyProperty.Register(nameof(SponsorSurface), typeof(ContentSurface), typeof(CommentItemControl), new PropertyMetadata(ContentSurface.Unknown));

    /// <summary>
    /// Initializes a new instance of the <see cref="CommentItemControl"/> class.
    /// </summary>
    public CommentItemControl()
    {
        InitializeComponent();
        Loaded += (_, _) => UpdateTimestampSupport(ViewModel);
        Unloaded += (_, _) => DismissItemFlyouts();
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
    /// 空降助手推广标记所用的内容界面（评论 / 回复），由所在面板明确设置；默认未知，不判断.
    /// </summary>
    public ContentSurface SponsorSurface
    {
        get => (ContentSurface)GetValue(SponsorSurfaceProperty);
        set => SetValue(SponsorSurfaceProperty, value);
    }

    protected override void OnViewModelChanged(CommentItemViewModel? oldValue, CommentItemViewModel? newValue)
    {
        DismissItemFlyouts();
        UpdateTimestampSupport(newValue);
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
