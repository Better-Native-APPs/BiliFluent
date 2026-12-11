// Copyright (c) BiliFluent. All rights reserved.

using BiliCopilot.UI.ViewModels.Core;
using Microsoft.UI.Xaml.Media;

namespace BiliCopilot.UI.Controls.Core;

public sealed partial class PlayerOverlay
{
    private void OnInteractiveChoicesPropertyChanged(string? property)
    {
        if (property == nameof(PlayerViewModel.InteractionCountdown))
        {
            InteractiveChoices.SetCountdown(ViewModel?.InteractionCountdown ?? 0);
            return;
        }

        if (property is null or "" or nameof(PlayerViewModel.InteractionPrompt) or nameof(PlayerViewModel.InteractionEdge)
            or nameof(PlayerViewModel.InteractionRoute) or nameof(PlayerViewModel.IsInteractiveVideo)
            or nameof(PlayerViewModel.IsInteractiveVideoUnavailable) or nameof(PlayerViewModel.IsInteractiveTransitioning)
            or nameof(PlayerViewModel.IsWindowDeactivated) or nameof(PlayerViewModel.IsConnecting) or nameof(PlayerViewModel.IsPlaybackClosing)
            or nameof(PlayerViewModel.IsPopupVisible) or nameof(PlayerViewModel.IsExtraPanelVisible) or nameof(PlayerViewModel.IsSubtitleSettingsVisible)
            or nameof(PlayerViewModel.UsingPanscan) or nameof(PlayerViewModel.Presentation))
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
    }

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
