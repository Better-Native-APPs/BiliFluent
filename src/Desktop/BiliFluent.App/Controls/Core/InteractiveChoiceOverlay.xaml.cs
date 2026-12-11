// Copyright (c) BiliFluent. All rights reserved.

using BiliCopilot.UI.Features.Playback.Interaction;
using BiliCopilot.UI.Models.Constants;
using BiliCopilot.UI.Toolkits;
using BiliCopilot.UI.ViewModels.Core;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Media;
using System.Globalization;

namespace BiliCopilot.UI.Controls.Core;

public sealed partial class InteractiveChoiceOverlay : UserControl
{
    private PlayerViewModel? _owner;
    private InteractivePrompt? _prompt;
    private double _topInset;
    private double _bottomInset;
    private bool _usingPanscan;
    private bool _preferList;
    private bool _placing;

    public InteractiveChoiceOverlay()
    {
        InitializeComponent();
        SizeChanged += (_, _) => PlaceChoices();
    }

    internal void SetContext(PlayerViewModel? owner, double topInset, double bottomInset)
    {
        if (!ReferenceEquals(owner, _owner))
        {
            StoryFlyout.Hide();
            _owner = owner;
            SetPrompt(null);
        }

        if (owner is not { IsInteractiveVideo: true, IsPlaybackClosing: false, IsWindowDeactivated: false,
            IsExtraPanelVisible: false, IsSubtitleSettingsVisible: false, IsPopupVisible: false })
        {
            Visibility = Visibility.Collapsed;
            StoryFlyout.Hide();
            return;
        }

        Visibility = Visibility.Visible;
        var enabled = !owner.IsInteractiveVideoUnavailable && !owner.IsInteractiveTransitioning && !owner.IsConnecting;
        StoryButton.IsEnabled = enabled && owner.InteractionRoute.Count > 0;
        if (!StoryButton.IsEnabled) StoryFlyout.Hide();
        var placementChanged = _topInset != topInset || _bottomInset != bottomInset || _usingPanscan != owner.UsingPanscan;
        _usingPanscan = owner.UsingPanscan;
        _topInset = topInset;
        _bottomInset = bottomInset;
        StoryButton.Margin = new Thickness(0, topInset + 8, 12, 0);
        ChoiceCard.Margin = new Thickness(12, 8, 12, bottomInset + 8);
        var prompt = owner.IsInteractiveVideoUnavailable ? null : owner.InteractionPrompt;
        if (placementChanged) PlaceChoices();
        SetPrompt(prompt);
        ChoiceCard.IsHitTestVisible = enabled;
        HotspotCanvas.IsHitTestVisible = enabled;
        ModeButton.IsEnabled = enabled;
        foreach (var child in ChoiceList.Children.OfType<Button>()) child.IsEnabled = enabled;
        foreach (var child in HotspotCanvas.Children.OfType<Button>()) child.IsEnabled = enabled;
        SetCountdown(owner.InteractionCountdown);
    }

    internal void SetCountdown(double value) => ChoiceCountdown.Value = value;

    internal bool ContainsInput(object source)
    {
        for (var element = source as DependencyObject; element is not null; element = VisualTreeHelper.GetParent(element))
        {
            if (ReferenceEquals(element, this)) return true;
        }

        return false;
    }

    private void SetPrompt(InteractivePrompt? prompt)
    {
        if (ReferenceEquals(_prompt, prompt)) return;
        _prompt = prompt;
        _preferList = false;
        ChoiceList.Children.Clear();
        HotspotCanvas.Children.Clear();
        ChoiceCard.Visibility = Visibility.Collapsed;
        HotspotCanvas.Visibility = Visibility.Collapsed;
        if (prompt is null || _owner is not { } owner) return;

        ChoiceCountdown.Visibility = prompt.Duration > 0 ? Visibility.Visible : Visibility.Collapsed;
        ChoiceTitle.Text = FirstText(prompt.Question?.Title, owner.InteractionEdge?.Title,
            prompt.IsEnding ? Text(StringNames.InteractiveEnding) : string.Empty);
        if (prompt.IsEnding)
        {
            ChoiceList.Children.Add(CreateButton(Text(StringNames.InteractiveReplayFromStart), "ReplayButtonStyle", OnRestartClick));
            var route = owner.InteractionRoute;
            if (route.Count > 1)
            {
                var previous = route[^2];
                ChoiceList.Children.Add(CreateButton(Text(StringNames.InteractiveBackToBranch), "ChoiceButtonStyle",
                    async (_, _) => { if (ReferenceEquals(_owner, owner) && ReferenceEquals(_prompt, prompt)) await owner.BacktrackInteractionAsync(previous); }));
            }
        }
        else
        {
            for (var index = 0; index < prompt.Choices.Count; index++)
            {
                var choice = prompt.Choices[index];
                var label = FirstText(choice.Option, Format(StringNames.InteractiveChoiceNumber, index + 1));
                var style = choice.IsDefault == 1 ? "DefaultChoiceButtonStyle" : "ChoiceButtonStyle";
                async void Choose(object sender, RoutedEventArgs args)
                {
                    if (ReferenceEquals(_owner, owner)) await owner.ChooseInteractionAsync(prompt, choice);
                }

                ChoiceList.Children.Add(CreateButton(label, style, Choose));
                if (prompt.Question?.Type == 2) HotspotCanvas.Children.Add(CreateButton(label, style, Choose));
            }
        }

        ChoiceCard.Visibility = Visibility.Visible;
        PlaceChoices();
    }

    private void PlaceChoices()
    {
        if (_placing || _prompt is not { } prompt || _owner is null) return;
        _placing = true;
        try
        {
            var maxButtonWidth = Math.Clamp(ActualWidth - 48, 80, 260);
            foreach (var button in ChoiceList.Children.OfType<Button>()) button.MaxWidth = maxButtonWidth;
            ChoiceScroller.MaxHeight = Math.Max(36, ActualHeight - _topInset - _bottomInset - 110);
            var onVideo = false;
            var hotspotAvailable = false;
            if (prompt.Question?.Type == 2 && !_usingPanscan && HotspotCanvas.Children.Count == prompt.Choices.Count)
            {
                var hotspots = new InteractiveHotspot[prompt.Choices.Count];
                for (var i = 0; i < hotspots.Length; i++)
                {
                    var button = (Button)HotspotCanvas.Children[i];
                    var choice = prompt.Choices[i];
                    button.MaxWidth = maxButtonWidth;
                    button.Measure(new Size(maxButtonWidth, double.PositiveInfinity));
                    hotspots[i] = new(choice.X ?? double.NaN, choice.Y ?? double.NaN, button.DesiredSize.Width,
                        button.DesiredSize.Height, choice.TextAlign);
                }

                hotspotAvailable = InteractiveHotspotPlacement.TryPlace(ActualWidth, ActualHeight, _owner.InteractionEdge?.Dimension,
                    hotspots, out var placements, _topInset + 48, _bottomInset + 76);
                if (hotspotAvailable && !_preferList)
                {
                    onVideo = true;
                    for (var i = 0; i < placements.Count; i++)
                    {
                        Canvas.SetLeft(HotspotCanvas.Children[i], placements[i].X);
                        Canvas.SetTop(HotspotCanvas.Children[i], placements[i].Y);
                    }
                }
            }

            HotspotCanvas.Visibility = onVideo ? Visibility.Visible : Visibility.Collapsed;
            ChoiceScroller.Visibility = onVideo ? Visibility.Collapsed : Visibility.Visible;
            ChoiceTitle.Visibility = !onVideo && !string.IsNullOrEmpty(ChoiceTitle.Text) ? Visibility.Visible : Visibility.Collapsed;
            ModeButton.Visibility = hotspotAvailable ? Visibility.Visible : Visibility.Collapsed;
            if (hotspotAvailable)
            {
                var label = Text(onVideo ? StringNames.InteractiveChoiceList : StringNames.InteractiveShowHotspots);
                ModeButton.Content = label;
                AutomationProperties.SetName(ModeButton, label);
            }
        }
        finally { _placing = false; }
    }

    private void OnChoiceModeClick(object sender, RoutedEventArgs args)
    {
        _preferList = !_preferList;
        PlaceChoices();
    }

    private void OnStoryOpening(object sender, object args)
    {
        StoryRoute.Children.Clear();
        if (_owner is not { } owner) return;
        StoryReplayButton.MaxWidth = Math.Clamp(ActualWidth - 48, 120, 320);
        StoryScroller.MaxHeight = Math.Clamp(ActualHeight - 110, 48, 360);
        var route = owner.InteractionRoute;
        for (var i = 0; i < route.Count; i++)
        {
            var entry = route[i];
            var current = i == route.Count - 1;
            var title = FirstText(entry.Title, Format(StringNames.InteractiveNodeNumber, i + 1));
            var detail = current ? Text(StringNames.InteractiveCurrentNode) : entry.ChosenOptionText;
            var label = string.IsNullOrWhiteSpace(detail) ? title : $"{title} · {detail}";
            var button = CreateButton(label, current ? "DefaultChoiceButtonStyle" : "ChoiceButtonStyle", async (_, _) =>
            {
                StoryFlyout.Hide();
                if (ReferenceEquals(_owner, owner)) await owner.BacktrackInteractionAsync(entry);
            });
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.MaxWidth = StoryReplayButton.MaxWidth;
            AutomationProperties.SetItemStatus(button, current ? detail : string.Empty);
            StoryRoute.Children.Add(button);
        }
    }

    private async void OnRestartClick(object sender, RoutedEventArgs args)
    {
        StoryFlyout.Hide();
        if (_owner is { } owner) await owner.RestartInteractionAsync();
    }

    private Button CreateButton(string label, string style, RoutedEventHandler click)
    {
        var button = new Button
        {
            Style = (Style)Resources[style],
            Content = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap },
        };
        AutomationProperties.SetName(button, label);
        button.Click += click;
        return button;
    }

    private static string Text(StringNames key) => ResourceToolkit.GetLocalizedString(key);
    private static string Format(StringNames key, int n) => string.Format(CultureInfo.CurrentCulture, Text(key), n);
    private static string FirstText(params string?[] values) => values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? string.Empty;
}
