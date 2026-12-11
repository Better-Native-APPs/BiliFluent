// Copyright (c) BiliFluent. All rights reserved.

using BiliCopilot.UI.Hosting;
using BiliCopilot.UI.Models.Constants;
using BiliCopilot.UI.Toolkits;
using BiliCopilot.UI.ViewModels.Core;
using Microsoft.UI;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using System.Globalization;
using System.Runtime.CompilerServices;
using FluentSymbol = FluentIcons.Common.Symbol;
using FluentSymbolIcon = FluentIcons.WinUI.SymbolIcon;

namespace BiliCopilot.UI.Controls.Core;

public sealed partial class PlayerOverlay
{
    private const double StoryFlyoutPreferredWidth = 300;
    private const double StoryFlyoutMinimumWidth = 220;
    private const double StoryFlyoutEdge = 12;

    /// <summary>
    /// <see cref="StoryTreeEntryVisibility"/> 的依赖属性.
    /// </summary>
    public static readonly DependencyProperty StoryTreeEntryVisibilityProperty =
        DependencyProperty.Register(nameof(StoryTreeEntryVisibility), typeof(Visibility), typeof(PlayerOverlay), new PropertyMetadata(Visibility.Collapsed));

    /// <summary>
    /// <see cref="IsStoryTreeEntryEnabled"/> 的依赖属性.
    /// </summary>
    public static readonly DependencyProperty IsStoryTreeEntryEnabledProperty =
        DependencyProperty.Register(nameof(IsStoryTreeEntryEnabled), typeof(bool), typeof(PlayerOverlay), new PropertyMetadata(false));

    private static readonly ConditionalWeakTable<PlayerViewModel, PlayerOverlay> StoryTreeHosts = new();
    private static readonly SolidColorBrush StoryTransparentBrush = new(Colors.Transparent);

    private Flyout? _storyFlyout;
    private StackPanel? _storyRoutePanel;
    private ScrollViewer? _storyScroller;
    private Button? _storyReplayButton;
    private Grid? _storyRootPanel;
    private PlayerViewModel? _storyPageOwner;
    private bool _storyPageEnabled;

    /// <summary>
    /// Raised on the UI thread when an embedded page header's interactive story tree entry changes availability or enabled state.
    /// </summary>
    internal static event EventHandler? StoryTreePageEntryChanged;

    /// <summary>Gets the visibility of the top-bar Story Tree button in standalone and embedded fullscreen headers.</summary>
    public Visibility StoryTreeEntryVisibility
    {
        get => (Visibility)GetValue(StoryTreeEntryVisibilityProperty);
        private set => SetValue(StoryTreeEntryVisibilityProperty, value);
    }

    /// <summary>Gets whether the top-bar Story Tree button can currently be invoked.</summary>
    public bool IsStoryTreeEntryEnabled
    {
        get => (bool)GetValue(IsStoryTreeEntryEnabledProperty);
        private set => SetValue(IsStoryTreeEntryEnabledProperty, value);
    }

    internal static bool IsStoryTreePageEntryAvailable(PlayerViewModel? owner)
        => FindStoryTreePageHost(owner) is not null;

    internal static bool IsStoryTreePageEntryEnabled(PlayerViewModel? owner)
        => FindStoryTreePageHost(owner) is { _storyPageEnabled: true };

    internal static bool TryToggleStoryTreeFromPage(PlayerViewModel? owner)
    {
        if (FindStoryTreePageHost(owner) is not { } host || !host._storyPageEnabled) return false;
        if (!owner!.IsControlsVisible) host.ShowControlsForInput();
        host.ToggleStoryTree(anchor: null);
        return true;
    }

    private static PlayerOverlay? FindStoryTreePageHost(PlayerViewModel? owner)
        => owner is not null && StoryTreeHosts.TryGetValue(owner, out var host)
            && ReferenceEquals(host.ViewModel, owner) && ReferenceEquals(host._storyPageOwner, owner) ? host : null;

    private void OnInteractiveChoicesPropertyChanged(string? property)
    {
        if (property == nameof(PlayerViewModel.InteractionCountdown))
        {
            InteractiveChoices.SetCountdown(ViewModel?.InteractionCountdown ?? 0);
            return;
        }

        if (property is null or "" or nameof(PlayerViewModel.InteractionPrompt) or nameof(PlayerViewModel.InteractionEdge)
            or nameof(PlayerViewModel.CurrentSkin) or nameof(PlayerViewModel.VisibleVariables)
            or nameof(PlayerViewModel.InteractionRoute) or nameof(PlayerViewModel.IsInteractiveVideo)
            or nameof(PlayerViewModel.IsInteractiveVideoUnavailable) or nameof(PlayerViewModel.IsInteractiveTransitioning)
            or nameof(PlayerViewModel.IsWindowDeactivated) or nameof(PlayerViewModel.IsConnecting) or nameof(PlayerViewModel.IsPlaybackClosing)
            or nameof(PlayerViewModel.IsPopupVisible) or nameof(PlayerViewModel.IsExtraPanelVisible) or nameof(PlayerViewModel.IsSubtitleSettingsVisible)
            or nameof(PlayerViewModel.UsingPanscan) or nameof(PlayerViewModel.Presentation) or nameof(PlayerViewModel.ErrorMessage))
        {
            RefreshInteractiveChoices();
        }
    }

    private void RefreshInteractiveChoices()
    {
        var owner = _loaded ? ViewModel : null;
        var top = owner is not null && IsOverlayHeaderVisible(true, owner.IsEmbedded, owner.Presentation) == Visibility.Visible
            ? CommandDanmakuHeaderHeight : 0;
        FrameworkElement? bar = owner is not null && UsesOverlayTransport(owner.Presentation) ? TransportControls : IslandTransport;
        InteractiveChoices?.SetContext(owner, top, Math.Max(56, bar?.ActualHeight ?? 0));
        UpdateStoryTreeChrome(owner);
    }

    private void UpdateStoryTreeChrome(PlayerViewModel? owner)
    {
        var isCompact = owner?.Presentation == PlayerPresentationMode.CompactOverlay;
        var usable = _loaded && owner is { IsInteractiveVideo: true, IsPlaybackClosing: false }
            && string.IsNullOrEmpty(owner.ErrorMessage);
        var enabled = usable && !owner!.IsInteractiveVideoUnavailable && !owner.IsInteractiveTransitioning
            && !owner.IsConnecting && owner.InteractionRoute.Count > 0;

        var entryVisibility = usable && !isCompact ? Visibility.Visible : Visibility.Collapsed;
        if (StoryTreeEntryVisibility != entryVisibility) StoryTreeEntryVisibility = entryVisibility;
        if (IsStoryTreeEntryEnabled != enabled) IsStoryTreeEntryEnabled = enabled;

        if (usable) StoryTreeHosts.AddOrUpdate(owner!, this);
        var pageOwner = usable && owner!.IsEmbedded && owner.Presentation == PlayerPresentationMode.Normal ? owner : null;
        SetStoryTreePageState(pageOwner, pageOwner is not null && enabled);

        if ((!enabled || isCompact || owner?.IsWindowDeactivated == true) && _storyFlyout?.IsOpen == true)
        {
            _storyFlyout.Hide();
        }
    }

    private void SetStoryTreePageState(PlayerViewModel? owner, bool enabled)
    {
        if (ReferenceEquals(_storyPageOwner, owner) && _storyPageEnabled == enabled) return;
        _storyPageOwner = owner;
        _storyPageEnabled = enabled;
        StoryTreePageEntryChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnStoryTreeButtonClick(object sender, RoutedEventArgs e)
        => ToggleStoryTree(sender as FrameworkElement);

    private void ToggleStoryTree(FrameworkElement? anchor)
    {
        if (!_loaded || ViewModel is not { IsInteractiveVideo: true, IsPlaybackClosing: false, IsConnecting: false,
            IsInteractiveVideoUnavailable: false, IsInteractiveTransitioning: false } vm
            || !vm.IsControlsVisible || vm.IsWindowDeactivated || vm.InteractionRoute.Count == 0
            || RootGrid.ActualWidth <= 0 || RootGrid.ActualHeight <= 0)
        {
            return;
        }

        var flyout = EnsureStoryFlyout();
        if (flyout.IsOpen)
        {
            flyout.Hide();
            return;
        }

        PopulateStoryFlyout(vm);

        var rootWidth = RootGrid.ActualWidth;
        var rootHeight = RootGrid.ActualHeight;
        var panelWidth = Math.Max(StoryFlyoutMinimumWidth, Math.Min(StoryFlyoutPreferredWidth, rootWidth - (StoryFlyoutEdge * 2)));
        _storyRootPanel!.Width = panelWidth;
        _storyScroller!.MaxHeight = Math.Clamp(rootHeight - 160, 80, 360);

        if (anchor is { IsLoaded: true })
        {
            flyout.ShowAt(anchor, new FlyoutShowOptions
            {
                Placement = FlyoutPlacementMode.BottomEdgeAlignedRight,
                ShowMode = FlyoutShowMode.Standard,
            });
            return;
        }

        var headerShown = IsOverlayHeaderVisible(vm.IsControlsVisible, vm.IsEmbedded, vm.Presentation) == Visibility.Visible;
        var top = headerShown && rootHeight >= 400 ? SponsorHeaderRow : StoryFlyoutEdge / 2;
        var left = Math.Max(StoryFlyoutEdge / 2, rootWidth - panelWidth - StoryFlyoutEdge);
        flyout.ShowAt(RootGrid, new FlyoutShowOptions
        {
            Position = new Point(left + (panelWidth / 2), top),
            Placement = FlyoutPlacementMode.Bottom,
            ShowMode = FlyoutShowMode.Standard,
        });
    }

    private Flyout EnsureStoryFlyout()
    {
        if (_storyFlyout is not null) return _storyFlyout;

        var headerIcon = new FluentSymbolIcon
        {
            Symbol = FluentSymbol.BranchFork,
            FontSize = 15,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = GetThemeBrush("AccentTextFillColorPrimaryBrush"),
        };
        var headerTitle = new TextBlock
        {
            Text = ResourceToolkit.GetLocalizedString(StringNames.InteractiveStoryTree),
            VerticalAlignment = VerticalAlignment.Center,
            Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"],
        };
        var titleRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center,
        };
        titleRow.Children.Add(headerIcon);
        titleRow.Children.Add(headerTitle);

        var replayLabel = ResourceToolkit.GetLocalizedString(StringNames.InteractiveReplayFromStart);
        var replayContent = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center,
        };
        replayContent.Children.Add(new FluentSymbolIcon
        {
            Symbol = FluentSymbol.ArrowSync,
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
        });
        replayContent.Children.Add(new TextBlock
        {
            Text = replayLabel,
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
        });

        _storyReplayButton = new Button
        {
            Content = replayContent,
            Padding = new Thickness(10, 5, 10, 5),
            VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetName(_storyReplayButton, replayLabel);
        _storyReplayButton.Click += OnStoryReplayClick;

        var header = new Grid { ColumnSpacing = 8 };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(titleRow, 0);
        Grid.SetColumn(_storyReplayButton, 1);
        header.Children.Add(titleRow);
        header.Children.Add(_storyReplayButton);

        var divider = new Border
        {
            Height = 1,
            Background = GetThemeBrush("DividerStrokeColorDefaultBrush"),
        };

        _storyRoutePanel = new StackPanel { Spacing = 4 };
        _storyScroller = new ScrollViewer
        {
            MaxHeight = 360,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalScrollMode = ScrollMode.Disabled,
            Content = _storyRoutePanel,
        };

        _storyRootPanel = new Grid { Padding = new Thickness(14, 12, 14, 12), RowSpacing = 10 };
        _storyRootPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _storyRootPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _storyRootPanel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Grid.SetRow(header, 0);
        Grid.SetRow(divider, 1);
        Grid.SetRow(_storyScroller, 2);
        _storyRootPanel.Children.Add(header);
        _storyRootPanel.Children.Add(divider);
        _storyRootPanel.Children.Add(_storyScroller);

        var flyout = new Flyout
        {
            Content = _storyRootPanel,
            FlyoutPresenterStyle = (Style)Resources["SponsorPanelFlyoutPresenterStyle"],
        };
        flyout.Opened += OnOverlayFlyoutOpened;
        _storyFlyout = flyout;
        return flyout;
    }

    private void PopulateStoryFlyout(PlayerViewModel owner)
    {
        if (_storyRoutePanel is null) return;
        _storyRoutePanel.Children.Clear();

        var route = owner.InteractionRoute;
        var currentLabel = ResourceToolkit.GetLocalizedString(StringNames.InteractiveCurrentNode);
        var nodeFormat = ResourceToolkit.GetLocalizedString(StringNames.InteractiveNodeNumber);
        var itemButtonStyle = (Style)Resources["ItemButtonStyle"];
        var captionStyle = (Style)Application.Current.Resources["CaptionTextBlockStyle"];
        var accentBrush = GetThemeBrush("AccentFillColorDefaultBrush");
        var accentTextBrush = GetThemeBrush("AccentTextFillColorPrimaryBrush");
        var secondaryTextBrush = GetThemeBrush("TextFillColorSecondaryBrush");
        var selectedSurfaceBrush = GetThemeBrush("ControlFillColorDefaultBrush");
        var subtleStrokeBrush = GetThemeBrush("ControlStrokeColorDefaultBrush");

        for (var i = 0; i < route.Count; i++)
        {
            var entry = route[i];
            var isCurrent = i == route.Count - 1;
            var title = !string.IsNullOrWhiteSpace(entry.Title)
                ? entry.Title
                : string.Format(CultureInfo.CurrentCulture, nodeFormat, i + 1);
            var detail = isCurrent ? currentLabel : entry.ChosenOptionText;
            var accessibleName = string.IsNullOrWhiteSpace(detail) ? title : $"{title} · {detail}";

            var rowRoot = new Grid();
            if (isCurrent)
            {
                rowRoot.Children.Add(new Border
                {
                    Background = selectedSurfaceBrush,
                    BorderBrush = subtleStrokeBrush,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(6),
                    IsHitTestVisible = false,
                });
            }

            var contentGrid = new Grid
            {
                Padding = new Thickness(8, 8, 10, 8),
                ColumnSpacing = 10,
            };
            contentGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4) });
            contentGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var indicator = new Rectangle
            {
                Width = 3,
                Height = isCurrent ? 22 : 10,
                RadiusX = 1.5,
                RadiusY = 1.5,
                VerticalAlignment = VerticalAlignment.Center,
                Fill = isCurrent ? accentBrush : secondaryTextBrush,
                Opacity = isCurrent ? 1.0 : 0.35,
                IsHitTestVisible = false,
            };
            Grid.SetColumn(indicator, 0);
            contentGrid.Children.Add(indicator);

            var textStack = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            textStack.Children.Add(new TextBlock
            {
                Text = title,
                FontWeight = isCurrent ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
                MaxLines = 1,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            if (!string.IsNullOrWhiteSpace(detail))
            {
                textStack.Children.Add(new TextBlock
                {
                    Text = detail,
                    Style = captionStyle,
                    Foreground = isCurrent ? accentTextBrush : secondaryTextBrush,
                    MaxLines = 1,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                });
            }

            Grid.SetColumn(textStack, 1);
            contentGrid.Children.Add(textStack);
            rowRoot.Children.Add(contentGrid);

            var button = new Button
            {
                Style = itemButtonStyle,
                Margin = new Thickness(0),
                Content = rowRoot,
                Background = StoryTransparentBrush,
            };
            AutomationProperties.SetName(button, accessibleName);
            AutomationProperties.SetItemStatus(button, isCurrent ? currentLabel : string.Empty);
            button.Click += async (_, _) =>
            {
                _storyFlyout?.Hide();
                if (ReferenceEquals(ViewModel, owner)) await owner.BacktrackInteractionAsync(entry);
            };
            _storyRoutePanel.Children.Add(button);
        }
    }

    private async void OnStoryReplayClick(object sender, RoutedEventArgs e)
    {
        _storyFlyout?.Hide();
        if (ViewModel is { } owner) await owner.RestartInteractionAsync();
    }

    private static Brush? GetThemeBrush(string resourceKey)
        => Application.Current.Resources.TryGetValue(resourceKey, out var resource) ? resource as Brush : null;

    private bool IsWithinInteractionFallback(object source)
    {
        for (var element = source as DependencyObject; element is not null; element = VisualTreeHelper.GetParent(element))
        {
            if (ReferenceEquals(element, EmbeddedInteractionNoticeHost)) return true;
            if (ReferenceEquals(element, this)) break;
        }

        return false;
    }
}
