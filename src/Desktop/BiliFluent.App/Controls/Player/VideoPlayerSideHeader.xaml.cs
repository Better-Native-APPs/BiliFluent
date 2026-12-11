// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.ViewModels.Core;
using BiliCopilot.UI.ViewModels.Items;

namespace BiliCopilot.UI.Controls.Player;

/// <summary>
/// 视频播放页侧边栏头部.
/// </summary>
public sealed partial class VideoPlayerSideHeader : VideoPlayerControlBase
{
    /// <summary>
    /// Initializes a new instance of the <see cref="VideoPlayerSideHeader"/> class.
    /// </summary>
    public VideoPlayerSideHeader() => InitializeComponent();

    /// <inheritdoc/>
    protected override void OnControlLoaded()
    {
        Selector.SelectionChanged += OnSelectorChanged;
        if (ViewModel is null)
        {
            return;
        }

        ViewModel.SectionInitialized += OnViewModelSectionInitialized;
        InitializeChildPartitions();
    }

    /// <inheritdoc/>
    protected override void OnControlUnloaded()
    {
        if (ViewModel is not null)
        {
            ViewModel.SectionInitialized -= OnViewModelSectionInitialized;
        }

        Selector.SelectionChanged -= OnSelectorChanged;
    }

    /// <inheritdoc/>
    protected override void OnViewModelChanged(VideoConnectorViewModel? oldValue, VideoConnectorViewModel? newValue)
    {
        if (oldValue is not null)
        {
            oldValue.SectionInitialized -= OnViewModelSectionInitialized;
        }

        if (IsLoaded && newValue is not null)
        {
            newValue.SectionInitialized += OnViewModelSectionInitialized;
        }

        InitializeChildPartitions();
    }

    private void OnViewModelSectionInitialized(object? sender, EventArgs e)
        => InitializeChildPartitions();

    private void OnSelectorChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (sender.SelectedItem is null)
        {
            return;
        }

        var item = sender.SelectedItem.Tag as IPlayerSectionDetailViewModel;
        ViewModel.SelectSectionCommand.Execute(item);
    }

    private void InitializeChildPartitions()
    {
        Selector.Items.Clear();
        if (ViewModel?.Sections is { } sections)
        {
            foreach (var item in sections)
            {
                Selector.Items.Add(new SelectorBarItem()
                {
                    Text = item.Title ?? default,
                    Tag = item,
                });
            }
        }

        Selector.SelectedItem = Selector.Items.FirstOrDefault(p => p.Tag == ViewModel?.SelectedSection);
        SelectorScroll.Visibility = Selector.Items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }
}
