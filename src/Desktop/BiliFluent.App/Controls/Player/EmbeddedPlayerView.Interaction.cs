// Copyright (c) BiliFluent. All rights reserved.

using BiliCopilot.UI.Controls.Core;
using BiliCopilot.UI.Hosting;

namespace BiliCopilot.UI.Controls.Player;

/// <summary>
/// 互动视频剧情树的页面标题入口（常规内嵌呈现，紧挨空降助手左侧）.
/// 本视图只决定按钮显隐与可用态并转发点击；浮层面板与输入申请归当前播放浮层
/// （<see cref="PlayerOverlay"/>）所有，确保不被原生视频层遮挡.
/// </summary>
public sealed partial class EmbeddedPlayerView
{
    private readonly HashSet<Button> _storyTreeEntries = [];

    private void OnStoryTreeEntryLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button) return;
        if (_storyTreeEntries.Count == 0) PlayerOverlay.StoryTreePageEntryChanged += OnStoryTreePageEntryChanged;
        _storyTreeEntries.Add(button);
        UpdateStoryTreeEntry(button, IsStoryTreeEntryAvailable(), IsStoryTreeEntryEnabled());
    }

    private void OnStoryTreeEntryUnloaded(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { IsLoaded: false } button || !_storyTreeEntries.Remove(button)) return;
        button.Visibility = Visibility.Collapsed;
        button.IsEnabled = false;
        if (_storyTreeEntries.Count == 0) PlayerOverlay.StoryTreePageEntryChanged -= OnStoryTreePageEntryChanged;
    }

    private void OnStoryTreeEntryClick(object sender, RoutedEventArgs e)
    {
        if (!IsStoryTreeEntryAvailable() || !PlayerOverlay.TryToggleStoryTreeFromPage(ViewModel))
            UpdateStoryTreeEntries();
    }

    private void OnStoryTreePageEntryChanged(object? sender, EventArgs e)
    {
        if (DispatcherQueue.HasThreadAccess) UpdateStoryTreeEntries();
        else DispatcherQueue.TryEnqueue(UpdateStoryTreeEntries);
    }

    private bool IsStoryTreeEntryAvailable()
        => _loaded && IsCurrentAttachment(ViewModel, _attachmentEpoch) && _mode == PlayerPresentationMode.Normal
            && ViewModel is { } owner && !owner.IsPlaybackClosing && owner.Presentation == PlayerPresentationMode.Normal
            && PlayerOverlay.IsStoryTreePageEntryAvailable(owner);

    private bool IsStoryTreeEntryEnabled()
        => IsStoryTreeEntryAvailable() && PlayerOverlay.IsStoryTreePageEntryEnabled(ViewModel);

    private void UpdateStoryTreeEntries()
    {
        var available = IsStoryTreeEntryAvailable();
        var enabled = available && PlayerOverlay.IsStoryTreePageEntryEnabled(ViewModel);
        foreach (var button in _storyTreeEntries) UpdateStoryTreeEntry(button, available, enabled);
    }

    private static void UpdateStoryTreeEntry(Button button, bool available, bool enabled)
    {
        var visibility = available ? Visibility.Visible : Visibility.Collapsed;
        if (button.Visibility != visibility) button.Visibility = visibility;
        if (button.IsEnabled != enabled) button.IsEnabled = enabled;
    }
}
