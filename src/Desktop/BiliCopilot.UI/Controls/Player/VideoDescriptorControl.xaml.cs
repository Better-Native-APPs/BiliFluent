// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.Models.Constants;
using BiliCopilot.UI.Toolkits;
using BiliCopilot.UI.ViewModels.Components;
using BiliCopilot.UI.ViewModels.Core;
using BiliCopilot.UI.ViewModels.Items;
using Richasy.BiliKernel.Models.Base;
using Richasy.BiliKernel.Models.Search;

namespace BiliCopilot.UI.Controls.Player;

/// <summary>
/// 视频描述与标签组件（支持简介默认折叠 3 行并由原生 HyperlinkButton 展开/收起）.
/// </summary>
public sealed partial class VideoDescriptorControl : VideoPlayerControlBase
{
    private const int CollapsedDescriptionMaxLines = 3;
    private bool _isDescriptionExpanded;

    /// <summary>
    /// Initializes a new instance of the <see cref="VideoDescriptorControl"/> class.
    /// </summary>
    public VideoDescriptorControl()
    {
        InitializeComponent();
        UpdateDescriptionToggleVisuals();
    }

    /// <inheritdoc/>
    protected override void OnViewModelChanged(VideoConnectorViewModel? oldValue, VideoConnectorViewModel? newValue)
    {
        _isDescriptionExpanded = false;
        DescriptionTextBlock.MaxLines = CollapsedDescriptionMaxLines;
        UpdateDescriptionToggleVisuals();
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
