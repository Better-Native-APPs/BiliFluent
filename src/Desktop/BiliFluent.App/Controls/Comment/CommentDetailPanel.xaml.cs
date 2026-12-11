// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.ViewModels.Components;
using Richasy.WinUIKernel.Share.Base;

namespace BiliCopilot.UI.Controls.Comment;

/// <summary>
/// 评论详情面板.
/// </summary>
public sealed partial class CommentDetailPanel : CommentDetailPanelBase
{
    private CommentDetailViewModel? _observed;

    /// <summary>
    /// Initializes a new instance of the <see cref="CommentDetailPanel"/> class.
    /// </summary>
    public CommentDetailPanel()
    {
        InitializeComponent();
        Loaded += (_, _) => Observe(ViewModel);
        Unloaded += (_, _) =>
        {
            Observe(null);
            Composer.ResetDraft();
        };
    }

    /// <inheritdoc/>
    protected override void OnViewModelChanged(CommentDetailViewModel? oldValue, CommentDetailViewModel? newValue)
    {
        View?.ResetScrollPosition();
        Composer?.ResetDraft();

        if (IsLoaded)
        {
            Observe(newValue);
        }
    }

    private void Observe(CommentDetailViewModel? model)
    {
        if (_observed is not null)
        {
            _observed.ListUpdated -= OnCommentListUpdatedAsync;
        }

        _observed = model;
        if (model is not null)
        {
            model.ListUpdated += OnCommentListUpdatedAsync;
        }
    }

    private async void OnCommentListUpdatedAsync(object? sender, EventArgs e)
    {
        await View.DelayCheckItemsAsync();
    }
}

/// <summary>
/// 评论详情面板基类.
/// </summary>
public abstract class CommentDetailPanelBase : LayoutUserControlBase<CommentDetailViewModel>
{
}
