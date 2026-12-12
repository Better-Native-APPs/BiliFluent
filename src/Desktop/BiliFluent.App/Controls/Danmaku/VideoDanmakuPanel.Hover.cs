// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.Controls.Core;
using BiliCopilot.UI.Models.Constants;
using BiliCopilot.UI.Toolkits;
using BiliCopilot.UI.ViewModels.Core;
using Microsoft.UI.Content;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Richasy.Danmaku.Legacy;

namespace BiliCopilot.UI.Controls.Danmaku;

/// <summary>
/// Hover actions for one danmaku drawn by Win2D or Composition.
/// </summary>
/// <remarks>
/// The panel sits below the player's interactive surface and never receives pointer input itself.
/// It only observes the pointer events of the hosting overlay, so click, double click, drag,
/// context menu and wheel keep going to the surface untouched.
/// </remarks>
public sealed partial class VideoDanmakuPanel
{
    private const int HoverTickMs = 50; // Hit tests run on this timer, never per pointer event.
    private const int HoverDwellMs = 280;
    private const int HoverLeaveGraceMs = 320;
    private const int HoverPointerFreshMs = 400;

    private PlayerOverlay? _hoverOverlay;
    private UIElement? _hoverPressRoot;
    private ContentCoordinateConverter? _hoverCoordinates;
    private PointerEventHandler? _hoverMovedHandler;
    private PointerEventHandler? _hoverPressedHandler;
    private PointerEventHandler? _hoverExitedHandler;
    private DispatcherQueueTimer? _hoverTimer;
    private Point _hoverPoint;
    private bool _hoverPointValid;
    private long _hoverMovedAt;
    private string? _hoverCandidateId;
    private long _hoverCandidateSince;
    private string? _hoverId;
    private string _hoverText = string.Empty;
    private Rect _hoverBounds;
    private double _hoverAnchorX;
    private Rect _hoverRootZone;
    private long _hoverLeftAt;
    private bool _hoverPointerInBar;
    private int _hoverSession;
    private int _hoverRedrawVersion;
    private long _hoverGeneration;
    private int _hoverProgress;
    private int? _hoverLikes;
    private bool _hoverLiked;
    private bool _hoverLikeBusy;
    private int _hoverLikeVersion;

    private void AttachHover()
    {
        for (var parent = VisualTreeHelper.GetParent(this); parent is not null; parent = VisualTreeHelper.GetParent(parent))
        {
            if (parent is PlayerOverlay overlay)
            {
                _hoverOverlay = overlay;
                break;
            }
        }

        if (_hoverOverlay is null) return;
        _hoverMovedHandler ??= OnHoverPointerMoved;
        _hoverPressedHandler ??= OnHoverPointerPressed;
        _hoverExitedHandler ??= OnHoverPointerExited;
        // Observe only: handled events are included and nothing is marked handled here.
        _hoverOverlay.AddHandler(PointerMovedEvent, _hoverMovedHandler, true);
        _hoverOverlay.AddHandler(PointerExitedEvent, _hoverExitedHandler, true);
        // Also close on presses in transports hosted outside the player overlay.
        _hoverPressRoot = XamlRoot?.Content ?? _hoverOverlay;
        _hoverPressRoot.AddHandler(PointerPressedEvent, _hoverPressedHandler, true);
        SizeChanged += OnHoverPanelSizeChanged;
    }

    private void DetachHover()
    {
        ResetHoverTracking();
        if (_hoverOverlay is null) return;
        _hoverOverlay.RemoveHandler(PointerMovedEvent, _hoverMovedHandler!);
        _hoverOverlay.RemoveHandler(PointerExitedEvent, _hoverExitedHandler!);
        _hoverPressRoot?.RemoveHandler(PointerPressedEvent, _hoverPressedHandler!);
        _hoverPressRoot = null;
        SizeChanged -= OnHoverPanelSizeChanged;
        _hoverOverlay = null;
    }

    private void OnHoverPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!HasHoverRenderer || ViewModel is not { IsHoverActionsEnabled: true, IsShowDanmaku: true }
            || e.Pointer.PointerDeviceType != PointerDeviceType.Mouse || e.IsGenerated)
        {
            return;
        }

        var point = e.GetCurrentPoint(RootGrid);
        var buttons = point.Properties;
        if (buttons.IsLeftButtonPressed || buttons.IsRightButtonPressed || buttons.IsMiddleButtonPressed
            || !IsHoverSurface(e.OriginalSource))
        {
            // Dragging, or the pointer is over a control: an open bar closes after its grace period.
            _hoverPointValid = false;
            _hoverCandidateId = null;
            return;
        }

        if (_hoverPointValid && point.Position.Equals(_hoverPoint)) return;
        _hoverPoint = point.Position;
        _hoverPointValid = true;
        _hoverMovedAt = Environment.TickCount64;
        StartHoverTracking();
    }

    private void OnHoverPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (_hoverId is not null)
        {
            for (var source = e.OriginalSource as DependencyObject; source is not null; source = VisualTreeHelper.GetParent(source))
                if (ReferenceEquals(source, HoverBar)) return;
        }

        // A press belongs to the player (pause, full screen, drag, context menu), so step aside.
        // The bar only returns after the pointer moves again, e.g. to pick a danmaku once paused.
        ResetHoverTracking();
    }

    private void OnHoverPointerExited(object sender, PointerRoutedEventArgs e)
    {
        _hoverPointValid = false;
        _hoverCandidateId = null;
    }

    private void OnHoverPanelSizeChanged(object sender, SizeChangedEventArgs e)
        => ResetHoverTracking();

    private void OnHoverBarPointerEntered(object sender, PointerRoutedEventArgs e)
        => _hoverPointerInBar = true;

    private void OnHoverBarPointerExited(object sender, PointerRoutedEventArgs e)
        => _hoverPointerInBar = false;

    private void OnHoverPopupClosed(object? sender, object e)
    {
        if (!HoverPopup.IsOpen && _hoverId is not null) ResetHoverTracking();
    }

    private void OnHoverBarSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_hoverId is not null && HoverPopup.IsOpen && !PlaceHoverPopup(e.NewSize))
            ResetHoverTracking();
    }

    private void StartHoverTracking()
    {
        if (_hoverTimer is null)
        {
            _hoverTimer = DispatcherQueue.CreateTimer();
            _hoverTimer.Interval = TimeSpan.FromMilliseconds(HoverTickMs);
            _hoverTimer.IsRepeating = true;
            _hoverTimer.Tick += OnHoverTimerTick;
        }

        if (!_hoverTimer.IsRunning) _hoverTimer.Start();
    }

    private void StopHoverTracking()
    {
        _hoverTimer?.Stop();
        _hoverCandidateId = null;
    }

    private void ResetHoverTracking()
    {
        _hoverPointValid = false;
        _hoverMovedAt = 0;
        StopHoverTracking();
        CloseHoverPopup();
    }

    private void CloseHoverPopup()
    {
        if (_hoverId is null) return;
        _hoverId = null;
        ++_hoverSession;
        _hoverCoordinates = null;
        _hoverPointerInBar = false;
        _hoverLeftAt = 0;
        if (HoverPopup.IsOpen) HoverPopup.IsOpen = false;
        ReleaseHoverItem();
    }

    private void OnHoverTimerTick(DispatcherQueueTimer sender, object args)
    {
        if (!CanHover())
        {
            ResetHoverTracking();
            return;
        }

        var now = Environment.TickCount64;
        if (_hoverId is not null)
        {
            if (IsHoverStale())
            {
                ResetHoverTracking();
            }
            else if (_hoverPointerInBar || IsPointerInHoverZone())
            {
                _hoverLeftAt = 0;
            }
            else if (_hoverLeftAt == 0)
            {
                _hoverLeftAt = now;
            }
            else if (now - _hoverLeftAt >= HoverLeaveGraceMs)
            {
                // Preserve a recent move over a different danmaku when this popup times out.
                CloseHoverPopup();
            }

            return;
        }

        // Only a pointer that moved recently can pick a danmaku. Danmaku rolling under a
        // resting pointer are ignored, so reading a video never pops the bar up by itself.
        var isFresh = now - _hoverMovedAt <= HoverPointerFreshMs;
        if (!_hoverPointValid || (!isFresh && _hoverCandidateId is null))
        {
            StopHoverTracking();
            return;
        }

        if (_hoverCandidateId is { } candidate && now - _hoverCandidateSince >= HoverDwellMs)
        {
            // Freeze only if the candidate is still the topmost hit, in the same renderer pass.
            _hoverCandidateId = null;
            if (TryFreezeHoverItem(candidate, out var frozen)) ShowHover(frozen);
            return;
        }

        // Items without an id (the user's own fresh danmaku) cannot be frozen or liked.
        if (!TryHitHoverItem(out var hit) || string.IsNullOrEmpty(hit.SourceId))
        {
            _hoverCandidateId = null;
            return;
        }

        if (hit.SourceId != _hoverCandidateId)
        {
            _hoverCandidateId = hit.SourceId;
            _hoverCandidateSince = now;
        }
    }

    private bool HasHoverRenderer => _danmakuMaster is not null || _compositionRenderer is not null;

    private bool TryHitHoverItem(out DanmakuHitInfo info)
    {
        info = default;
        if (_compositionRenderer is { } composition)
            return composition.TryHitTest(_hoverPoint.X, _hoverPoint.Y, out info);
        return _danmakuMaster?.TryHitTest(_hoverPoint.X, _hoverPoint.Y, out info) == true;
    }

    private bool TryFreezeHoverItem(string sourceId, out DanmakuHitInfo info)
    {
        info = default;
        if (_compositionRenderer is { } composition)
            return composition.TryFreezeItem(_hoverPoint.X, _hoverPoint.Y, sourceId, out info);
        return _danmakuMaster?.TryFreezeItem(_hoverPoint.X, _hoverPoint.Y, sourceId, out info) == true;
    }

    private void ReleaseHoverItem()
    {
        if (_compositionRenderer is { } composition) composition.ReleaseFrozenItem();
        else _danmakuMaster?.ReleaseFrozenItem();
    }

    private bool CanHover()
        => HasHoverRenderer
            && ViewModel is { IsHoverActionsEnabled: true }
            && _playerViewModel is
            {
                IsControlsVisible: true,
                IsWindowDeactivated: false, IsConnecting: false, IsPopupVisible: false,
                IsExtraPanelVisible: false, IsSubtitleSettingsVisible: false,
            }
            && CanShowDanmaku();

    // The renderer drops every item, including the frozen one, when the list is replaced,
    // the media changes or the position jumps.
    private bool IsHoverStale()
    {
        var progress = _lastProgress;
        var jumped = progress < _hoverProgress || progress - _hoverProgress > 5;
        _hoverProgress = progress;
        return jumped || _hoverRedrawVersion != _redrawVersion
            || _hoverGeneration != (_playerViewModel?.MediaGeneration ?? 0);
    }

    private bool IsPointerInHoverZone()
    {
        // Without a cursor reading, use the last pointer position seen on the overlay.
        var isInside = _hoverPointValid && _hoverBounds.Contains(_hoverPoint);
        try
        {
            // The cursor is polled because a pointer over the bar, or outside the window,
            // no longer raises move events on the overlay.
            if (_hoverCoordinates is { } converter && PInvoke.GetCursorPos(out var cursor))
            {
                var local = converter.ConvertScreenToLocal(new Windows.Graphics.PointInt32(cursor.X, cursor.Y));
                isInside = _hoverRootZone.Contains(local);
            }
        }
        catch (Exception)
        {
            // The island can go away between ticks; the next tick dismisses the bar.
            isInside = false;
        }

        return isInside;
    }

    private void ShowHover(DanmakuHitInfo frozen)
    {
        if (_playerViewModel is not { } player || XamlRoot is not { } root)
        {
            ReleaseHoverItem();
            return;
        }

        _hoverBounds = frozen.Bounds;
        _hoverAnchorX = Math.Clamp(_hoverPoint.X, _hoverBounds.Left, _hoverBounds.Right);
        _hoverId = frozen.SourceId;
        _hoverText = frozen.Text ?? string.Empty;
        _hoverLeftAt = 0;
        _hoverPointerInBar = false;
        _hoverRedrawVersion = _redrawVersion;
        _hoverGeneration = player.MediaGeneration;
        _hoverProgress = _lastProgress;
        _hoverLikes = null;
        _hoverLiked = false;
        _hoverLikeBusy = false;
        _hoverLikeVersion = 0;
        var session = ++_hoverSession;

        HoverLikeButton.Visibility = Visibility.Visible;
        HoverLikeButton.IsEnabled = false;
        HoverSignInHint.Visibility = Visibility.Collapsed;
        UpdateHoverLikeVisual();

        try
        {
            _hoverCoordinates = root.CoordinateConverter;
            HoverBar.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            if (!PlaceHoverPopup(HoverBar.DesiredSize))
            {
                ResetHoverTracking();
                return;
            }
            HoverPopup.IsOpen = true;
        }
        catch (Exception)
        {
            ResetHoverTracking();
            return;
        }

        _ = PrepareHoverLikeAsync(player, session, frozen.SourceId);
    }

    private bool PlaceHoverPopup(Size size)
    {
        if (XamlRoot is not { } root) return false;
        // RootGrid and the left/top-aligned Popup share an origin. Clamp in XamlRoot DIPs,
        // then subtract that origin to set Popup offsets, which are relative to its presenter.
        var toRoot = RootGrid.TransformToVisual(null);
        var origin = toRoot.TransformPoint(default);
        var extent = toRoot.TransformBounds(new Rect(0, 0, RootGrid.ActualWidth, RootGrid.ActualHeight));
        var rootSize = root.Size;
        var visible = (Left: Math.Max(0, extent.Left), Top: Math.Max(0, extent.Top),
            Right: Math.Min(rootSize.Width, extent.Right), Bottom: Math.Min(rootSize.Height, extent.Bottom));
        if (visible.Right <= visible.Left || visible.Bottom <= visible.Top) return false;

        var item = toRoot.TransformBounds(_hoverBounds);
        var anchor = toRoot.TransformPoint(new Point(_hoverAnchorX, _hoverBounds.Top));
        var (x, y) = DanmakuHoverPlacement.Place(anchor.X, (item.Top, item.Bottom), (size.Width, size.Height), visible);
        var left = x - origin.X;
        var top = y - origin.Y;
        if (HoverPopup.HorizontalOffset != left) HoverPopup.HorizontalOffset = left;
        if (HoverPopup.VerticalOffset != top) HoverPopup.VerticalOffset = top;

        // Include the strip between the frozen text and the bar on either side.
        _hoverRootZone = new Rect(item.Left - 8, item.Top - 8, item.Width + 16, item.Height + 16);
        return true;
    }

    private async Task PrepareHoverLikeAsync(PlayerViewModel player, int session, string id)
    {
        // An absent/uncached token can invoke synchronous credential storage.
        var (canLike, isSignedIn) = await Task.Run(() =>
        {
            var allowed = player.CanLikeDanmaku(out var signedIn);
            return (allowed, signedIn);
        });
        if (session != _hoverSession) return;
        HoverLikeButton.Visibility = canLike || !isSignedIn ? Visibility.Visible : Visibility.Collapsed;
        HoverLikeButton.IsEnabled = canLike;
        HoverSignInHint.Visibility = isSignedIn ? Visibility.Collapsed : Visibility.Visible;
        if (canLike) await LoadHoverLikeStateAsync(session, id);
    }

    private void OnHoverCopyClick(object sender, RoutedEventArgs e)
    {
        if (_hoverId is not { } id) return;
        // Merged duplicates are drawn with a count suffix; copy what was actually sent.
        var content = ViewModel?.GetCachedDanmakus().FirstOrDefault(item => item is not null && item.Id == id)?.Content;
        _playerViewModel?.CopyDanmakuText(string.IsNullOrEmpty(content) ? _hoverText : content);
        ResetHoverTracking();
    }

    private async void OnHoverLikeClick(object sender, RoutedEventArgs e)
    {
        if (_hoverLikeBusy || _hoverId is not { } id || _playerViewModel is not { } player) return;
        var session = _hoverSession;
        var previousLiked = _hoverLiked;
        var previousLikes = _hoverLikes;
        var isLike = !previousLiked;

        // Show the result at once; it is rolled back if the request fails.
        _hoverLikeBusy = true;
        ++_hoverLikeVersion;
        _hoverLiked = isLike;
        if (previousLikes is { } count) _hoverLikes = Math.Max(0, count + (isLike ? 1 : -1));
        UpdateHoverLikeVisual();

        var succeeded = await player.SetDanmakuLikeAsync(id, isLike);
        if (session != _hoverSession) return;
        _hoverLikeBusy = false;
        if (!succeeded)
        {
            _hoverLiked = previousLiked;
            _hoverLikes = previousLikes;
            UpdateHoverLikeVisual();
        }
        else if (_hoverLikes is null)
        {
            _ = LoadHoverLikeStateAsync(session, id);
        }
    }

    private async Task LoadHoverLikeStateAsync(int session, string id)
    {
        if (_playerViewModel is not { } player) return;
        var version = _hoverLikeVersion;
        // Start request preparation off the UI thread too; it accesses the cookie store.
        var state = await Task.Run(() => player.GetDanmakuLikeStateAsync(id));
        if (state is not { } value || session != _hoverSession || version != _hoverLikeVersion || _hoverLikeBusy) return;
        _hoverLikes = value.Likes;
        _hoverLiked = value.IsLiked;
        UpdateHoverLikeVisual();
    }

    private void UpdateHoverLikeVisual()
    {
        HoverLikeIcon.Visibility = _hoverLiked ? Visibility.Collapsed : Visibility.Visible;
        HoverLikedIcon.Visibility = _hoverLiked ? Visibility.Visible : Visibility.Collapsed;
        var hasCount = _hoverLikes is > 0;
        HoverLikeCount.Text = hasCount ? AppToolkit.FormatCount(_hoverLikes!.Value) : string.Empty;
        HoverLikeCount.Visibility = hasCount ? Visibility.Visible : Visibility.Collapsed;
        var name = ResourceToolkit.GetLocalizedString(_hoverLiked ? StringNames.DanmakuUnlike : StringNames.Like);
        AutomationProperties.SetName(HoverLikeButton, name);
    }

    // Same rule as the player's interactive surface: the event must come from the bare
    // video area, not from a button, slider or any other control laid over it.
    private static bool IsHoverSurface(object source)
    {
        for (var current = source as DependencyObject; current is not null; current = VisualTreeHelper.GetParent(current))
        {
            if (current is PlayerInteractivePanel) return true;
            if (current is Control or Microsoft.UI.Xaml.Documents.Hyperlink) return false;
        }

        return false;
    }
}
