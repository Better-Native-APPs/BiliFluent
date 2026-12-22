// Copyright (c) BiliFluent. All rights reserved.

using Microsoft.UI.Xaml.Automation.Peers;

namespace BiliCopilot.UI.Controls.Core;

/// <summary>Announces only changed, visible live content, including visibility changes of ancestors.</summary>
internal static class PlayerAutomationLiveRegion
{
    public static void Track(FrameworkElement element, DependencyProperty contentProperty)
    {
        var lastContent = string.Empty;
        void Announce()
        {
            if (!AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged)) return;
            if (!element.IsLoaded) return;
            for (DependencyObject? node = element; node is not null; node = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(node))
            {
                if (node is UIElement { Visibility: Visibility.Collapsed })
                {
                    lastContent = string.Empty;
                    return;
                }
            }

            var content = element.GetValue(contentProperty)?.ToString() ?? string.Empty;
            if (content == lastContent || string.IsNullOrWhiteSpace(content)) return;
            lastContent = content;
            FrameworkElementAutomationPeer.FromElement(element)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }

        var ancestors = new List<(UIElement Element, long Token)>();
        element.RegisterPropertyChangedCallback(contentProperty, (_, _) => Announce());
        element.Loaded += (_, _) =>
        {
            for (DependencyObject? node = element; node is not null; node = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(node))
            {
                if (node is UIElement visual)
                    ancestors.Add((visual, visual.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, (_, _) => Announce())));
            }
            Announce();
        };
        element.Unloaded += (_, _) =>
        {
            foreach (var (visual, token) in ancestors) visual.UnregisterPropertyChangedCallback(UIElement.VisibilityProperty, token);
            ancestors.Clear();
            lastContent = string.Empty;
        };
    }
}
