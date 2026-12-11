// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.ViewModels.Components;
using Microsoft.UI.Xaml.Media;

namespace BiliCopilot.UI.Controls.Message;

/// <summary>
/// 聊天会话消息主体.
/// </summary>
public sealed partial class ChatSessionBody : ChatMessageControlBase
{
    private ScrollViewer? _scroller;
    private double _lastOffset;
    private ChatMessageSectionDetailViewModel? _observed;

    /// <summary>
    /// Initializes a new instance of the <see cref="ChatSessionBody"/> class.
    /// </summary>
    public ChatSessionBody()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            Observe(ViewModel);
            HookScroller();
            ScrollToBottom(ViewModel);
        };
        Unloaded += (_, _) =>
        {
            Observe(null);
            if (_scroller is not null)
            {
                _scroller.ViewChanged -= OnViewChanged;
                _scroller = null;
            }
        };
    }

    /// <inheritdoc/>
    protected override void OnViewModelChanged(ChatMessageSectionDetailViewModel? oldValue, ChatMessageSectionDetailViewModel? newValue)
    {
        if (IsLoaded)
        {
            Observe(newValue);
            ScrollToBottom(newValue);
        }
    }

    private void Observe(ChatMessageSectionDetailViewModel? model)
    {
        if (_observed is not null)
        {
            _observed.RequestScrollToBottom -= OnRequestScrollToBottom;
        }

        _observed = model;
        if (model is not null)
        {
            model.RequestScrollToBottom += OnRequestScrollToBottom;
        }
    }

    private void OnMessageViewLoaded(object sender, RoutedEventArgs args) => HookScroller();

    private void HookScroller()
    {
        if (_scroller is null && FindScroller(MessageView) is { } scroller)
        {
            _scroller = scroller;
            _lastOffset = scroller.VerticalOffset;
            scroller.ViewChanged += OnViewChanged;
        }
    }

    private static ScrollViewer? FindScroller(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if ((child as ScrollViewer ?? FindScroller(child)) is { } viewer)
            {
                return viewer;
            }
        }

        return null;
    }

    private void OnViewChanged(object? sender, ScrollViewerViewChangedEventArgs args)
    {
        if (_scroller is not { } scroller) return;

        var offset = scroller.VerticalOffset;
        var towardTop = offset < _lastOffset;
        _lastOffset = offset;
        if (MessageView.ItemsPanelRoot is ItemsStackPanel panel)
        {
            panel.ItemsUpdatingScrollMode = scroller.ScrollableHeight - offset <= 1
                ? ItemsUpdatingScrollMode.KeepLastItemInView : ItemsUpdatingScrollMode.KeepItemsInView;
        }

        if (towardTop && offset <= 120 && ViewModel is { } model && model.LoadOlderCommand.CanExecute(null))
        {
            model.LoadOlderCommand.Execute(null);
        }
    }

    private void OnRequestScrollToBottom(object? sender, EventArgs e) => ScrollToBottom(sender as ChatMessageSectionDetailViewModel);

    private void ScrollToBottom(ChatMessageSectionDetailViewModel? model)
    {
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (IsLoaded && ReferenceEquals(model, ViewModel) && MessageView.Items.Count > 0)
            {
                MessageView.ScrollIntoView(MessageView.Items[^1], ScrollIntoViewAlignment.Leading);
            }
        });
    }
}
