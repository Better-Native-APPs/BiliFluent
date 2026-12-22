// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.ViewModels.Items;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Richasy.BiliKernel.Bili.Comment;
using Richasy.WinUIKernel.Share.ViewModels;

namespace BiliCopilot.UI.ViewModels.Components;

/// <summary>
/// 评论详情视图模型.
/// </summary>
public sealed partial class CommentDetailViewModel : ViewModelBase<CommentItemViewModel>
{
    /// <summary>
    /// Initializes a new instance of the <see cref="CommentDetailViewModel"/> class.
    /// </summary>
    public CommentDetailViewModel(CommentItemViewModel data, Action<CommentDetailViewModel> showMoreAction, ICommentService service)
        : base(data)
    {
        _service = service;
        _logger = this.Get<ILogger<CommentDetailViewModel>>();
        _showMoreAction = showMoreAction;
        VisibleReplies = new(_visibleReplies);
        Data.SubtreeCollapseChanged += OnRootCollapseChanged;
    }

    [RelayCommand]
    private void Initialize()
    {
        if (Comments.Count > 0)
        {
            return;
        }

        LoadItemsCommand.Execute(default);
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task LoadItemsAsync()
    {
        if (IsLoading || _preventLoadMore)
        {
            return;
        }

        var generation = _loadGeneration;
        try
        {
            IsLoading = true;
            var targetId = Data.Data.CommentId;
            var targetType = Data.Data.CommentType;
            var view = await _service.GetDetailCommentsAsync(targetId, targetType, Richasy.BiliKernel.Models.CommentSortType.Time, Data.Data.Id, _offset);
            if (generation != _loadGeneration)
            {
                return;
            }

            _offset = view.NextOffset;
            _preventLoadMore = view.IsEnd;
            foreach (var item in view.Comments ?? [])
            {
                if (Comments.Any(p => p.Data.Equals(item)))
                {
                    continue;
                }

                var reply = new CommentItemViewModel(item, _service, SetReplyTarget);
                reply.SubtreeCollapseChanged += OnDetailCollapseChanged;
                Comments.Add(reply);
            }

            RebuildDetailTree();
            ListUpdated?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            if (generation == _loadGeneration)
            {
                _logger.LogError(ex, "加载评论详情时出错");
            }
        }
        finally
        {
            if (generation == _loadGeneration)
            {
                IsEmpty = Comments.Count == 0;
                IsLoading = false;
            }
        }
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        // If an empty page was not the last, try its next offset rather than restarting at page one.
        if (!IsEmpty || _preventLoadMore)
        {
            Clear();
        }

        await LoadItemsAsync();
    }

    [RelayCommand]
    private void Clear()
    {
        _loadGeneration++;
        ResetCommentState(() => IsLoading = false);
        ResetCommentState(() => IsReplying = false);
        ClearDetailTree();
        _offset = 0;
        _preventLoadMore = false;
        ResetCommentState(() => IsEmpty = false);
        ResetCommentState(ResetReplyTarget);
    }

    private void ResetCommentState(Action reset)
        => CommentResetGuard.Run(reset, ex => _logger.LogWarning(ex, "重置评论详情时忽略已卸载视图的 COM 错误"));

    [RelayCommand]
    private void ShowMore()
    {
        _showMoreAction?.Invoke(this);
        InitializeCommand.Execute(default);
    }

    [RelayCommand]
    private async Task SendReplyAsync(string content)
    {
        if (IsReplying || string.IsNullOrEmpty(content))
        {
            return;
        }

        IsReplying = true;
        var generation = _loadGeneration;
        content = content.Trim();
        var targetId = Data.Data.CommentId;
        var rootId = _replyItem is null ? Data.Data.Id : _replyItem.Data.RootId;
        var replyCommentId = _replyItem is null ? rootId : _replyItem.Data.Id;
        try
        {
            await _service.SendTextCommentAsync(content, targetId, Data.Data.CommentType, rootId, replyCommentId);
            await Task.Delay(500);
            if (generation == _loadGeneration)
            {
                Clear();
                await LoadItemsAsync();
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "回复评论时出错");
        }
        finally
        {
            if (generation == _loadGeneration)
            {
                IsReplying = false;
            }
        }
    }

    [RelayCommand]
    private void ResetReplyTarget()
    {
        _replyItem = default;
        ReplyTarget = default;
    }

    private void SetReplyTarget(CommentItemViewModel item)
    {
        _replyItem = item;
        ReplyTarget = item?.Data.User.User.Name;
    }
}
