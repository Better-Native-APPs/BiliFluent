// Copyright (c) BiliFluent. All rights reserved.

using BiliCopilot.UI.Resolvers;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using System.Runtime.InteropServices;

namespace BiliCopilot.UI.ViewModels.Core;

public sealed partial class PlayerViewModel
{
    private readonly object _adaptiveCapsSync = new();
    private AppWindow? _adaptiveCapWindow;
    private DisplayAreaWatcher? _adaptiveDisplayWatcher;
    private DispatcherQueueTimer? _adaptiveDisplayDebounce;
    private (int Width, int Height) _adaptiveDisplayPixels;
    private AdaptiveQualityCap? _adaptiveLoggedCap;

    partial void ConfigureAdaptiveCaps(IAdaptiveQualityResolver resolver)
    {
        if (Window is not { IsClosed: false, IsDisposed: false } host || IsPlaybackClosing) return;
        SuspendAdaptiveCaps();
        _adaptiveCapWindow = host.GetWindow();
        RefreshAdaptiveDisplayPixels();
        _adaptiveDisplayDebounce = queue.CreateTimer();
        _adaptiveDisplayDebounce.Interval = AdaptiveQualityThresholds.DisplayChangeDebounce;
        _adaptiveDisplayDebounce.IsRepeating = false;
        _adaptiveDisplayDebounce.Tick += OnAdaptiveDisplayDebounced;
        _adaptiveCapWindow.Changed += OnAdaptiveCapWindowChanged;
        _adaptiveDisplayWatcher = DisplayArea.CreateWatcher();
        _adaptiveDisplayWatcher.Added += OnAdaptiveDisplayChanged;
        _adaptiveDisplayWatcher.Updated += OnAdaptiveDisplayChanged;
        _adaptiveDisplayWatcher.Removed += OnAdaptiveDisplayChanged;
        _adaptiveDisplayWatcher.Start();
        resolver.AutomaticCapProvider = ReadAutomaticCap;
    }

    partial void ResetAdaptiveCaps()
    {
        lock (_adaptiveCapsSync) _adaptiveLoggedCap = null;
    }

    partial void SuspendAdaptiveCaps()
    {
        if (_adaptiveDisplayDebounce is { } timer)
        {
            timer.Stop();
            timer.Tick -= OnAdaptiveDisplayDebounced;
            _adaptiveDisplayDebounce = null;
        }
        if (_adaptiveDisplayWatcher is { } watcher)
        {
            watcher.Added -= OnAdaptiveDisplayChanged;
            watcher.Updated -= OnAdaptiveDisplayChanged;
            watcher.Removed -= OnAdaptiveDisplayChanged;
            watcher.Stop();
            _adaptiveDisplayWatcher = null;
        }
        if (_adaptiveCapWindow is { } window) window.Changed -= OnAdaptiveCapWindowChanged;
        _adaptiveCapWindow = null;
    }

    private AdaptiveQualityCap ReadAutomaticCap(IReadOnlyList<AdaptiveQualityCandidate> candidates, double speed, bool loading)
    {
        // Source resolution may continue off-thread. Only UI events read the native display.
        lock (_adaptiveCapsSync)
        {
            var display = AdaptiveQualityDisplayCap.Calculate(_adaptiveDisplayPixels.Width, _adaptiveDisplayPixels.Height, candidates);
            var maximumRate = _adaptiveQuality.DeviceMaximumPixelRate;
            var device = new AdaptiveQualityDeviceCap(maximumRate, speed, maximumRate > 0
                ? candidates.Where(candidate => candidate.IsEligible && candidate.PixelRate > 0 && candidate.PixelRate * speed < maximumRate)
                    .OrderByDescending(candidate => candidate.PixelRate).ThenByDescending(candidate => candidate.Quality).FirstOrDefault()?.Quality : null);
            var cap = new AdaptiveQualityCap(display, device);
            if (loading || _adaptiveLoggedCap != cap)
            {
                AdaptiveQualityDiagnostics.LogCap(logger, cap);
                _adaptiveLoggedCap = cap;
            }
            return cap;
        }
    }

    private void OnAdaptiveCapWindowChanged(AppWindow sender, AppWindowChangedEventArgs args)
    {
        _adaptiveWindowMinimized = sender.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized };
        if (args.DidPositionChange || args.DidSizeChange || args.DidPresenterChange) ScheduleAdaptiveDisplayRefresh();
    }

    private void OnAdaptiveDisplayChanged(DisplayAreaWatcher sender, DisplayArea args) => ScheduleAdaptiveDisplayRefresh();

    private void ScheduleAdaptiveDisplayRefresh()
    {
        if (IsPlaybackClosing || _adaptiveDisplayDebounce is not { } timer) return;
        timer.Stop();
        timer.Start();
    }

    private void OnAdaptiveDisplayDebounced(DispatcherQueueTimer sender, object args)
    {
        if (!IsPlaybackClosing) RefreshAdaptiveDisplayPixels();
    }

    private void RefreshAdaptiveDisplayPixels()
    {
        _adaptiveWindowMinimized = _adaptiveCapWindow?.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized };
        var pixels = (Width: 0, Height: 0);
        try
        {
            if (_adaptiveCapWindow is { } window && DisplayArea.GetFromWindowId(window.Id, DisplayAreaFallback.Nearest) is { } display)
                pixels = (display.OuterBounds.Width, display.OuterBounds.Height);
        }
        catch (COMException)
        {
            // A removed display or an unavailable window has no display limit.
        }
        lock (_adaptiveCapsSync) _adaptiveDisplayPixels = pixels;
    }
}
