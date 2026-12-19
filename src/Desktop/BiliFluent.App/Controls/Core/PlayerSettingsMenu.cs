// Copyright (c) BiliFluent. All rights reserved.

using BiliCopilot.UI.Models.Constants;
using BiliCopilot.UI.Toolkits;
using BiliCopilot.UI.ViewModels.Core;
using Microsoft.UI.Xaml.Data;

namespace BiliCopilot.UI.Controls.Core;

internal static class PlayerSettingsMenu
{
    internal static void Populate(MenuFlyout flyout, PlayerViewModel owner, Action showSubtitles)
    {
        flyout.Items.Clear();

        if (owner.CanNavigatePlaylist)
        {
            var loop = new MenuFlyoutSubItem { Text = Text(StringNames.PlaybackLoop) };
            AddLoopMode(StringNames.NoLoop, "None", nameof(PlayerViewModel.IsPlaybackLoopOff));
            AddLoopMode(StringNames.SingleLoop, "Single", nameof(PlayerViewModel.IsSinglePlaybackLoop));
            AddLoopMode(StringNames.ListLoop, "List", nameof(PlayerViewModel.IsListPlaybackLoop));
            flyout.Items.Add(loop);

            void AddLoopMode(StringNames label, string mode, string property)
            {
                var option = new RadioMenuFlyoutItem
                {
                    Text = Text(label),
                    GroupName = "PlaybackLoop",
                    Command = owner.SetPlaybackLoopModeCommand,
                    CommandParameter = mode,
                };
                option.SetBinding(ToggleMenuFlyoutItem.IsCheckedProperty, Bind(owner, property));
                loop.Items.Add(option);
            }
        }

        if (owner.CanSeek)
        {
            var highEnergy = new ToggleMenuFlyoutItem { Text = Text(StringNames.HighEnergyBar) };
            highEnergy.SetBinding(ToggleMenuFlyoutItem.IsCheckedProperty,
                Bind(owner, nameof(PlayerViewModel.IsHighEnergyBarVisible), BindingMode.TwoWay));
            flyout.Items.Add(highEnergy);
        }

        var volumeNormalization = new ToggleMenuFlyoutItem { Text = Text(StringNames.VolumeNormalization) };
        volumeNormalization.SetBinding(ToggleMenuFlyoutItem.IsCheckedProperty,
            Bind(owner, nameof(PlayerViewModel.IsVolumeNormalizationEnabled), BindingMode.TwoWay));
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(volumeNormalization, "PlayerSettingsVolumeNormalizationToggle");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(volumeNormalization, Text(StringNames.VolumeNormalization));
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetHelpText(volumeNormalization, Text(StringNames.VolumeNormalizationDescription));
        flyout.Items.Add(volumeNormalization);

        var panscan = new ToggleMenuFlyoutItem
        {
            Text = Text(StringNames.CutBlackArea),
            Command = owner.TogglePanscanCommand,
        };
        panscan.SetBinding(ToggleMenuFlyoutItem.IsCheckedProperty, Bind(owner, nameof(PlayerViewModel.UsingPanscan)));
        flyout.Items.Add(panscan);

        if (owner.CanUseSubtitles)
        {
            var subtitle = new MenuFlyoutItem
            {
                Text = Text(StringNames.SubtitleSetting),
                IsEnabled = owner.Player?.IsPlaybackInitialized == true,
            };
            subtitle.Click += (_, _) => showSubtitles();
            flyout.Items.Add(subtitle);
        }

        flyout.Closed -= ReleaseItems;
        flyout.Closed += ReleaseItems;
    }

    private static void ReleaseItems(object? sender, object e)
    {
        if (sender is not MenuFlyout flyout) return;
        flyout.Closed -= ReleaseItems;
        // Menu item invocation and the owner's Closed callbacks can still be on the stack.
        flyout.DispatcherQueue.TryEnqueue(() =>
        {
            if (!flyout.IsOpen) flyout.Items.Clear();
        });
    }

    private static Binding Bind(PlayerViewModel owner, string property, BindingMode mode = BindingMode.OneWay)
        => new() { Source = owner, Path = new PropertyPath(property), Mode = mode };

    private static string Text(StringNames name) => ResourceToolkit.GetLocalizedString(name);
}
