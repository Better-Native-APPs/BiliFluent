// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.Controls.Comment;
using BiliCopilot.UI.ViewModels.Items;
using CommunityToolkit.Mvvm.ComponentModel;
using System.Collections.ObjectModel;

namespace BiliCopilot.UI.ViewModels.Components;

public sealed partial class CommentDetailViewModel
{
    private ObservableCollection<CommentItemViewModel> _visibleReplies = [];
    private IReadOnlyList<CommentTreeBuilder.Node<CommentItemViewModel>> _previewTree = [];
    private IReadOnlyList<CommentTreeBuilder.Node<CommentItemViewModel>> _detailTree = [];

    /// <summary>详情页当前可见的回复，按树序排列；根评论仍由 Data 提供.</summary>
    [ObservableProperty]
    public partial ReadOnlyObservableCollection<CommentItemViewModel> VisibleReplies { get; private set; }

    internal void InitializePreviewReplies(IEnumerable<CommentItemViewModel> previews)
    {
        _previewTree = BuildTree(previews);
        for (var i = 1; i < _previewTree.Count; i++)
        {
            _previewTree[i].Item.SubtreeCollapseChanged += OnPreviewCollapseChanged;
        }

        UpdateRootPosition();
        UpdateVisiblePreviews();
    }

    private void RebuildDetailTree()
    {
        _detailTree = BuildTree(Comments);
        UpdateRootPosition();
        UpdateVisibleReplies();
    }

    private void ClearDetailTree()
    {
        var previousComments = Comments;
        _detailTree = [];
        _visibleReplies = [];
        ResetCommentState(() => VisibleReplies = new(_visibleReplies));
        ResetCommentState(() => Comments = new ObservableCollection<CommentItemViewModel>());
        foreach (var item in previousComments)
        {
            item.SubtreeCollapseChanged -= OnDetailCollapseChanged;
        }

        ResetCommentState(UpdateRootPosition);
    }

    private IReadOnlyList<CommentTreeBuilder.Node<CommentItemViewModel>> BuildTree(IEnumerable<CommentItemViewModel> replies)
    {
        var tree = CommentTreeBuilder.Build(Data, replies, static item => item.Data.Id, static item => item.ParentId);
        for (var i = 1; i < tree.Count; i++)
        {
            var node = tree[i];
            node.Item.SetTreePosition(node.Depth, node.DescendantCount);
        }

        return tree;
    }

    private void UpdateRootPosition()
    {
        // The root is shared by the preview and detail panels. Show the largest
        // loaded descendant count without double counting overlapping replies.
        Data.SetTreePosition(0, Math.Max(
            _previewTree.Count == 0 ? 0 : _previewTree[0].DescendantCount,
            _detailTree.Count == 0 ? 0 : _detailTree[0].DescendantCount));
    }

    private void OnRootCollapseChanged(object? sender, EventArgs e)
    {
        UpdateVisiblePreviews();
        UpdateVisibleReplies();
    }

    private void OnPreviewCollapseChanged(object? sender, EventArgs e) => UpdateVisiblePreviews();

    private void OnDetailCollapseChanged(object? sender, EventArgs e) => UpdateVisibleReplies();

    private void UpdateVisiblePreviews()
        => Data.PreviewReplies = CommentTreeBuilder.GetVisibleReplies(_previewTree, static item => item.IsSubtreeCollapsed).ToArray();

    private void UpdateVisibleReplies()
    {
        var next = CommentTreeBuilder.GetVisibleReplies(_detailTree, static item => item.IsSubtreeCollapsed).ToArray();

        // Preserve unchanged rows before and after a folded branch so updates
        // (especially appending a page) don't reset the repeater's entire source.
        var start = 0;
        while (start < _visibleReplies.Count && start < next.Length && ReferenceEquals(_visibleReplies[start], next[start]))
        {
            start++;
        }

        var oldEnd = _visibleReplies.Count;
        var newEnd = next.Length;
        while (oldEnd > start && newEnd > start && ReferenceEquals(_visibleReplies[oldEnd - 1], next[newEnd - 1]))
        {
            oldEnd--;
            newEnd--;
        }

        for (var i = oldEnd - 1; i >= start; i--)
        {
            _visibleReplies.RemoveAt(i);
        }

        for (var i = start; i < newEnd; i++)
        {
            _visibleReplies.Insert(i, next[i]);
        }
    }
}
