// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.ViewModels.Items;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Richasy.BiliKernel.Bili.Comment;
using Richasy.BiliKernel.Models;
using Richasy.BiliKernel.Models.Comment;
using Richasy.WinUIKernel.Share.ViewModels;
using System.Collections.ObjectModel;

namespace BiliCopilot.UI.ViewModels.Components;

/// <summary>
/// 评论主视图模型.
/// </summary>
public sealed partial class CommentMainViewModel : ViewModelBase, IPlayerSectionDetailViewModel
{
    private long _requestGeneration;
    private bool _requestsInvalidated = true;
    private CancellationToken _initializationCancellation;
    private string _replyRootId = "0";

    /// <summary>
    /// Initializes a new instance of the <see cref="CommentMainViewModel"/> class.
    /// </summary>
    public CommentMainViewModel(
        ICommentService service,
        ILogger<CommentMainViewModel> logger)
    {
        _service = service;
        _logger = logger;

        Sorts = Enum.GetValues<CommentSortType>().ToList();
    }

    /// <summary>
    /// 重置评论源.
    /// </summary>
    public void Initialize(string sourceId, CommentTargetType targetType, CommentSortType sortType, CancellationToken cancellationToken = default)
    {
        Clear();
        _initializationCancellation = cancellationToken;
        _requestsInvalidated = false;
        Id = sourceId;
        _targetType = targetType;
        ResetCommentState(() => SortType = sortType);
        ResetCommentState(() => Initialized?.Invoke(this, EventArgs.Empty));
    }

    /// <summary>Invalidate without waiting for network work. Invoke on the UI thread.</summary>
    public void InvalidateRequests()
    {
        _requestsInvalidated = true;
        _requestGeneration++;
        ResetCommentState(() => IsLoading = false);
        ResetCommentState(() => IsReplying = false);
    }

    private bool IsRequestCurrent(long generation, CancellationToken cancellationToken)
        => !_requestsInvalidated && generation == _requestGeneration && !cancellationToken.IsCancellationRequested;

    [RelayCommand]
    private async Task TryFirstLoadAsync()
    {
        if (Comments.Count > 0)
        {
            return;
        }

        await LoadItemsAsync();
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        if (_requestsInvalidated || _initializationCancellation.IsCancellationRequested)
        {
            return;
        }

        var targetId = Id;
        var targetType = _targetType;
        var sortType = SortType;
        Clear();
        _requestsInvalidated = false;
        Id = targetId;
        _targetType = targetType;
        SortType = sortType;
        await LoadItemsAsync();
    }

    [RelayCommand]
    private async Task LoadItemsAsync()
    {
        if (_requestsInvalidated || _initializationCancellation.IsCancellationRequested || string.IsNullOrEmpty(Id) || IsLoading || _preventLoadMore || IsEmpty)
        {
            return;
        }

        var generation = _requestGeneration;
        var cancellationToken = _initializationCancellation;
        try
        {
            IsLoading = true;
            var view = await _service.GetCommentsAsync(Id, _targetType, SortType, _offset, cancellationToken);
            if (!IsRequestCurrent(generation, cancellationToken))
            {
                return;
            }

            _preventLoadMore = view.IsEnd;
            void SetCurrentReplyTarget(CommentItemViewModel item, string rootId)
            {
                if (IsRequestCurrent(generation, cancellationToken))
                {
                    SetReplyTarget(item, rootId);
                }
            }

            void ShowCurrentMore(CommentDetailViewModel item)
            {
                if (IsRequestCurrent(generation, cancellationToken))
                {
                    ShowMore(item);
                }
            }

            CommentDetailViewModel CreateThread(CommentInformation data)
            {
                var root = new CommentItemViewModel(data, _service, item => SetCurrentReplyTarget(item, "0"));
                var detail = new CommentDetailViewModel(root, ShowCurrentMore, _service);
                if (data.PreviewReplies is { Count: > 0 } previews)
                {
                    detail.InitializePreviewReplies(previews.Select(reply =>
                        new CommentItemViewModel(reply, _service, item => SetCurrentReplyTarget(item, data.Id))));
                }

                return detail;
            }

            if (view.TopComment is not null)
            {
                TopItem = CreateThread(view.TopComment);
            }

            foreach (var item in view.Comments)
            {
                if (!IsRequestCurrent(generation, cancellationToken))
                {
                    return;
                }

                if (!Comments.Any(p => p.Data.Data.Equals(item)))
                {
                    Comments.Add(CreateThread(item));
                }
            }

            if (!IsRequestCurrent(generation, cancellationToken))
            {
                return;
            }

            _offset = view.NextOffset;
            ListUpdated?.Invoke(this, EventArgs.Empty);
        }
        catch (OperationCanceledException)
        {
            // Cancellation/exit is not an empty list or a failed page.
        }
        catch (Exception ex)
        {
            if (IsRequestCurrent(generation, cancellationToken))
            {
                _logger.LogError(ex, "尝试加载评论时失败");
                _preventLoadMore = true;
            }
        }
        finally
        {
            if (generation == _requestGeneration)
            {
                IsLoading = false;
                if (IsRequestCurrent(generation, cancellationToken))
                {
                    IsEmpty = TopItem is null && Comments.Count == 0;
                }
            }
        }
    }

    [RelayCommand]
    private async Task ChangeSortTypeAsync(CommentSortType type)
    {
        if (_requestsInvalidated || _initializationCancellation.IsCancellationRequested)
        {
            return;
        }

        SortType = type;
        await RefreshAsync();
    }

    [RelayCommand]
    private void BackToMain()
    {
        SelectedItem?.ResetReplyTargetCommand.Execute(default);
        SelectedItem = null;
        ResetReplyTarget();
    }

    [RelayCommand]
    private async Task SendReplyAsync(string content)
    {
        if (_requestsInvalidated || _initializationCancellation.IsCancellationRequested || IsReplying || string.IsNullOrEmpty(content))
        {
            return;
        }

        IsReplying = true;
        var generation = _requestGeneration;
        var cancellationToken = _initializationCancellation;
        content = content.Trim();
        var replyCommentId = _replyItem is null ? "0" : _replyItem.Data.Id;
        try
        {
            await _service.SendTextCommentAsync(content, Id, _targetType, _replyRootId, replyCommentId, cancellationToken);
            if (!IsRequestCurrent(generation, cancellationToken))
            {
                return;
            }

            if (SortType == CommentSortType.Time)
            {
                await Task.Delay(500, cancellationToken);
                if (IsRequestCurrent(generation, cancellationToken))
                {
                    await RefreshAsync();
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (IsRequestCurrent(generation, cancellationToken))
            {
                _logger.LogError(ex, "回复评论时出错");
            }
        }
        finally
        {
            if (generation == _requestGeneration)
            {
                IsReplying = false;
            }
        }
    }

    [RelayCommand]
    private void ResetReplyTarget()
    {
        _replyItem = null;
        _replyRootId = "0";
        ReplyTarget = default;
    }

    private void SetReplyTarget(CommentItemViewModel item, string rootId)
    {
        _replyItem = item;
        _replyRootId = rootId;
        ReplyTarget = item?.Data.User.User.Name;
    }

    private void ShowMore(CommentDetailViewModel vm)
    {
        if (!ReferenceEquals(SelectedItem, vm))
        {
            SelectedItem?.ResetReplyTargetCommand.Execute(default);
            vm.ResetReplyTargetCommand.Execute(default);
            ResetReplyTarget();
            SelectedItem = vm;
        }
    }

    private void Clear()
    {
        var previousComments = Comments;
        var previousTop = TopItem;
        var previousSelected = SelectedItem;
        InvalidateRequests();
        // Replace the source before cleaning detached threads; never send Reset to
        // a repeater that may already be unloading during a playback transition.
        ResetCommentState(() => TopItem = default);
        ResetCommentState(() => SelectedItem = default);
        ResetCommentState(() => Comments = new ObservableCollection<CommentDetailViewModel>());
        ResetCommentState(() => previousTop?.ClearCommand.Execute(default));
        if (!ReferenceEquals(previousSelected, previousTop))
        {
            ResetCommentState(() => previousSelected?.ClearCommand.Execute(default));
        }

        foreach (var item in previousComments)
        {
            if (!ReferenceEquals(item, previousTop) && !ReferenceEquals(item, previousSelected))
                ResetCommentState(() => item.ClearCommand.Execute(default));
        }

        _offset = 0;
        _preventLoadMore = false;
        Id = default;
        _targetType = default;
        ResetCommentState(() => SortType = default);
        ResetCommentState(() => IsEmpty = false);
        ResetCommentState(ResetReplyTarget);
    }

    private void ResetCommentState(Action reset)
        => CommentResetGuard.Run(reset, ex => _logger.LogWarning(ex, "重置评论时忽略已卸载视图的 COM 错误"));
}
