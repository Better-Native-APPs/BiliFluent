// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.ViewModels.Components;
using Richasy.BiliKernel.Models.Media;
using Richasy.WinUIKernel.Share.Base;

namespace BiliCopilot.UI.Controls.Player;

/// <summary>
/// 视频播放器合集部分（常驻展开圆角面板 + 紧凑单行选集列表）.
/// </summary>
public sealed partial class VideoSeasonSection : VideoSeasonSectionBase
{
    private const double CompactRowHeight = 38d;

    /// <summary>
    /// Initializes a new instance of the <see cref="VideoSeasonSection"/> class.
    /// </summary>
    public VideoSeasonSection() => InitializeComponent();

    /// <inheritdoc/>
    protected override async void OnControlLoaded()
    {
        UpdateHeaderAndSeasonSelector();
        await CheckSelectedItemAsync();
    }

    /// <inheritdoc/>
    protected override async void OnViewModelChanged(VideoPlayerSeasonSectionDetailViewModel? oldValue, VideoPlayerSeasonSectionDetailViewModel? newValue)
    {
        UpdateHeaderAndSeasonSelector();
        await CheckSelectedItemAsync();
    }

    private async void OnSeasonChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ViewModel is null || SeasonComboBox.SelectedItem is not VideoSeason season)
        {
            return;
        }

        ViewModel.ChangeSeasonCommand.Execute(season);
        UpdateHeaderAndSeasonSelector();
        await CheckSelectedItemAsync();
    }

    private void UpdateHeaderAndSeasonSelector()
    {
        var vm = ViewModel;
        if (vm is null)
        {
            HeaderTitleTextBlock.Text = string.Empty;
            CountTextBlock.Text = string.Empty;
            CountTextBlock.Visibility = Visibility.Collapsed;
            SeasonComboBox.Visibility = Visibility.Collapsed;
            return;
        }

        var seasonTitle = vm.SelectedSeason?.Title;
        var displayTitle = string.IsNullOrWhiteSpace(seasonTitle)
            ? vm.Title
            : seasonTitle;
        HeaderTitleTextBlock.Text = displayTitle;
        ToolTipService.SetToolTip(HeaderTitleTextBlock, displayTitle);

        var items = vm.Items;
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

        SeasonComboBox.Visibility = vm.Seasons is { Count: > 1 }
            ? Visibility.Visible
            : Visibility.Collapsed;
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
/// 视频播放器合集部分基类.
/// </summary>
public abstract class VideoSeasonSectionBase : LayoutUserControlBase<VideoPlayerSeasonSectionDetailViewModel>
{
}
