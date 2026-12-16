// Copyright (c) BiliFluent. All rights reserved.

using BiliCopilot.UI.Features.Playback.Interaction;
using BiliCopilot.UI.Models.Constants;
using BiliCopilot.UI.Toolkits;
using BiliCopilot.UI.ViewModels.Core;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Richasy.BiliKernel.Models.Media;
using System.Globalization;
using Windows.UI;
using FluentSymbol = FluentIcons.Common.Symbol;
using FluentSymbolIcon = FluentIcons.WinUI.SymbolIcon;

namespace BiliCopilot.UI.Controls.Core;

public sealed partial class InteractiveChoiceOverlay : UserControl
{
    private static readonly SolidColorBrush DefaultTitleBrush = new(Colors.White);
    private static readonly SolidColorBrush DefaultSecondaryBrush = new(Color.FromArgb(0xD6, 0xFF, 0xFF, 0xFF));
    private static readonly SolidColorBrush VariableLabelBrush = new(Color.FromArgb(0xB8, 0xFF, 0xFF, 0xFF));
    private static readonly SolidColorBrush DefaultShadowTextBrush = new(Color.FromArgb(0xB8, 0x00, 0x00, 0x00));
    private static readonly SolidColorBrush SkinButtonBackingBrush = new(Color.FromArgb(0x94, 0x0A, 0x0D, 0x14));
    private static readonly SolidColorBrush HotspotHaloBrush = new(Color.FromArgb(0x88, 0x00, 0x00, 0x00));
    private static readonly SolidColorBrush FallbackDotRingBrush = new(Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF));
    private static readonly SolidColorBrush FallbackDotFillBrush = new(Color.FromArgb(0xC8, 0x14, 0x16, 0x1C));
    private static readonly SolidColorBrush FallbackCardBackgroundBrush = new(Color.FromArgb(0xDE, 0x1C, 0x1C, 0x22));
    private static readonly SolidColorBrush FallbackDefaultCardBackgroundBrush = new(Color.FromArgb(0xE6, 0x1E, 0x23, 0x2D));
    private static readonly SolidColorBrush FallbackCardStrokeBrush = new(Color.FromArgb(0x45, 0xFF, 0xFF, 0xFF));

    private PlayerViewModel? _owner;
    private InteractivePrompt? _prompt;
    private InteractiveSkin? _skin;
    private InteractiveSkinBitmaps? _skinBitmaps;
    private string? _requestedSkinUrl;
    private CancellationTokenSource? _skinLoadCts;
    private IReadOnlyList<InteractiveVisibleVariable>? _renderedVariables;
    private double _topInset;
    private double _bottomInset;
    private bool _usingPanscan;
    private bool _placing;
    private bool _isEnabled = true;

    public InteractiveChoiceOverlay()
    {
        InitializeComponent();
        PlayerAutomationLiveRegion.Track(ChoiceCountdown, AutomationProperties.ItemStatusProperty);
        PlayerAutomationLiveRegion.Track(ChoiceTitle, TextBlock.TextProperty);
        VariableHudShadow.Receivers.Add(ShadowReceiver);
        ChoiceCardShadow.Receivers.Add(ShadowReceiver);
        SizeChanged += (_, _) => PlaceChoices();
        Unloaded += (_, _) =>
        {
            CancelSkinLoad();
            if (_skinBitmaps is null) _requestedSkinUrl = null;
        };
    }

    internal void SetContext(PlayerViewModel? owner, double topInset, double bottomInset)
    {
        if (!ReferenceEquals(owner, _owner))
        {
            _owner = owner;
            _renderedVariables = null;
            SetPrompt(null);
            UpdateSkin(null);
        }

        if (owner is not { IsInteractiveVideo: true, IsPlaybackClosing: false, IsWindowDeactivated: false,
            IsExtraPanelVisible: false, IsSubtitleSettingsVisible: false, IsPopupVisible: false })
        {
            UpdateVariableHud(null, []);
            Visibility = Visibility.Collapsed;
            return;
        }

        Visibility = Visibility.Visible;
        var enabled = !owner.IsInteractiveVideoUnavailable && !owner.IsInteractiveTransitioning && !owner.IsConnecting;
        _isEnabled = enabled;

        var placementChanged = _topInset != topInset || _bottomInset != bottomInset || _usingPanscan != owner.UsingPanscan;
        _usingPanscan = owner.UsingPanscan;
        _topInset = topInset;
        _bottomInset = bottomInset;
        BottomDock.Margin = new Thickness(16, topInset + 12, 16, bottomInset + 16);

        UpdateSkin(owner.IsInteractiveVideoUnavailable ? null : owner.CurrentSkin);
        var prompt = owner.IsInteractiveVideoUnavailable ? null : owner.InteractionPrompt;
        var hudVisibilityChanged = UpdateVariableHud(prompt, owner.VisibleVariables);
        if (!ReferenceEquals(_prompt, prompt)) SetPrompt(prompt);
        else if (placementChanged || hudVisibilityChanged) PlaceChoices();

        ChoiceCard.IsHitTestVisible = enabled;
        HotspotCanvas.IsHitTestVisible = enabled;
        foreach (var child in ChoiceList.Children.OfType<Button>()) child.IsEnabled = enabled;
        foreach (var child in HotspotCanvas.Children.OfType<Button>()) child.IsEnabled = enabled;
        SetCountdown(owner.InteractionCountdown);
    }

    internal void SetCountdown(double value)
    {
        ChoiceCountdown.Value = value;
        AutomationProperties.SetItemStatus(ChoiceCountdown,
            BiliCopilot.UI.Controls.Player.PlayerActionAutomationFormatter.Countdown(value * (_prompt?.Duration ?? 0)));
    }

    internal bool ContainsInput(object source)
    {
        for (var element = source as DependencyObject; element is not null; element = VisualTreeHelper.GetParent(element))
        {
            if (ReferenceEquals(element, this)) return true;
        }

        return false;
    }

    private void UpdateSkin(InteractiveSkin? skin)
    {
        var previousUrl = _skin?.ChoiceImage;
        var skinChanged = !string.Equals(previousUrl, skin?.ChoiceImage, StringComparison.Ordinal)
            || !string.Equals(_skin?.TitleTextColor, skin?.TitleTextColor, StringComparison.Ordinal)
            || !string.Equals(_skin?.TitleShadowColor, skin?.TitleShadowColor, StringComparison.Ordinal)
            || !string.Equals(_skin?.ProgressbarColor, skin?.ProgressbarColor, StringComparison.Ordinal);

        _skin = skin;
        var url = skin?.ChoiceImage?.Trim();
        if (string.IsNullOrWhiteSpace(url))
        {
            CancelSkinLoad();
            _requestedSkinUrl = null;
            if (_skinBitmaps is not null)
            {
                _skinBitmaps = null;
                skinChanged = true;
            }
        }
        else if (!string.Equals(_requestedSkinUrl, url, StringComparison.Ordinal))
        {
            CancelSkinLoad();
            _requestedSkinUrl = url;
            _skinBitmaps = null;
            var cts = new CancellationTokenSource();
            _skinLoadCts = cts;
            _ = LoadSkinAsync(url, cts);
            skinChanged = true;
        }

        ApplySkinColors();
        if (skinChanged && _prompt is not null)
        {
            RebuildPromptButtons();
            PlaceChoices();
        }
    }

    private async Task LoadSkinAsync(string url, CancellationTokenSource cts)
    {
        var bitmaps = await InteractiveSkinLoader.LoadAsync(url, cts.Token);
        if (cts.IsCancellationRequested || !string.Equals(_requestedSkinUrl, url, StringComparison.Ordinal)) return;

        _skinBitmaps = bitmaps;
        if (bitmaps is null) return;

        if (_prompt is not null)
        {
            RebuildPromptButtons();
            PlaceChoices();
        }
    }

    private void CancelSkinLoad()
    {
        var cts = _skinLoadCts;
        _skinLoadCts = null;
        cts?.Cancel();
        cts?.Dispose();
    }

    private void ApplySkinColors()
    {
        ChoiceTitle.Foreground = ResolveTitleTextBrush();
        if (TryCreateBrush(_skin?.ProgressbarColor, minAlpha: 0x30) is { } barBrush)
        {
            ChoiceCountdown.Foreground = barBrush;
        }
        else
        {
            ChoiceCountdown.ClearValue(ProgressBar.ForegroundProperty);
        }
    }

    private bool UpdateVariableHud(InteractivePrompt? prompt, IReadOnlyList<InteractiveVisibleVariable> variables)
    {
        var previousVisibility = VariableHud.Visibility;
        var showHud = prompt is not null && (prompt.Choices.Count > 0 || prompt.IsEnding) && variables.Count > 0;
        if (!showHud)
        {
            VariableHud.Visibility = Visibility.Collapsed;
            if (_renderedVariables is not null)
            {
                VariableList.Children.Clear();
                _renderedVariables = null;
            }
            return previousVisibility != Visibility.Collapsed;
        }

        if (_renderedVariables is not null && ReferenceEquals(_renderedVariables, variables))
        {
            VariableHud.Visibility = Visibility.Visible;
            return previousVisibility != Visibility.Visible;
        }

        _renderedVariables = variables;

        VariableList.Children.Clear();
        foreach (var variable in variables)
        {
            var item = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false,
            };

            item.Children.Add(new TextBlock
            {
                Text = variable.Name,
                FontSize = 12,
                Foreground = VariableLabelBrush,
                VerticalAlignment = VerticalAlignment.Center,
                MaxLines = 1,
                MaxWidth = 180,
                TextTrimming = TextTrimming.CharacterEllipsis,
                IsHitTestVisible = false,
            });
            item.Children.Add(new TextBlock
            {
                Text = variable.FormattedValue,
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = DefaultTitleBrush,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false,
            });

            VariableList.Children.Add(item);
        }

        VariableHud.Visibility = Visibility.Visible;
        return previousVisibility != Visibility.Visible;
    }

    private void SetPrompt(InteractivePrompt? prompt)
    {
        if (ReferenceEquals(_prompt, prompt)) return;
        _prompt = prompt;
        ChoiceList.Children.Clear();
        HotspotCanvas.Children.Clear();
        ChoiceCard.Visibility = Visibility.Collapsed;
        HotspotCanvas.Visibility = Visibility.Collapsed;
        ChoiceScrim.Visibility = Visibility.Collapsed;
        ChoiceCountdown.Visibility = Visibility.Collapsed;
        ChoiceCountdown.Value = 0;
        if (prompt is null || _owner is null) return;

        RebuildPromptButtons();
        PlaceChoices();
    }

    private void RebuildPromptButtons()
    {
        ChoiceList.Children.Clear();
        HotspotCanvas.Children.Clear();
        if (_prompt is not { } prompt || _owner is not { } owner) return;

        ApplySkinColors();
        ChoiceCountdown.Visibility = prompt.Duration > 0 ? Visibility.Visible : Visibility.Collapsed;
        ChoiceTitle.Text = FirstText(prompt.Question?.Title, owner.InteractionEdge?.Title,
            prompt.IsEnding ? Text(StringNames.InteractiveEnding) : string.Empty);

        if (prompt.IsEnding)
        {
            var replayLabel = Text(StringNames.InteractiveReplayFromStart);
            var replayContent = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                VerticalAlignment = VerticalAlignment.Center,
            };
            replayContent.Children.Add(new FluentSymbolIcon
            {
                Symbol = FluentSymbol.ArrowSync,
                FontSize = 14,
                VerticalAlignment = VerticalAlignment.Center,
            });
            replayContent.Children.Add(new TextBlock
            {
                Text = replayLabel,
                VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
            });
            var replayButton = new Button
            {
                Style = (Style)Resources["ReplayButtonStyle"],
                Content = replayContent,
                IsEnabled = _isEnabled,
            };
            AutomationProperties.SetName(replayButton, replayLabel);
            replayButton.Click += OnRestartClick;
            ChoiceList.Children.Add(replayButton);

            var route = owner.InteractionRoute;
            if (route.Count > 1)
            {
                var previous = route[^2];
                var backButton = CreateFluentButton(
                    Text(StringNames.InteractiveBackToBranch),
                    "ChoiceButtonStyle",
                    async (_, _) =>
                    {
                        if (ReferenceEquals(_owner, owner) && ReferenceEquals(_prompt, prompt))
                            await owner.BacktrackInteractionAsync(previous);
                    });
                backButton.IsEnabled = _isEnabled;
                ChoiceList.Children.Add(backButton);
            }
        }
        else
        {
            for (var index = 0; index < prompt.Choices.Count; index++)
            {
                var choice = prompt.Choices[index];
                var label = FirstText(choice.Option, Format(StringNames.InteractiveChoiceNumber, index + 1));
                var isDefault = choice.IsDefault == 1;

                async void Choose(object sender, RoutedEventArgs args)
                {
                    if (ReferenceEquals(_owner, owner)) await owner.ChooseInteractionAsync(prompt, choice);
                }

                var listButton = CreateListChoiceButton(label, isDefault, Choose);
                listButton.IsEnabled = _isEnabled;
                ChoiceList.Children.Add(listButton);

                if (prompt.Question?.Type == 2)
                {
                    var hotspotButton = CreateHotspotChoiceButton(label, isDefault, choice.TextAlign, Choose);
                    hotspotButton.IsEnabled = _isEnabled;
                    HotspotCanvas.Children.Add(hotspotButton);
                }
            }
        }
    }

    private void PlaceChoices()
    {
        if (_placing || _prompt is not { } prompt || _owner is null) return;
        _placing = true;
        try
        {
            var maxListButtonWidth = Math.Clamp(ActualWidth - 72, 120, 290);
            var maxHotspotWidth = Math.Clamp(ActualWidth - 48, 140, 320);
            foreach (var button in ChoiceList.Children.OfType<Button>()) button.MaxWidth = maxListButtonWidth;
            var hudReserve = VariableHud.Visibility == Visibility.Visible ? 46 : 0;
            ChoiceScroller.MaxHeight = Math.Max(48, ActualHeight - _topInset - _bottomInset - 130 - hudReserve);

            var onVideo = false;
            if (prompt.Question?.Type == 2 && !_usingPanscan && HotspotCanvas.Children.Count == prompt.Choices.Count)
            {
                var hotspots = new InteractiveHotspot[prompt.Choices.Count];
                for (var i = 0; i < hotspots.Length; i++)
                {
                    var button = (Button)HotspotCanvas.Children[i];
                    var choice = prompt.Choices[i];
                    button.MaxWidth = maxHotspotWidth;
                    button.Measure(new Size(maxHotspotWidth, double.PositiveInfinity));
                    hotspots[i] = new(choice.X ?? double.NaN, choice.Y ?? double.NaN, button.DesiredSize.Width,
                        button.DesiredSize.Height, choice.TextAlign);
                }

                var hotspotBottomReserve = (prompt.Duration > 0 ? _bottomInset + 64 : _bottomInset + 24) + hudReserve;
                if (InteractiveHotspotPlacement.TryPlace(ActualWidth, ActualHeight, _owner.InteractionEdge?.Dimension,
                    hotspots, out var placements, _topInset + 16, hotspotBottomReserve))
                {
                    onVideo = true;
                    for (var i = 0; i < placements.Count; i++)
                    {
                        Canvas.SetLeft(HotspotCanvas.Children[i], placements[i].X);
                        Canvas.SetTop(HotspotCanvas.Children[i], placements[i].Y);
                    }
                }
            }

            var hasCountdown = prompt.Duration > 0;
            HotspotCanvas.Visibility = onVideo ? Visibility.Visible : Visibility.Collapsed;
            ChoiceScroller.Visibility = onVideo ? Visibility.Collapsed : Visibility.Visible;
            ChoiceTitle.Visibility = !onVideo && !string.IsNullOrEmpty(ChoiceTitle.Text) ? Visibility.Visible : Visibility.Collapsed;

            // In hotspot mode without a countdown, hide ChoiceCard completely so no empty box lingers at the bottom.
            var showCard = !onVideo || hasCountdown;
            ChoiceCard.Visibility = showCard ? Visibility.Visible : Visibility.Collapsed;
            ChoiceCardContent.Padding = onVideo ? new Thickness(16, 10, 16, 10) : new Thickness(20, 16, 20, 16);
            ChoiceCardContent.Spacing = onVideo ? 0 : 12;
            ChoiceScrim.Visibility = Visibility.Visible;
        }
        finally { _placing = false; }
    }

    private Button CreateListChoiceButton(string label, bool isDefault, RoutedEventHandler click)
    {
        if (_skinBitmaps?.ChoiceButton is not null)
        {
            return CreateSkinnedButton(label, isDefault, click);
        }

        return CreateFluentButton(label, isDefault ? "DefaultChoiceButtonStyle" : "ChoiceButtonStyle", click);
    }

    private Button CreateHotspotChoiceButton(string label, bool isDefault, int? textAlign, RoutedEventHandler click)
    {
        var dot = CreateHotspotDot(isDefault);
        var banner = _skinBitmaps?.ChoiceButton is not null
            ? CreateSkinnedBannerVisual(label, isDefault)
            : CreateFluentHotspotBannerVisual(label, isDefault);

        FrameworkElement layout;
        switch (textAlign)
        {
            case 2:
            {
                // Dot on left (at authored x), banner extending right.
                var grid = new Grid { ColumnSpacing = 8 };
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                dot.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(dot, 0);
                Grid.SetColumn(banner, 1);
                grid.Children.Add(dot);
                grid.Children.Add(banner);
                layout = grid;
                break;
            }
            case 4:
            {
                // Banner extending left, dot on right (at authored x).
                var grid = new Grid { ColumnSpacing = 8 };
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                dot.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(banner, 0);
                Grid.SetColumn(dot, 1);
                grid.Children.Add(banner);
                grid.Children.Add(dot);
                layout = grid;
                break;
            }
            case 1:
            {
                // Banner above, dot centered below.
                var stack = new StackPanel { Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center };
                dot.HorizontalAlignment = HorizontalAlignment.Center;
                stack.Children.Add(banner);
                stack.Children.Add(dot);
                layout = stack;
                break;
            }
            default:
            {
                // text_align == 3 or centered default: dot centered above, banner below.
                var stack = new StackPanel { Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center };
                dot.HorizontalAlignment = HorizontalAlignment.Center;
                stack.Children.Add(dot);
                stack.Children.Add(banner);
                layout = stack;
                break;
            }
        }

        var button = new Button
        {
            Style = (Style)Resources["InteractiveChromeFreeButtonStyle"],
            Content = layout,
        };
        AutomationProperties.SetName(button, label);
        button.Click += click;
        return button;
    }

    private FrameworkElement CreateHotspotDot(bool isDefault)
    {
        var host = new Grid
        {
            Width = 28,
            Height = 28,
            IsHitTestVisible = false,
        };

        // Subtle dark backing halo ensures bright or white dots remain crisp over bright video frames.
        host.Children.Add(new Ellipse
        {
            Width = 26,
            Height = 26,
            Fill = HotspotHaloBrush,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
        });

        if (_skinBitmaps?.HotspotDot is { } dotBitmap)
        {
            host.Children.Add(new Image
            {
                Source = dotBitmap,
                Width = 28,
                Height = 28,
                Stretch = Stretch.Uniform,
                IsHitTestVisible = false,
            });
            return host;
        }

        var accent = ResolveAccentBrush();
        host.Children.Add(new Ellipse
        {
            Width = 22,
            Height = 22,
            Fill = FallbackDotFillBrush,
            Stroke = isDefault && accent is not null ? accent : FallbackDotRingBrush,
            StrokeThickness = 2,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
        });
        host.Children.Add(new Ellipse
        {
            Width = 8,
            Height = 8,
            Fill = isDefault && accent is not null ? accent : DefaultTitleBrush,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
        });
        return host;
    }

    private Button CreateSkinnedButton(string label, bool isDefault, RoutedEventHandler click)
    {
        var button = new Button
        {
            Style = (Style)Resources["InteractiveChromeFreeButtonStyle"],
            Content = CreateSkinnedBannerVisual(label, isDefault),
        };
        AutomationProperties.SetName(button, label);
        button.Click += click;
        return button;
    }

    private FrameworkElement CreateSkinnedBannerVisual(string label, bool isDefault)
    {
        var root = new Grid
        {
            MinWidth = 152,
            MinHeight = 48,
        };

        // Inset dark backing stabilizes readability on pure-white scenes without peeking past angled skin corners.
        root.Children.Add(new Border
        {
            Margin = new Thickness(4, 3, 4, 3),
            Background = SkinButtonBackingBrush,
            CornerRadius = new CornerRadius(6),
            IsHitTestVisible = false,
        });

        root.Children.Add(new Image
        {
            Source = _skinBitmaps!.ChoiceButton,
            Stretch = Stretch.Fill,
            IsHitTestVisible = false,
        });

        root.Children.Add(CreateShadowedLabel(label, new Thickness(20, 11, 20, 11), isDefault));
        return root;
    }

    private FrameworkElement CreateFluentHotspotBannerVisual(string label, bool isDefault)
    {
        var accent = ResolveAccentBrush();
        var border = new Border
        {
            MinWidth = 120,
            MinHeight = 40,
            Padding = isDefault ? new Thickness(14, 9, 16, 9) : new Thickness(16, 9, 16, 9),
            Background = isDefault ? FallbackDefaultCardBackgroundBrush : FallbackCardBackgroundBrush,
            BorderBrush = isDefault && accent is not null ? accent : FallbackCardStrokeBrush,
            BorderThickness = new Thickness(isDefault ? 1.5 : 1),
            CornerRadius = new CornerRadius(10),
        };

        if (isDefault && accent is not null)
        {
            var row = new Grid { ColumnSpacing = 8 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var bar = new Rectangle
            {
                Width = 3,
                Height = 16,
                RadiusX = 1.5,
                RadiusY = 1.5,
                Fill = accent,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false,
            };
            var text = new TextBlock
            {
                Text = label,
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                Foreground = DefaultTitleBrush,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(bar, 0);
            Grid.SetColumn(text, 1);
            row.Children.Add(bar);
            row.Children.Add(text);
            border.Child = row;
        }
        else
        {
            border.Child = new TextBlock
            {
                Text = label,
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                Foreground = DefaultTitleBrush,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center,
            };
        }

        return border;
    }

    private FrameworkElement CreateShadowedLabel(string label, Thickness padding, bool isDefault)
    {
        var container = new Grid { Padding = padding, IsHitTestVisible = false };
        var shadowBrush = TryCreateBrush(_skin?.TitleShadowColor, minAlpha: 0x20) ?? DefaultShadowTextBrush;
        var foregroundBrush = ResolveTitleTextBrush();
        var weight = isDefault ? FontWeights.Bold : FontWeights.SemiBold;

        container.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 14,
            FontWeight = weight,
            Foreground = shadowBrush,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 1, 0, -1),
            IsHitTestVisible = false,
        });
        container.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 14,
            FontWeight = weight,
            Foreground = foregroundBrush,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
        });
        return container;
    }

    private Button CreateFluentButton(string label, string styleKey, RoutedEventHandler click)
    {
        var button = new Button
        {
            Style = (Style)Resources[styleKey],
            Content = new TextBlock
            {
                Text = label,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
            },
        };
        AutomationProperties.SetName(button, label);
        button.Click += click;
        return button;
    }

    private SolidColorBrush ResolveTitleTextBrush(double alphaScale = 1.0)
    {
        if (InteractiveSkinColor.TryParse(_skin?.TitleTextColor, out var parsed) && parsed.A >= 0x30)
        {
            var alpha = (byte)Math.Clamp((int)Math.Round(parsed.A * alphaScale), 0, 255);
            return new SolidColorBrush(Color.FromArgb(alpha, parsed.R, parsed.G, parsed.B));
        }

        return alphaScale < 0.99 ? DefaultSecondaryBrush : DefaultTitleBrush;
    }

    private static SolidColorBrush? TryCreateBrush(string? hex, byte minAlpha)
    {
        if (!InteractiveSkinColor.TryParse(hex, out var parsed) || parsed.A < minAlpha) return null;
        return new SolidColorBrush(Color.FromArgb(parsed.A, parsed.R, parsed.G, parsed.B));
    }

    private Brush? ResolveAccentBrush()
        => Application.Current.Resources.TryGetValue("AccentFillColorDefaultBrush", out var resource)
            ? resource as Brush
            : null;

    private async void OnRestartClick(object sender, RoutedEventArgs args)
    {
        if (_owner is { } owner) await owner.RestartInteractionAsync();
    }

    private static string Text(StringNames key) => ResourceToolkit.GetLocalizedString(key);
    private static string Format(StringNames key, int n) => string.Format(CultureInfo.CurrentCulture, Text(key), n);
    private static string FirstText(params string?[] values) => values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? string.Empty;
}
