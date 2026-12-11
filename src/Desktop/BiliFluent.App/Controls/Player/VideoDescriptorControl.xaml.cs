// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.Models.Constants;
using BiliCopilot.UI.Toolkits;
using BiliCopilot.UI.ViewModels.Components;
using BiliCopilot.UI.ViewModels.Core;
using BiliCopilot.UI.ViewModels.Items;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Richasy.BiliKernel.Models.Appearance;
using Richasy.BiliKernel.Models.Base;
using Richasy.BiliKernel.Models.Search;
using System.ComponentModel;

namespace BiliCopilot.UI.Controls.Player;

/// <summary>
/// 视频标签横滚条与可展开简介组件（先横滚 Tag，再可展开简介；无简介或仅为 "-" 时完全隐藏）.
/// </summary>
public sealed partial class VideoDescriptorControl : VideoPlayerControlBase
{
    private const int CollapsedDescriptionMaxLines = 3;
    private readonly PointerEventHandler _tagWheelHandler;
    private VideoConnectorViewModel? _subscribedViewModel;
    private bool _isDescriptionExpanded;

    /// <summary>
    /// Initializes a new instance of the <see cref="VideoDescriptorControl"/> class.
    /// </summary>
    public VideoDescriptorControl()
    {
        InitializeComponent();
        _tagWheelHandler = OnTagStripPointerWheelChanged;
        TagScrollViewer.AddHandler(UIElement.PointerWheelChangedEvent, _tagWheelHandler, handledEventsToo: true);
        UpdateContentVisibility();
        UpdateDescriptionToggleVisuals();
    }

    /// <inheritdoc/>
    protected override void OnControlLoaded()
    {
        AttachViewModel(ViewModel);
        UpdateContentVisibility();
        UpdateDescriptionToggleVisuals();
    }

    /// <inheritdoc/>
    protected override void OnControlUnloaded()
        => DetachViewModel();

    /// <inheritdoc/>
    protected override void OnViewModelChanged(VideoConnectorViewModel? oldValue, VideoConnectorViewModel? newValue)
    {
        AttachViewModel(newValue);
        ResetDescriptionState();
        ResetTagScrollPosition();
        UpdateContentVisibility();
    }

    private static bool HasValidDescription(string? description)
        => !string.IsNullOrWhiteSpace(description) && description.Trim() != "-";

    private void AttachViewModel(VideoConnectorViewModel? viewModel)
    {
        if (ReferenceEquals(_subscribedViewModel, viewModel))
        {
            return;
        }

        DetachViewModel();
        if (viewModel is not null)
        {
            _subscribedViewModel = viewModel;
            _subscribedViewModel.PropertyChanged += OnViewModelPropertyChanged;
        }
    }

    private void DetachViewModel()
    {
        if (_subscribedViewModel is not null)
        {
            _subscribedViewModel.PropertyChanged -= OnViewModelPropertyChanged;
            _subscribedViewModel = null;
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(VideoConnectorViewModel.Description))
        {
            ResetDescriptionState();
            UpdateContentVisibility();
        }
        else if (e.PropertyName == nameof(VideoConnectorViewModel.Tags))
        {
            ResetTagScrollPosition();
            UpdateContentVisibility();
        }
    }

    private void ResetDescriptionState()
    {
        _isDescriptionExpanded = false;
        DescriptionTextBlock.MaxLines = CollapsedDescriptionMaxLines;
        UpdateDescriptionToggleVisuals();
    }

    private void ResetTagScrollPosition()
        => TagScrollViewer.ChangeView(0, null, null, disableAnimation: true);

    private void UpdateContentVisibility()
    {
        var hasTags = ViewModel?.Tags is { Count: > 0 };
        var description = ViewModel?.Description;
        var hasDescription = HasValidDescription(description);
        TagScrollViewer.Visibility = hasTags ? Visibility.Visible : Visibility.Collapsed;
        RenderDescriptionInlines(hasDescription ? description! : null);
        DescriptionContainer.Visibility = Visibility.Visible;
        Visibility = Visibility.Visible;
    }

    private void RenderDescriptionInlines(string? description)
    {
        DescriptionTextBlock.Inlines.Clear();
        if (string.IsNullOrWhiteSpace(description))
        {
            DescriptionTextBlock.Inlines.Add(new Run { Text = "-" });
            ExpandDescriptionButton.Visibility = Visibility.Collapsed;
            return;
        }

        var segments = TextLinkParser.Parse(description, null, Array.Empty<TextLink>(), enableTimestamps: true);
        foreach (var segment in segments)
        {
            if (segment.Kind == TextSegmentKind.Link && segment.Destination is { } destination)
            {
                var displayText = TextLinkParser.GetDisplayText(segment);
                var link = new Hyperlink();
                link.Inlines.Add(new Run { Text = displayText });
                link.Click += (_, _) => _ = TextLinkNavigator.OpenAsync(destination, displayText, link, () => IsLoaded, source: this);
                DescriptionTextBlock.Inlines.Add(link);
            }
            else if (segment.Text.Length > 0)
            {
                DescriptionTextBlock.Inlines.Add(new Run { Text = segment.Text });
            }
        }
    }

    private void OnDescriptionTextTrimmedChanged(TextBlock sender, IsTextTrimmedChangedEventArgs args)
        => UpdateDescriptionToggleVisuals();

    private void OnExpandDescriptionClick(object sender, RoutedEventArgs e)
    {
        _isDescriptionExpanded = !_isDescriptionExpanded;
        DescriptionTextBlock.MaxLines = _isDescriptionExpanded ? 0 : CollapsedDescriptionMaxLines;
        UpdateDescriptionToggleVisuals();
    }

    private void UpdateDescriptionToggleVisuals()
    {
        if (!HasValidDescription(ViewModel?.Description))
        {
            ExpandDescriptionButton.Visibility = Visibility.Collapsed;
            return;
        }

        if (_isDescriptionExpanded)
        {
            ExpandDescriptionButton.Content = ResourceToolkit.GetLocalizedString(StringNames.CollapseDescription);
            ExpandDescriptionButton.Visibility = Visibility.Visible;
        }
        else if (DescriptionTextBlock.IsTextTrimmed)
        {
            ExpandDescriptionButton.Content = ResourceToolkit.GetLocalizedString(StringNames.ExpandDescription);
            ExpandDescriptionButton.Visibility = Visibility.Visible;
        }
        else
        {
            ExpandDescriptionButton.Visibility = Visibility.Collapsed;
        }
    }

    private void OnTagStripPointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        if (TagScrollViewer.ScrollableWidth <= 0.5)
        {
            return;
        }

        var point = e.GetCurrentPoint(TagScrollViewer);
        if (point.Properties.IsHorizontalMouseWheel)
        {
            return;
        }

        var delta = point.Properties.MouseWheelDelta;
        if (delta == 0)
        {
            return;
        }

        // Negative vertical delta scrolls right; hand off to the outer vertical ScrollView once at either edge.
        var current = TagScrollViewer.HorizontalOffset;
        var max = TagScrollViewer.ScrollableWidth;
        if ((delta < 0 && current >= max - 0.5) || (delta > 0 && current <= 0.5))
        {
            return;
        }

        var step = -delta * 0.9;
        var target = Math.Clamp(current + step, 0, max);
        TagScrollViewer.ChangeView(target, null, null, disableAnimation: false);
        e.Handled = true;
    }

    private void OnTagButtonClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not BiliTag { Name: { Length: > 0 } name })
        {
            return;
        }

        // The command takes a suggestion item; a bare keyword makes it throw.
        var suggestion = new SearchSuggestItemViewModel(new SearchSuggestItem(name, name));
        this.Get<SearchBoxViewModel>().SearchCommand.Execute(suggestion);
    }
}
