// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.ViewModels.Components;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml.Automation;
using Richasy.BiliKernel.Models.Media;
using Richasy.WinUIKernel.Share.Base;
using Windows.System;

namespace BiliCopilot.UI.Controls.Player;

/// <summary>
/// 视频播放器合集部分（常驻展开圆角面板 + 可点击合集标题与悬浮简介 + 紧凑单行选集列表）.
/// </summary>
public sealed partial class VideoSeasonSection : VideoSeasonSectionBase
{
    private const double CompactRowHeight = 38d;
    private Uri? _collectionUri;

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

    private async void OnCollectionHeaderClick(object sender, RoutedEventArgs e)
    {
        if (_collectionUri is not null)
        {
            _ = await Launcher.LaunchUriAsync(_collectionUri);
            return;
        }

        ViewModel?.Page.OpenUserSpaceCommand.Execute(default);
    }

    private void UpdateHeaderAndSeasonSelector()
    {
        var vm = ViewModel;
        var season = vm?.SelectedSeason;
        if (vm is null)
        {
            _collectionUri = null;
            HeaderTitleTextBlock.Text = string.Empty;
            HeaderChevronIcon.Visibility = Visibility.Collapsed;
            SectionSubtitleTextBlock.Text = string.Empty;
            SectionSubtitleTextBlock.Visibility = Visibility.Collapsed;
            CountTextBlock.Text = string.Empty;
            CountTextBlock.Visibility = Visibility.Collapsed;
            SeasonComboBox.Visibility = Visibility.Collapsed;
            ToolTipService.SetToolTip(CollectionHeaderButton, null);
            return;
        }

        var collectionTitle = season?.CollectionTitle;
        var sectionTitle = season?.Title;
        var displayTitle = !string.IsNullOrWhiteSpace(collectionTitle)
            ? collectionTitle
            : (!string.IsNullOrWhiteSpace(sectionTitle) ? sectionTitle : vm.Title);

        HeaderTitleTextBlock.Text = displayTitle;
        AutomationProperties.SetName(CollectionHeaderButton, displayTitle);

        if (!string.IsNullOrWhiteSpace(season?.CollectionOwnerId) && !string.IsNullOrWhiteSpace(season.CollectionId))
        {
            _collectionUri = new Uri($"https://space.bilibili.com/{season.CollectionOwnerId}/lists/{season.CollectionId}?type=season");
            HeaderChevronIcon.Visibility = Visibility.Visible;
        }
        else
        {
            _collectionUri = null;
            HeaderChevronIcon.Visibility = Visibility.Collapsed;
        }

        ToolTipService.SetToolTip(CollectionHeaderButton, BuildCollectionToolTip(displayTitle, season));

        var hasMultipleSections = vm.Seasons is { Count: > 1 };
        SeasonComboBox.Visibility = hasMultipleSections ? Visibility.Visible : Visibility.Collapsed;

        var showSectionSubtitle = !hasMultipleSections
            && !string.IsNullOrWhiteSpace(collectionTitle)
            && !string.IsNullOrWhiteSpace(sectionTitle)
            && !string.Equals(collectionTitle, sectionTitle, StringComparison.Ordinal);
        SectionSubtitleTextBlock.Text = showSectionSubtitle ? sectionTitle! : string.Empty;
        SectionSubtitleTextBlock.Visibility = showSectionSubtitle ? Visibility.Visible : Visibility.Collapsed;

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
    }

    private ToolTip BuildCollectionToolTip(string displayTitle, VideoSeason? season)
    {
        var panel = new StackPanel
        {
            MaxWidth = 300,
            Spacing = 6,
        };

        panel.Children.Add(new TextBlock
        {
            Text = displayTitle,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
        });

        var intro = season?.CollectionIntro;
        if (!string.IsNullOrWhiteSpace(intro) && intro.Trim() != "-")
        {
            panel.Children.Add(new TextBlock
            {
                Text = intro.Trim(),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Opacity = 0.85,
            });
        }

        var metaParts = new List<string>();
        if (!string.IsNullOrWhiteSpace(season?.Title) && !string.Equals(season.Title, displayTitle, StringComparison.Ordinal))
        {
            metaParts.Add(season.Title);
        }

        var totalCount = season?.TotalEpisodeCount > 0 ? season.TotalEpisodeCount : (season?.Videos?.Count ?? 0);
        if (totalCount > 0)
        {
            metaParts.Add($"{totalCount} 集");
        }

        if (metaParts.Count > 0)
        {
            panel.Children.Add(new TextBlock
            {
                Text = string.Join(" · ", metaParts),
                FontSize = 11,
                Opacity = 0.65,
            });
        }

        return new ToolTip { Content = panel };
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
/// 视频合集基类.
/// </summary>
public abstract class VideoSeasonSectionBase : LayoutUserControlBase<VideoPlayerSeasonSectionDetailViewModel>
{
}
