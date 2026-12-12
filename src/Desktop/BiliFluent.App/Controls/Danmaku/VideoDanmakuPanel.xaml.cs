// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.Controls.Core;
using BiliCopilot.UI.Models.Constants;
using BiliCopilot.UI.Toolkits;
using BiliCopilot.UI.ViewModels.Core;
using Microsoft.Extensions.Logging;
using Microsoft.Graphics.Canvas.UI;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml.Media;
using Richasy.BiliKernel.Models;
using Richasy.Danmaku.Enums;
using Richasy.Danmaku.Legacy;
using Richasy.Danmaku.Models;
using Richasy.MpvKernel.Core.Enums;
using Richasy.MpvKernel.Player;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;

namespace BiliCopilot.UI.Controls.Danmaku;

/// <summary>
/// 视频弹幕面板.
/// </summary>
public sealed partial class VideoDanmakuPanel : DanmakuControlBase
{
    private const int DefaultRollingDensity = 2; // Package density level 2 limits rolling danmaku to 20.
    private int _lastProgress;
    private int _redrawVersion;
    private bool _redrawPending;
    private bool _hasDanmakuList;
    private bool _isRendererRunning;
    private DanmakuFrostMaster? _danmakuMaster;
    private Win2DPositionThrottle _win2DPositionThrottle;
    private CompositionDanmakuEngine? _compositionRenderer;
    private MpvAssDanmakuRenderer? _mpvRenderer;
    private DanmakuRendererType _rendererType;
    private (int Peak10s, bool HasAdvanced) _rendererMetrics;
    private CanvasAnimatedControl? _canvas;
    private CancellationTokenSource? _redrawCancellation;
    private DispatcherQueueTimer? _redrawTimer;
    private DanmakuRenderViewModel? _subscribedViewModel;
    private PlayerViewModel? _playerViewModel;
    private MpvPlayer? _observedPlayer;
    private AppWindow? _appWindow;
    private XamlRoot? _observedRoot;
    private int _displayRefreshRate;
    private bool _isWin2DSoftwareAdapter;
    private bool _rendererNeedsSeek;
    private bool _positionObservedDuringSeek;
    private DanmakuPlaybackState _playbackState = new();
    private int _playbackHostVersion;

    public VideoDanmakuPanel() => InitializeComponent();

    /// <inheritdoc/>
    protected override void OnControlLoaded()
    {
        DanmakuFilterSettings.Store.Changed += OnFilterChanged;
        DanmakuFilterSettings.BlockLevelChanged += OnFilterChanged;
        if (ViewModel is null)
        {
            return;
        }

        SubscribeViewModel(ViewModel);
        AttachPlaybackHost();
        SizeChanged += OnPanelSizeChanged;
        ReloadRenderer();
        ResetDanmakuStyle();
        Redraw();
    }

    private void ReloadRenderer()
    {
        if (ViewModel is not { } vm) return;
        var type = DanmakuAutoRendererPolicy.ResolveEffectiveRenderer(vm.Renderer, _rendererMetrics);
        if (type != _rendererType)
        {
            ResetHoverTracking();
            PauseRendering();
            CloseWin2DRenderer();
            _compositionRenderer?.Close();
            _compositionRenderer = null;
            if (_mpvRenderer is not null) _ = _mpvRenderer.DisposeAsync().AsTask();
            _mpvRenderer = null;
        }

        _rendererType = type;
        vm.ActiveDanmakuRenderer = type;
        if (type == DanmakuRendererType.Win2D && _danmakuMaster == null)
        {
            _isWin2DSoftwareAdapter = false;
            _displayRefreshRate = GetDisplayRefreshRate();
            _danmakuMaster = new DanmakuFrostMaster(RootGrid, GetWin2DRefreshRate(_displayRefreshRate, _isWin2DSoftwareAdapter));
            _canvas = RootGrid.Children.OfType<CanvasAnimatedControl>().FirstOrDefault();
            if (_canvas is not null) _canvas.CreateResources += OnWin2DCreateResources;
        }
        else if (type == DanmakuRendererType.Composition && _compositionRenderer is null)
        {
            _compositionRenderer = new CompositionDanmakuEngine(RootGrid, this.Get<ILogger<VideoDanmakuPanel>>());
        }
        else if (type == DanmakuRendererType.Mpv && _mpvRenderer is null)
        {
            _mpvRenderer = _playerViewModel?.CreateMpvDanmakuRenderer();
        }
    }

    /// <inheritdoc/>
    protected override void OnControlUnloaded()
    {
        DanmakuFilterSettings.Store.Changed -= OnFilterChanged;
        DanmakuFilterSettings.BlockLevelChanged -= OnFilterChanged;
        SubscribeViewModel(null);
        SizeChanged -= OnPanelSizeChanged;
        CancelRedraw();
        if (_redrawTimer is not null)
        {
            _redrawTimer.Tick -= OnRedrawTimerTick;
            _redrawTimer = null;
        }

        DetachPlaybackHost();
        CloseWin2DRenderer();
        _compositionRenderer?.Close();
        _compositionRenderer = null;
        if (_mpvRenderer is not null) _ = _mpvRenderer.DisposeAsync().AsTask();
        _mpvRenderer = null;
        _hasDanmakuList = false;
        _rendererMetrics = default;
        _isRendererRunning = false;
        RootGrid.Children.Clear();
    }

    /// <inheritdoc/>
    protected override void OnViewModelChanged(DanmakuRenderViewModel? oldValue, DanmakuRenderViewModel? newValue)
    {
        CancelRedraw();
        _hasDanmakuList = false;
        _rendererMetrics = default;
        _redrawPending = false;
        ClearWin2D();
        _compositionRenderer?.Clear();
        _mpvRenderer?.Clear();
        PauseRendering();
        SubscribeViewModel(IsLoaded ? newValue : null);
        if (newValue is null)
        {
            return;
        }

        // 延迟执行样式重置,避免在 Layout 期间触发重入.
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            if (IsLoaded && ViewModel == newValue)
            {
                AttachPlaybackHost();
                ReloadRenderer();
                ResetDanmakuStyle();
                Redraw();
            }
        });
    }

    private void SubscribeViewModel(DanmakuRenderViewModel? viewModel)
    {
        if (ReferenceEquals(_subscribedViewModel, viewModel)) return;
        if (_subscribedViewModel is not null)
        {
            _subscribedViewModel.RequestClearDanmaku -= OnRequestClearDanmaku;
            _subscribedViewModel.ProgressChanged -= OnProgressChanged;
            _subscribedViewModel.PauseDanmaku -= OnPauseDanmaku;
            _subscribedViewModel.ResumeDanmaku -= OnResumeDanmaku;
            _subscribedViewModel.RequestResetStyle -= OnRequestResetStyle;
            _subscribedViewModel.ExtraSpeedChanged -= OnExtraSpeedChanged;
            _subscribedViewModel.RequestRedrawDanmaku -= OnRedrawDanmaku;
            _subscribedViewModel.RequestAddSingleDanmaku -= OnRequestAddSingleDanmaku;
            _subscribedViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        }

        _subscribedViewModel = viewModel;
        if (viewModel is null) return;
        _lastProgress = viewModel.Position;
        viewModel.RequestClearDanmaku += OnRequestClearDanmaku;
        viewModel.ProgressChanged += OnProgressChanged;
        viewModel.PauseDanmaku += OnPauseDanmaku;
        viewModel.ResumeDanmaku += OnResumeDanmaku;
        viewModel.RequestResetStyle += OnRequestResetStyle;
        viewModel.ExtraSpeedChanged += OnExtraSpeedChanged;
        viewModel.RequestRedrawDanmaku += OnRedrawDanmaku;
        viewModel.RequestAddSingleDanmaku += OnRequestAddSingleDanmaku;
        viewModel.PropertyChanged += OnViewModelPropertyChanged;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (MarshalToUi(() => OnViewModelPropertyChanged(sender, e))) return;
        if (!ReferenceEquals(sender, _subscribedViewModel)) return;
        if (e.PropertyName == nameof(ViewModel.Renderer))
        {
            // 在 UI 线程上异步执行渲染器切换,避免重入问题
            DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
            {
                if (!IsLoaded || ViewModel is null)
                {
                    return;
                }

                CancelRedraw();
                _hasDanmakuList = false;
                PauseRendering();
                ReloadRenderer();
                ResetDanmakuStyle();
                Redraw();
            });
        }
        else if (e.PropertyName == nameof(DanmakuRenderViewModel.IsShowDanmaku))
        {
            if (!ViewModel.IsShowDanmaku)
            {
                CancelRedraw();
                _redrawPending = true;
            }
            else if (_redrawPending)
            {
                Redraw();
            }

            UpdateRendererPlaybackState();
        }
        else if (e.PropertyName == nameof(DanmakuRenderViewModel.IsPaused))
        {
            UpdateRendererPlaybackState();
        }
        else if (e.PropertyName is nameof(DanmakuRenderViewModel.IsDanmakuLimit)
            or nameof(DanmakuRenderViewModel.DanmakuOpacity) or nameof(DanmakuRenderViewModel.DanmakuFontSize)
            or nameof(DanmakuRenderViewModel.DanmakuArea) or nameof(DanmakuRenderViewModel.DanmakuSpeed)
            or nameof(DanmakuRenderViewModel.DanmakuFontFamily) or nameof(DanmakuRenderViewModel.IsDanmakuBold)
            or nameof(DanmakuRenderViewModel.OutlineSize) or nameof(DanmakuRenderViewModel.IsRollingEnabled)
            or nameof(DanmakuRenderViewModel.IsTopEnabled) or nameof(DanmakuRenderViewModel.IsBottomEnabled)
            or nameof(DanmakuRenderViewModel.IsAdvancedEnabled))
        {
            ResetDanmakuStyle();
        }
    }

    private void OnRequestAddSingleDanmaku(object? sender, string e)
    {
        if (MarshalToUi(() => OnRequestAddSingleDanmaku(sender, e))) return;
        if (!ReferenceEquals(sender, _subscribedViewModel)) return;
        var location = SettingsToolkit.ReadLocalSetting(Models.Constants.SettingNames.DanmakuLocation, DanmakuLocation.Scroll);
        var color = AppToolkit.HexToColor(SettingsToolkit.ReadLocalSetting(Models.Constants.SettingNames.DanmakuColor, Microsoft.UI.Colors.White.ToString()));
        var isStandardSize = SettingsToolkit.ReadLocalSetting(Models.Constants.SettingNames.IsDanmakuStandardSize, true);
        var model = new DanmakuItem
        {
            StartMs = CurrentPositionMs(),
            Mode = (DanmakuMode)((int)location),
            TextColor = color,
            BaseFontSize = isStandardSize ? 20 : 24,
            Text = e,
            HasOutline = true,
            HasBorder = true
        };

        _danmakuMaster?.AddRealtimeDanmaku(model, true);
        _compositionRenderer?.AddRealtimeDanmaku(model, true);
        if (_mpvRenderer is not null)
        {
            var position = _observedPlayer?.Position ?? _lastProgress;
            _mpvRenderer.AddRealtime(ToMpvItem(model) with { Start = Math.Max(0, position) + 0.3 });
        }
        _hasDanmakuList = true;
        UpdateRendererPlaybackState();
    }

    private void OnRequestClearDanmaku(object? sender, EventArgs e)
    {
        if (MarshalToUi(() => OnRequestClearDanmaku(sender, e))) return;
        if (!ReferenceEquals(sender, _subscribedViewModel)) return;
        CancelRedraw();
        _redrawPending = false;
        _hasDanmakuList = false;
        _rendererMetrics = default;
        _lastProgress = 0;

        ClearWin2D();
        _compositionRenderer?.Clear();
        _mpvRenderer?.Clear();
        PauseRendering();
    }

    private void OnRequestResetStyle(object? sender, EventArgs e)
    {
        if (MarshalToUi(() => OnRequestResetStyle(sender, e))) return;
        if (ReferenceEquals(sender, _subscribedViewModel)) ResetDanmakuStyle();
    }

    private void OnExtraSpeedChanged(object? sender, EventArgs e)
    {
        if (MarshalToUi(() => OnExtraSpeedChanged(sender, e))) return;
        if (ReferenceEquals(sender, _subscribedViewModel)) ResetSpeed();
    }

    private void OnProgressChanged(object? sender, int e)
    {
        if (MarshalToUi(() => OnProgressChanged(sender, e))) return;
        if (!ReferenceEquals(sender, _subscribedViewModel)) return;
        _lastProgress = e;
        if (_isRendererRunning && _observedPlayer is null)
        {
            var ms = CurrentPositionMs();
            UpdateWin2DTime(ms);
            _compositionRenderer?.UpdateTime(ms);
        }
    }

    private void OnResumeDanmaku(object? sender, EventArgs e)
    {
        if (MarshalToUi(() => OnResumeDanmaku(sender, e))) return;
        if (ReferenceEquals(sender, _subscribedViewModel)) UpdateRendererPlaybackState();
    }

    private void OnPauseDanmaku(object? sender, EventArgs e)
    {
        if (MarshalToUi(() => OnPauseDanmaku(sender, e))) return;
        // MPV is authoritative when attached: delayed VM fan-out must not
        // pause a renderer after the observed player has already resumed.
        if (ReferenceEquals(sender, _subscribedViewModel)) UpdateRendererPlaybackState();
    }

    private void OnRedrawDanmaku(object? sender, EventArgs e)
    {
        if (MarshalToUi(() => OnRedrawDanmaku(sender, e))) return;
        if (ReferenceEquals(sender, _subscribedViewModel)) Redraw();
    }

    private void OnFilterChanged(object? sender, EventArgs e)
    {
        if (!DispatcherQueue.HasThreadAccess)
        {
            DispatcherQueue.TryEnqueue(() => OnFilterChanged(sender, e));
            return;
        }

        if (!IsLoaded || ViewModel is null) return;
        // Drop on-screen items and pending work from the old policy, but keep the raw
        // ViewModel data and playback position so removed rules can restore candidates.
        var position = _lastProgress;
        OnRequestClearDanmaku(this, EventArgs.Empty);
        _lastProgress = position;
        Redraw(immediately: true);
    }

    private void ResetDanmakuStyle()
    {
        if (ViewModel is null)
        {
            return;
        }

        if (_danmakuMaster != null)
        {
            _danmakuMaster.SetRollingDensity(ViewModel.IsDanmakuLimit ? DefaultRollingDensity : -1);
            _danmakuMaster.SetAutoControlDensity(ViewModel.IsDanmakuLimit);
            _danmakuMaster.SetOpacity(ViewModel.DanmakuOpacity);
            _danmakuMaster.SetBorderColor(Colors.Gray);
            _danmakuMaster.SetRollingAreaRatio(Convert.ToInt32(ViewModel.DanmakuArea * 10));
            _danmakuMaster.SetDanmakuFontSizeOffset(ViewModel.DanmakuFontSize);
            _danmakuMaster.SetFontFamilyName(ViewModel.DanmakuFontFamily);
            _danmakuMaster.SetIsTextBold(ViewModel.IsDanmakuBold);
            _danmakuMaster.SetDanmakuEnabledType(ViewModel.IsRollingEnabled, ViewModel.IsTopEnabled, ViewModel.IsBottomEnabled);
            _danmakuMaster.SetOutlineSize(ViewModel.OutlineSize);
            _danmakuMaster.SetAdvancedEnabled(ViewModel.IsAdvancedEnabled);
        }
        if (_compositionRenderer is { } composition)
        {
            composition.SetRollingDensity(ViewModel.IsDanmakuLimit ? DefaultRollingDensity : -1);
            composition.SetAutoControlDensity(ViewModel.IsDanmakuLimit);
            composition.SetOpacity(ViewModel.DanmakuOpacity);
            composition.SetRollingAreaRatio(Convert.ToInt32(ViewModel.DanmakuArea * 10));
            composition.SetDanmakuFontSizeOffset(ViewModel.DanmakuFontSize);
            composition.SetFontFamilyName(ViewModel.DanmakuFontFamily);
            composition.SetIsTextBold(ViewModel.IsDanmakuBold);
            composition.SetDanmakuEnabledType(ViewModel.IsRollingEnabled, ViewModel.IsTopEnabled, ViewModel.IsBottomEnabled);
            composition.SetOutlineSize(ViewModel.OutlineSize);
        }

        ResetSpeed();
        UpdateMpvStyle();
        UpdateRendererPlaybackState();
    }

    private void UpdateMpvStyle(int delay = 300)
    {
        if (_mpvRenderer is null || ViewModel is not { } vm) return;
        _mpvRenderer.SetStyle(new MpvAssDanmakuStyle(vm.DanmakuFontFamily ?? DanmakuRenderViewModel.DefaultDanmakuFontFamily, vm.DanmakuFontSize,
            vm.IsDanmakuBold, vm.DanmakuOpacity, vm.OutlineSize, vm.DanmakuArea, vm.DanmakuSpeed,
            vm.IsRollingEnabled, vm.IsTopEnabled, vm.IsBottomEnabled, vm.IsDanmakuLimit, ActualWidth, ActualHeight,
            XamlRoot?.RasterizationScale ?? 1) { Advanced = vm.IsAdvancedEnabled }, delay);
    }

    private static MpvAssDanmakuItem ToMpvItem(DanmakuItem item)
        => new(item.StartMs / 1000d, (int)item.Mode, item.BaseFontSize, item.Text,
            ((uint)item.TextColor.R << 16) | ((uint)item.TextColor.G << 8) | item.TextColor.B)
        {
            StartX = item.StartX,
            StartY = item.StartY,
            EndX = item.EndX,
            EndY = item.EndY,
            // Like Win2D's initializer, classify each axis independently; 0 and 1 are relative.
            IsStartXRelative = item.StartX is >= 0 and <= 1,
            IsStartYRelative = item.StartY is >= 0 and <= 1,
            IsEndXRelative = item.EndX is >= 0 and <= 1,
            IsEndYRelative = item.EndY is >= 0 and <= 1,
            StartAlpha = item.StartAlpha,
            EndAlpha = item.EndAlpha,
            DurationMs = item.DurationMs,
            TranslationDurationMs = item.TranslationDurationMs,
            TranslationDelayMs = item.TranslationDelayMs,
            RotateZ = item.RotateZ,
            RotateY = item.RotateY,
            HasOutline = item.HasOutline,
            KeepDefinedFontSize = item.KeepDefinedFontSize,
            FontFamily = item.FontFamilyName,
        };

    private void OnPanelSizeChanged(object sender, SizeChangedEventArgs e)
    {
        _compositionRenderer?.UpdateViewport();
        UpdateMpvStyle(500);
    }

    private void ResetSpeed()
    {
        if (ViewModel is not { } viewModel) return;
        var rate = DanmakuPlaybackState.NormalizeRate(_observedPlayer?.PlaybackRate ?? viewModel.ExtraSpeed);
        _danmakuMaster?.SetRollingSpeed(viewModel.DanmakuSpeed * 5 * rate);
        _compositionRenderer?.SetRollingSpeed(viewModel.DanmakuSpeed, rate);
    }

    private void Redraw(bool immediately = false)
    {
        CancelRedraw();
        _mpvRenderer?.Invalidate();
        _redrawPending = true;
        if (!CanShowDanmaku()) return;
        if (_redrawTimer is null)
        {
            _redrawTimer = DispatcherQueue.CreateTimer();
            _redrawTimer.IsRepeating = false;
            _redrawTimer.Tick += OnRedrawTimerTick;
        }

        _redrawTimer.Interval = TimeSpan.FromMilliseconds(immediately ? 1 : _rendererType == DanmakuRendererType.Mpv ? 800 : 150);
        _redrawTimer.Start();
    }

    private async void OnRedrawTimerTick(DispatcherQueueTimer sender, object args)
    {
        sender.Stop();
        var viewModel = ViewModel;
        if (!CanShowDanmaku() || viewModel is null) return;
        var version = _redrawVersion;
        using var cancellation = new CancellationTokenSource();
        var token = cancellation.Token;
        _redrawCancellation = cancellation;
        try
        {
            // Snapshot the UI-owned pool; parsing, duplicate merging and sorting create only data objects.
            var diagnostics = PlaybackStutterDiagnostics.IsEnabled;
            var snapshotStarted = diagnostics ? Stopwatch.GetTimestamp() : 0;
            var snapshot = viewModel.GetCachedDanmakus().ToArray();
            if (diagnostics && PlaybackStutterDiagnostics.IsSlow(snapshotStarted, out var snapshotMs))
            {
                PlaybackStutterDiagnostics.ReportSlow("DanmakuRedrawSnapshot", snapshotMs,
                    string.Create(CultureInfo.InvariantCulture, $"items={snapshot.Length} renderer={PlaybackStutterDiagnostics.RendererName(_rendererType)}"));
            }

            var configured = viewModel.Renderer;
            var filter = DanmakuFilterSettings.Store.Policy;
            var blockLevel = DanmakuFilterSettings.BlockLevel;
            var parsed = await Task.Run(() =>
            {
                var items = BilibiliDanmakuParser.GetDanmakuList(snapshot, true, filter, blockLevel, token);
                var metrics = DanmakuAutoRendererPolicy.Measure(items);
                var assItems = configured == DanmakuRendererType.Mpv ? items.Select(ToMpvItem).ToArray() : null;
                return (Danmakus: items, AssItems: assItems, Metrics: metrics);
            }, token);
            var danmakus = parsed.Danmakus;
            token.ThrowIfCancellationRequested();
            DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
            {
                if (version != _redrawVersion || ViewModel != viewModel || viewModel.Renderer != configured || !CanShowDanmaku()) return;

                var commitDiagnostics = PlaybackStutterDiagnostics.IsEnabled;
                var commitStarted = commitDiagnostics ? Stopwatch.GetTimestamp() : 0;
                _rendererMetrics = parsed.Metrics;
                ReloadRenderer();
                var logger = this.Get<ILogger<VideoDanmakuPanel>>();
                if (logger.IsEnabled(LogLevel.Information))
                    LogRendererResolution(logger, configured, _rendererType, danmakus.Count, parsed.Metrics.Peak10s, parsed.Metrics.HasAdvanced);
                _danmakuMaster?.SetDanmakuList(danmakus);
                _compositionRenderer?.SetDanmakuList(danmakus);
                if (parsed.AssItems is { } assItems) _mpvRenderer?.SetItems(assItems);
                _hasDanmakuList = danmakus.Count > 0;
                _redrawPending = false;
                var position = CurrentPositionMs();
                SeekWin2D(position);
                _compositionRenderer?.Seek(position);

                ResetDanmakuStyle();
                UpdateRendererPlaybackState(force: true);
                if (commitDiagnostics && PlaybackStutterDiagnostics.IsSlow(commitStarted, out var commitMs))
                {
                    PlaybackStutterDiagnostics.ReportSlow("DanmakuRedrawCommit", commitMs,
                        string.Create(CultureInfo.InvariantCulture, $"items={danmakus.Count} renderer={PlaybackStutterDiagnostics.RendererName(_rendererType)}"));
                }
            });
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            this.Get<ILogger<VideoDanmakuPanel>>().LogError(ex, "Failed to redraw danmaku.");
        }
        finally
        {
            if (ReferenceEquals(_redrawCancellation, cancellation)) _redrawCancellation = null;
        }
    }

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Danmaku | renderer configured={Configured} effective={Effective} items={Items} peak10s={Peak10s} has-advanced={HasAdvanced}")]
    private static partial void LogRendererResolution(ILogger logger, DanmakuRendererType configured,
        DanmakuRendererType effective, int items, int peak10s, bool hasAdvanced);

    private void CancelRedraw()
    {
        _redrawVersion++;
        _redrawTimer?.Stop();
        _redrawCancellation?.Cancel();
    }

    private void AttachPlaybackHost()
    {
        var previousHost = _playerViewModel;
        DetachPlaybackHost();
        for (var parent = VisualTreeHelper.GetParent(this); parent is not null; parent = VisualTreeHelper.GetParent(parent))
        {
            if (parent is PlayerOverlay overlay)
            {
                _playerViewModel = overlay.ViewModel;
                break;
            }
        }

        _observedPlayer = _playerViewModel?.Player;
        if (_playerViewModel is not null)
        {
            _playerViewModel.PropertyChanged += OnPlayerViewModelPropertyChanged;
            _playerViewModel.MpvDanmakuHostReady += OnMpvDanmakuHostReady;
        }
        if (_observedPlayer is not null)
        {
            _observedPlayer.PropertyChanged += OnObservedPlayerPropertyChanged;
            _observedPlayer.Client.PauseChanged += OnObservedNativePauseChanged;
        }
        ResetSpeed();
        _appWindow = _playerViewModel?.Window?.GetWindow();
        if (_appWindow is null && XamlRoot?.ContentIslandEnvironment is { } environment)
            _appWindow = AppWindow.GetFromWindowId(environment.AppWindowId);
        if (_appWindow is not null) _appWindow.Changed += OnAppWindowChanged;
        _observedRoot = XamlRoot;
        if (_observedRoot is not null) _observedRoot.Changed += OnXamlRootChanged;
        if (_mpvRenderer is not null && !ReferenceEquals(previousHost, _playerViewModel))
        {
            _ = _mpvRenderer.DisposeAsync().AsTask();
            _mpvRenderer = null;
        }

        AttachHover();
        UpdateDisplayRefreshRate();
    }

    private void DetachPlaybackHost()
    {
        Interlocked.Increment(ref _playbackHostVersion);
        DetachHover();
        if (_observedPlayer is not null)
        {
            _observedPlayer.PropertyChanged -= OnObservedPlayerPropertyChanged;
            _observedPlayer.Client.PauseChanged -= OnObservedNativePauseChanged;
        }
        if (_playerViewModel is not null)
        {
            _playerViewModel.PropertyChanged -= OnPlayerViewModelPropertyChanged;
            _playerViewModel.MpvDanmakuHostReady -= OnMpvDanmakuHostReady;
        }
        if (_appWindow is not null) _appWindow.Changed -= OnAppWindowChanged;
        if (_observedRoot is not null) _observedRoot.Changed -= OnXamlRootChanged;
        _observedPlayer = null;
        _appWindow = null;
        _observedRoot = null;
        _playerViewModel = null;
        _playbackState = new();
        _win2DPositionThrottle.Reset();
        _rendererNeedsSeek = false;
        _positionObservedDuringSeek = false;
    }

    private void OnObservedNativePauseChanged(object? sender, bool paused)
    {
        var version = Volatile.Read(ref _playbackHostVersion);
        // The native event precedes the async snapshots used to derive PlaybackState.
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!IsLoaded || version != _playbackHostVersion || !ReferenceEquals(sender, _observedPlayer?.Client)) return;
            _playbackState.ObserveNativePause(paused);
            ResetHoverTracking();
            UpdateRendererPlaybackState();
        });
    }

    private void OnObservedPlayerPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        var property = e.PropertyName;
        if (property is not (nameof(MpvPlayer.Position) or nameof(MpvPlayer.PlaybackState)
            or nameof(MpvPlayer.IsPlaybackInitialized) or nameof(MpvPlayer.PlaybackRate))) return;
        // Capture the seek signal before dispatch; the player may already be
        // Playing when this UI callback executes. Never mutate engine/panel state here.
        var seeking = property == nameof(MpvPlayer.PlaybackState)
            && sender is MpvPlayer { PlaybackState: MpvPlayerState.Seeking };
        var version = Volatile.Read(ref _playbackHostVersion);
        void Synchronize()
        {
            if (!IsLoaded || version != _playbackHostVersion || _observedPlayer is not { } player
                || !ReferenceEquals(sender, player)) return;
            if (property is nameof(MpvPlayer.PlaybackRate) or nameof(MpvPlayer.IsPlaybackInitialized)) ResetSpeed();
            if (property == nameof(MpvPlayer.PlaybackRate)) return;

            var state = player.PlaybackState;
            if (property == nameof(MpvPlayer.Position))
            {
                if (!player.IsPlaybackInitialized) return;
                var position = CurrentPositionMs();
                if (state == MpvPlayerState.Seeking)
                {
                    _rendererNeedsSeek = true;
                    _positionObservedDuringSeek = true;
                    return;
                }
                if (_rendererNeedsSeek) SeekRenderersAfterPlaybackJump();
                if (_mpvRenderer is not null) return;
                _playbackState.ObservePosition(position, state);
                if (!_isRendererRunning && _hasDanmakuList && _playbackState.ShouldRun(state))
                    UpdateRendererPlaybackState(force: true);
                else if (_isRendererRunning)
                {
                    UpdateWin2DTime(position);
                    _compositionRenderer?.UpdateTime(position);
                }
                return;
            }

            _playbackState.ResetPosition();
            ResetHoverTracking();
            if (seeking) _rendererNeedsSeek = true;
            if (state is MpvPlayerState.Idle or MpvPlayerState.End)
                _rendererNeedsSeek = _positionObservedDuringSeek = false;
            else if (_rendererNeedsSeek && state != MpvPlayerState.Seeking && _positionObservedDuringSeek)
                SeekRenderersAfterPlaybackJump();
            if (player.IsPlaybackInitialized && _playerViewModel?.IsConnecting == false)
                _mpvRenderer?.NotifyReady(refreshGeometry: property == nameof(MpvPlayer.IsPlaybackInitialized));
            UpdateRendererPlaybackState();
        }
        if (DispatcherQueue.HasThreadAccess) Synchronize();
        else DispatcherQueue.TryEnqueue(Synchronize);
    }

    private void OnPlayerViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(PlayerViewModel.Player) or nameof(PlayerViewModel.IsDanmakuEnabled)
            or nameof(PlayerViewModel.IsConnecting) or nameof(PlayerViewModel.MediaGeneration))) return;
        if (e.PropertyName == nameof(PlayerViewModel.MediaGeneration))
        {
            if (MarshalToUi(() => OnPlayerViewModelPropertyChanged(sender, e))) return;
            if (!IsLoaded || !ReferenceEquals(sender, _playerViewModel)) return;
            // A reused player need not emit another unpause for the next media.
            // Ignore any pause callback already queued for the previous generation.
            Interlocked.Increment(ref _playbackHostVersion);
            _playbackState.ResetMedia();
            _win2DPositionThrottle.Reset();
            _rendererNeedsSeek = _positionObservedDuringSeek = false;
            ResetHoverTracking();
        }

        DispatcherQueue.TryEnqueue(() =>
        {
            if (!IsLoaded || !ReferenceEquals(sender, _playerViewModel)) return;
            if (e.PropertyName == nameof(PlayerViewModel.Player))
            {
                if (_mpvRenderer is not null) _ = _mpvRenderer.DisposeAsync().AsTask();
                _mpvRenderer = null;
                AttachPlaybackHost();
            }
            if (_rendererType == DanmakuRendererType.Mpv && _mpvRenderer is null)
            {
                ReloadRenderer();
                UpdateMpvStyle();
                Redraw();
            }

            if (_observedPlayer?.IsPlaybackInitialized == true && _playerViewModel?.IsConnecting == false)
                _mpvRenderer?.NotifyReady(refreshGeometry: e.PropertyName == nameof(PlayerViewModel.IsConnecting));

            OnHostVisibilityChanged();
        });
    }

    private void OnMpvDanmakuHostReady(object? sender, EventArgs args)
    {
        if (MarshalToUi(() => OnMpvDanmakuHostReady(sender, args))) return;
        if (!IsLoaded || !ReferenceEquals(sender, _playerViewModel)
            || _rendererType != DanmakuRendererType.Mpv || _mpvRenderer is not null) return;
        ReloadRenderer();
        ResetDanmakuStyle();
        Redraw();
    }

    private void OnAppWindowChanged(AppWindow sender, AppWindowChangedEventArgs args)
    {
        if (MarshalToUi(() => OnAppWindowChanged(sender, args))) return;
        if (args.DidPositionChange || args.DidSizeChange || args.DidPresenterChange)
            UpdateDisplayRefreshRate();
        OnHostVisibilityChanged();
    }

    private void OnXamlRootChanged(XamlRoot sender, XamlRootChangedEventArgs args)
    {
        if (MarshalToUi(() => OnXamlRootChanged(sender, args))) return;
        UpdateDisplayRefreshRate();
        _compositionRenderer?.UpdateViewport();
        OnHostVisibilityChanged();
    }

    private int GetDisplayRefreshRate()
    {
        var windowId = _appWindow?.Id ?? XamlRoot?.ContentIslandEnvironment?.AppWindowId;
        var hwnd = windowId is { } id ? Win32Interop.GetWindowFromWindowId(id) : 0;
        return DisplayRefreshRateHelper.GetRefreshRate(hwnd);
    }

    private void CloseWin2DRenderer()
    {
        _win2DPositionThrottle.Reset();
        if (_canvas is not null)
        {
            _canvas.CreateResources -= OnWin2DCreateResources;
            RootGrid.Children.Remove(_canvas);
        }
        _danmakuMaster?.Close();
        _danmakuMaster = null;
        _canvas = null;
    }

    private void OnWin2DCreateResources(CanvasAnimatedControl sender, CanvasCreateResourcesEventArgs args)
    {
        _isWin2DSoftwareAdapter = DxgiRenderAdapterQuery.IsWin2DSoftwareAdapter(sender.Device);
        _danmakuMaster?.SetRefreshRate(GetWin2DRefreshRate(_displayRefreshRate, _isWin2DSoftwareAdapter), _isWin2DSoftwareAdapter);
    }

    internal static int GetWin2DRefreshRate(int displayHz, bool isSoftware)
    {
        var hz = Math.Clamp(displayHz, 24, 480);
        return isSoftware ? Math.Min(hz, 60) : hz;
    }

    private void UpdateDisplayRefreshRate()
    {
        if (_danmakuMaster is null) return;
        var hz = GetDisplayRefreshRate();
        if (hz == _displayRefreshRate) return;
        _danmakuMaster.SetRefreshRate(GetWin2DRefreshRate(hz, _isWin2DSoftwareAdapter), _isWin2DSoftwareAdapter);
        _displayRefreshRate = hz;
    }

    private void OnHostVisibilityChanged()
    {
        if (!CanShowDanmaku())
        {
            CancelRedraw();
            if (!_hasDanmakuList) _redrawPending = true;
        }
        else if (_redrawPending) Redraw();
        // Package renderers resize themselves; ASS geometry is rebuilt without reparsing the pool.
        UpdateMpvStyle(500);
        UpdateRendererPlaybackState();
    }

    private bool CanShowDanmaku()
        => IsLoaded && ViewModel is { IsShowDanmaku: true } && Visibility == Visibility.Visible
            && (_playerViewModel is null || (_playerViewModel.IsDanmakuEnabled && !_playerViewModel.IsPlaybackClosing))
            && XamlRoot?.IsHostVisible == true
            && (_appWindow is null || (_appWindow.IsVisible
                && _appWindow.Presenter is not OverlappedPresenter { State: OverlappedPresenterState.Minimized }));

    private void UpdateRendererPlaybackState(bool force = false)
    {
        var canShow = CanShowDanmaku();
        if (_mpvRenderer is not null)
        {
            _mpvRenderer.SetVisible(canShow);
            return;
        }

        _danmakuMaster?.SetVisible(canShow);
        _compositionRenderer?.SetVisible(canShow);
        if (!canShow && (_hoverId is not null || _hoverPointValid)) ResetHoverTracking();
        // IsPlaying can represent the UI's resume intent while mpv is still paused
        // for audio recovery. Only authoritative state or a moving clock can start us.
        var isPlaying = _observedPlayer is { } player
            ? player.IsPlaybackInitialized && _playerViewModel?.IsConnecting != true
                && !_rendererNeedsSeek && _playbackState.ShouldRun(player.PlaybackState)
            : ViewModel?.IsPaused == false;
        var shouldRun = canShow && _hasDanmakuList && isPlaying;
        if (shouldRun == _isRendererRunning && (!force || !shouldRun)) return;
        if (!shouldRun)
        {
            PauseRendering();
            return;
        }

        var position = CurrentPositionMs();
        if (!_isRendererRunning) ResetHoverTracking();
        _danmakuMaster?.Resume();
        UpdateWin2DTime(position);
        _compositionRenderer?.UpdateTime(position);
        _compositionRenderer?.Resume();
        _isRendererRunning = true;
    }

    private void PauseRendering()
    {
        var wasRunning = _isRendererRunning;
        _isRendererRunning = false;
        _win2DPositionThrottle.ResetInterval();
        _danmakuMaster?.Pause();
        _compositionRenderer?.Pause();
        if (wasRunning || !_hasDanmakuList) ResetHoverTracking();
    }

    private void SeekRenderersAfterPlaybackJump()
    {
        ResetHoverTracking();
        var position = CurrentPositionMs();
        _compositionRenderer?.Seek(position);
        SeekWin2D(position);
        _rendererNeedsSeek = _positionObservedDuringSeek = false;
    }

    private void UpdateWin2DTime(uint position)
    {
        if (_danmakuMaster is { } master && _win2DPositionThrottle.TryAdvance(position, Stopwatch.GetTimestamp()))
            master.UpdateTime(position);
    }

    private void SeekWin2D(uint position)
    {
        _win2DPositionThrottle.Reset();
        _danmakuMaster?.Seek(position);
    }

    private void ClearWin2D()
    {
        _win2DPositionThrottle.Reset();
        _danmakuMaster?.Clear();
    }

    private bool MarshalToUi(Action action)
    {
        if (DispatcherQueue.HasThreadAccess) return false;
        var version = Volatile.Read(ref _playbackHostVersion);
        DispatcherQueue.TryEnqueue(() =>
        {
            if (IsLoaded && version == _playbackHostVersion) action();
        });
        return true;
    }

    private uint CurrentPositionMs() => ToPositionMs(_observedPlayer?.Position ?? _lastProgress);

    private static uint ToPositionMs(double seconds)
        => double.IsFinite(seconds) ? (uint)Math.Clamp(seconds * 1000, 0, uint.MaxValue) : 0;
}
