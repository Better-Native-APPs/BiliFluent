// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.ViewModels.Components;
using Richasy.WinUIKernel.Share.Base;

namespace BiliCopilot.UI.Controls.Player;

/// <summary>
/// 视频播放列表（常驻展开圆角面板 + 紧凑单行选集列表）.
/// </summary>
public sealed partial class VideoPlaylistSection : VideoPlaylistSectionBase
{
    private const double CompactRowHeight = 38d;

    /// <summary>
    /// Initializes a new instance of the <see cref="VideoPlaylistSection"/> class.
    /// </summary>
    public VideoPlaylistSection() => InitializeComponent();

    /// <inheritdoc/>
    protected override async void OnControlLoaded()
    {
        UpdateCount();
        await CheckSelectedItemAsync();
    }

    /// <inheritdoc/>
    protected override async void OnViewModelChanged(VideoPlayerPlaylistSectionDetailViewModel? oldValue, VideoPlayerPlaylistSectionDetailViewModel? newValue)
    {
        UpdateCount();
        await CheckSelectedItemAsync();
    }

    private void UpdateCount()
    {
        var items = ViewModel?.Items;
        if (items is { Count: > 0 })
        {
            var selectedIndex = items.FindIndex(p => p.IsSelected);
            CountTextBlock.Text = selectedIndex >= 0
                ? $"{selectedIndex + 1}/{items.Count}"
                : $"{items.Count}";
            CountTextBlock.Visibility = Visibility.Visible;
        }
        else
        {
            CountTextBlock.Text = string.Empty;
            CountTextBlock.Visibility = Visibility.Collapsed;
        }
    }

    private async Task CheckSelectedItemAsync()
    {
        var vm = ViewModel;
        if (vm?.Items is null)
        {
            return;
        }

        await Task.Delay(150);
        if (!IsLoaded || !ReferenceEquals(ViewModel, vm) || vm.Items is null)
        {
            return;
        }

        var selectedItem = vm.Items.Find(p => p.IsSelected);
        if (selectedItem is null || View.ViewportHeight <= 0)
        {
            return;
        }

        var index = vm.Items.IndexOf(selectedItem);
        if (index < 0)
        {
            return;
        }

        var itemTop = CompactRowHeight * index;
        var targetOffset = itemTop - (View.ViewportHeight / 2) + (CompactRowHeight / 2);
        if (targetOffset > 0)
        {
            View.ScrollTo(0, targetOffset);
        }
    }
}

/// <summary>
/// 视频播放列表基类.
/// </summary>
public abstract class VideoPlaylistSectionBase : LayoutUserControlBase<VideoPlayerPlaylistSectionDetailViewModel>
{
}
