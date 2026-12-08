// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.ViewModels.Components;
using Richasy.BiliKernel.Models.Media;
using Richasy.WinUIKernel.Share.Base;

namespace BiliCopilot.UI.Controls.Player;

/// <summary>
/// 视频播放器分P部分（常驻展开圆角面板 + 紧凑单行/序号矩阵切换）.
/// </summary>
public sealed partial class VideoPartsSection : VideoPartsSectionBase
{
    /// <summary>
    /// Initializes a new instance of the <see cref="VideoPartsSection"/> class.
    /// </summary>
    public VideoPartsSection() => InitializeComponent();

    /// <inheritdoc/>
    protected override void OnControlLoaded()
    {
        if (ViewModel is null)
        {
            return;
        }

        ViewModel.PartChanged -= OnPartChanged;
        ViewModel.PartChanged += OnPartChanged;
        UpdateSelection();
        UpdateCount();
        InitializeLayoutAsync();
    }

    /// <inheritdoc/>
    protected override void OnControlUnloaded()
    {
        if (ViewModel is not null)
        {
            ViewModel.PartChanged -= OnPartChanged;
        }
    }

    /// <inheritdoc/>
    protected override void OnViewModelChanged(VideoPlayerPartSectionDetailViewModel? oldValue, VideoPlayerPartSectionDetailViewModel? newValue)
    {
        if (oldValue is not null)
        {
            oldValue.PartChanged -= OnPartChanged;
        }

        if (newValue is null)
        {
            UpdateCount();
            return;
        }

        newValue.PartChanged += OnPartChanged;
        UpdateSelection();
        UpdateCount();
        InitializeLayoutAsync();
    }

    private void OnPartSelectionChanged(ItemsView sender, ItemsViewSelectionChangedEventArgs args)
    {
        if (IsLoaded && ViewModel is not null && sender.SelectedItem is VideoPart part && part != ViewModel.SelectedPart)
        {
            ViewModel.SelectPartCommand.Execute(part);
        }
    }

    private void OnPartChanged(object? sender, EventArgs e)
    {
        UpdateSelection();
        UpdateCount();
    }

    private async void OnIndexToggledAsync(object sender, RoutedEventArgs e)
    {
        if (ViewModel is not null)
        {
            ViewModel.OnlyIndex = OnlyIndexToggleButton.IsChecked == true;
        }

        await Task.Delay(50);
        InitializeLayoutAsync();
    }

    private void UpdateSelection()
    {
        if (ViewModel?.SelectedPart is VideoPart part && ViewModel.Parts is { Count: > 0 } parts)
        {
            var index = parts.IndexOf(part);
            if (index >= 0)
            {
                View.Select(index);
            }
        }
    }

    private void UpdateCount()
    {
        if (ViewModel?.Parts is { Count: > 0 } parts)
        {
            var index = ViewModel.SelectedPart is VideoPart part ? parts.IndexOf(part) : -1;
            CountTextBlock.Text = index >= 0
                ? $"{index + 1}/{parts.Count}"
                : $"{parts.Count}";
            CountTextBlock.Visibility = Visibility.Visible;
        }
        else
        {
            CountTextBlock.Text = string.Empty;
            CountTextBlock.Visibility = Visibility.Collapsed;
        }
    }

    private async void InitializeLayoutAsync()
    {
        var vm = ViewModel;
        if (vm is null)
        {
            return;
        }

        if (vm.OnlyIndex)
        {
            View.Layout = IndexLayout;
            View.ItemTemplate = IndexTemplate;
        }
        else
        {
            View.Layout = DefaultLayout;
            View.ItemTemplate = DefaultTemplate;
        }

        await Task.Delay(100);
        if (!IsLoaded || !ReferenceEquals(ViewModel, vm) || vm.Parts is not { Count: > 0 } parts || vm.SelectedPart is null)
        {
            return;
        }

        var index = parts.IndexOf(vm.SelectedPart);
        if (index >= 0)
        {
            View.StartBringItemIntoView(index, new BringIntoViewOptions { VerticalAlignmentRatio = 0.5 });
        }
    }
}

/// <summary>
/// 视频播放器分P部分基类.
/// </summary>
public abstract class VideoPartsSectionBase : LayoutUserControlBase<VideoPlayerPartSectionDetailViewModel>
{
}
