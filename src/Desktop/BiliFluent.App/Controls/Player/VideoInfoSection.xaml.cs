// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.ViewModels.Core;
using Microsoft.UI.Xaml.Automation;
using System.ComponentModel;

namespace BiliCopilot.UI.Controls.Player;

/// <summary>
/// 视频信息区域.
/// </summary>
public sealed partial class VideoInfoSection : VideoPlayerControlBase
{
    private VideoConnectorViewModel? _subscribedViewModel;

    /// <summary>
    /// Initializes a new instance of the <see cref="VideoInfoSection"/> class.
    /// </summary>
    public VideoInfoSection() => InitializeComponent();

    /// <inheritdoc/>
    protected override void OnControlLoaded()
    {
        AttachViewModel(ViewModel);
        UpdateAccessibleDetails();
    }

    /// <inheritdoc/>
    protected override void OnControlUnloaded() => DetachViewModel();

    /// <inheritdoc/>
    protected override void OnViewModelChanged(VideoConnectorViewModel? oldValue, VideoConnectorViewModel? newValue)
    {
        AttachViewModel(newValue);
        UpdateAccessibleDetails();
    }

    private void AttachViewModel(VideoConnectorViewModel? viewModel)
    {
        if (ReferenceEquals(_subscribedViewModel, viewModel))
        {
            return;
        }

        DetachViewModel();
        _subscribedViewModel = viewModel;
        if (viewModel is not null)
        {
            viewModel.PropertyChanged += OnViewModelPropertyChanged;
            viewModel.SectionInitialized += OnSectionInitialized;
        }
    }

    private void DetachViewModel()
    {
        if (_subscribedViewModel is not null)
        {
            _subscribedViewModel.PropertyChanged -= OnViewModelPropertyChanged;
            _subscribedViewModel.SectionInitialized -= OnSectionInitialized;
            _subscribedViewModel = null;
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.IsNullOrEmpty(e.PropertyName)
            || e.PropertyName is nameof(VideoConnectorViewModel.Title) or nameof(VideoConnectorViewModel.BvId)
                or nameof(VideoConnectorViewModel.AvId) or nameof(VideoConnectorViewModel.IsLoading))
        {
            UpdateAccessibleDetails();
        }
    }

    private void OnSectionInitialized(object? sender, EventArgs e) => UpdateAccessibleDetails();

    private void UpdateAccessibleDetails()
    {
        AutomationProperties.SetHelpText(DetailsContainer, ViewModel?.AccessibleDetailsHelpText ?? string.Empty);
        AutomationProperties.SetItemStatus(DetailsContainer, ViewModel?.AccessibleDetailsItemStatus ?? string.Empty);
    }
}
