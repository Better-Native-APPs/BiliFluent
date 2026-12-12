// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.Controls.Core;
using BiliCopilot.UI.Diagnostics;
using BiliCopilot.UI.Features.Playback;
using BiliCopilot.UI.Forms;
using BiliCopilot.UI.Hosting;
using BiliCopilot.UI.Models;
using BiliCopilot.UI.Models.Constants;
using BiliCopilot.UI.Platform.Settings;
using BiliCopilot.UI.Resolvers;
using BiliCopilot.UI.Toolkits;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Richasy.BiliKernel.Models.Media;
using Richasy.WinUIKernel.Share.ViewModels;
using WinUIEx;

namespace BiliCopilot.UI.ViewModels.Core;

/// <summary>
/// 播放器视图模型.
/// </summary>
public sealed partial class PlayerViewModel(DispatcherQueue queue, ILogger<PlayerViewModel> logger,
    IAppSettingsService appSettings, AdaptiveDeviceMemoryCoordinator deviceMemory,
    IVideoConnectorFactory videoConnectorFactory) : ViewModelBase, IAsyncDisposable
{
    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
        => await CloseAsync();

    private async Task DisposeCoreAsync()
    {
        StopWatchingWindowsSession();
        if (HasOwnedLiveResources || IsLiveMedia)
        {
            await DisposeLiveCoreAsync();
            return;
        }
        if (Window is MainPlayerHost host) await host.PrepareForCloseAsync();
        await DrainPlayerWorkAsync();
        // Decide cancellation failure before any native/host teardown, registry release or CTS disposal.
        if (_closeCancellationErrors.Count > 0)
            throw new AggregateException("Player cancellation failed; ownership retained.", _closeCancellationErrors);

        await AwaitSponsorApplicationCleanupAsync();
        await DisposeMpvDanmakuAsync();

        if (_playerOverlay is not null)
        {
            _playerOverlay.KeyDown -= OnPlayerKeyDown;
            _playerOverlay.RemoveHandler(UIElement.KeyUpEvent, new Microsoft.UI.Xaml.Input.KeyEventHandler(OnPlayerKeyUp));
            _playerOverlay.LostFocus -= OnPlayerInputLostFocus;
            _playerOverlay = null;
        }

        Window?.SetActiveAction(null);
        RequestHideNextTip?.Invoke(this, EventArgs.Empty);
        Danmaku.ClearAll();
        ClearCommandDanmakuMedia();
        ReleaseSystemMediaTransportControls(_smtc);
        _nativeMp?.Dispose();
        _nativeMp = null;

        if (_tripleTimer != null)
        {
            _tripleTimer.Tick -= OnTripleTimerTick;
            _tripleTimer.Stop();
            _tripleTimer = null;
        }

        if (Connector != null)
        {
            Connector.PlaylistInitialized -= OnConnectorPlaylistInitialized;
            Connector.NewMediaRequest -= OnConnectorNewMediaRequest;
            Connector.RequestOpenExtraPanel -= OnRequestOpenExtraPanel;
            Connector.PropertiesUpdated -= OnConnectorPropertiesUpdated;
        }

        if (Client?.IsDisposed == false)
        {
            Client.ErrorOccurred -= OnClientErrorOccurred;
            Client.CacheStateChanged -= OnClientCacheStateChanged;
            Client.ReachFileLoaded -= OnChapterFileLoaded;
        }

        if (Player is not null)
        {
            Player.PropertyChanged -= OnPlayerPropertyChanged;
            Player.RelayUpstreamFailed -= OnRelayUpstreamFailed;
            if (CanUsePlaybackHistory && _historyResolver is not null && Player.Duration > 0)
            {
                // Shutdown resets these properties before MpvPlayer can save the final progress.
                var position = Player.Position;
                var duration = Player.Duration;
                var state = Player.PlaybackState;
                try
                {
                    await _historyResolver.SaveHistoryAsync(position, duration, state, isExiting: true);
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "保存播放器退出进度失败");
                }
            }

            await MpvShutdownHelper.QuitCoreAsync(Player.Client, logger, TimeSpan.FromSeconds(3));
            await Player.DisposeAsync();
        }
        else if (Client?.IsDisposed == false)
        {
            // MpvPlayer owns Client whenever it exists. Only partial initialization owns it here.
            await MpvShutdownHelper.QuitCoreAsync(Client, logger, TimeSpan.FromSeconds(3));
            await Client.DisposeAsync();
        }

        if (!IsEmbedded && Window is not null)
        {
            var app = this.Get<AppViewModel>();
            var hideMain = SettingsToolkit.ReadLocalSetting(SettingNames.HideMainWindowOnPlay, true);
            if ((hideMain && !UseIntegrationOperation) ||
                (app.Players.Count <= 1 && !app.IsMainWindowVisible() && !app.IsClosed && !(hideMain && UseIntegrationOperation)))
                ShowMainWindow();
        }

        if (Window?.IsDisposed == false)
        {
            Window.SizeChanged -= OnWindowSizeChanged;
            Window.CloseRequested -= OnHostCloseRequested;
            Window.PresentationChanged -= OnHostPresentationChanged;
            if (_pointerSource is not null) _pointerSource.PointerReleased -= OnWindowPointerReleased;
            await Window.DisposeAsync();
        }

        ErrorTelemetryContext.ClearActivePlayback();
        this.Get<AppViewModel>().ReleasePlayer(this);
        _mediaCancellation?.Dispose();
        foreach (var retired in _retiredMediaCancellations) retired.Dispose();
        _retiredMediaCancellations.Clear();
        _lifetime.Dispose();
        if (!IsEmbedded && UseIntegrationOperation && _independentInitializationCompleted
            && this.Get<AppViewModel>().Windows.OfType<MainWindow>().FirstOrDefault() is not null)
        {
            App.TraceExitReason("independent-player-integration-close");
            _ = App.Current.RequestExitAsync();
        }
    }

    private async Task DrainPlayerWorkAsync()
    {
        Exception? inputError = null;
        try { await DrainInputAndSponsorAsync(seal: false); }
        catch (Exception ex) { inputError = ex; }
        // A failed input restoration or cancellation callback cannot make live work disappear.
        while (_ownedWork.Count > 0)
        {
            try { await Task.WhenAll(_ownedWork.ToArray()); }
            catch (Exception ex) { logger.LogWarning(ex, "Owned player operation ended while closing."); }
            _ownedWork.RemoveWhere(task => task.IsCompleted);
        }

        await DrainTransportCommandsAsync();
        if (inputError is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(inputError).Throw();
        // OwnWork may have included an initialization/replay that was already running at close.
        await DrainInputAndSponsorAsync(seal: true);
    }

    private async Task InitializeMediaAsync(MediaSnapshot snapshot)
    {
        CheckMediaAdmission();
        ResetInteractiveVideo();
        ResetNetworkFailover();
        await SuspendPlaybackDiagnosticsAsync();
        await SuspendNetworkMonitorAsync();
        CheckMediaAdmission();
        var previousHistoryResolver = CanUsePlaybackHistory ? _historyResolver : null;
        _snapshot = snapshot;
        ErrorTelemetryContext.RecordAction(snapshot.Type switch
        {
            BiliMediaType.Video => "play:video",
            BiliMediaType.Pgc => "play:pgc",
            BiliMediaType.Live => "play:live",
            _ => "play:media",
        });
        SyncTelemetryPlaybackContext();
        NotifyMediaCapabilitiesChanged();
        NotifyLivePropertiesChanged();
        ResetCommandDanmakuMedia();
        ErrorMessage = default;
        CacheSpeedText = default;
        ShowPlayerWindow();
        IsSourceSelectable = false;
        HasMultipleAudioLanguages = false;
        HasMultipleAudioQualities = false;
        IsDanmakuEnabled = false;
        IsDanmakuLoading = false;
        IsStatsOverlayShown = false;
        IsEnd = false;
        _isTlsFailed = false;
        _prevPosition = 0;
        IsSubtitleEmpty = true;
        _isDanmakuInitialized = false;
        IsNextTipShownInThisMedia = false;
        if (!CanNavigatePlaylist)
        {
            IsPrevButtonEnabled = false;
            IsNextButtonEnabled = false;
            IsVideoNavigationAvailable = false;
        }
        if (!CanSeek)
        {
            PositionText = null;
            DurationText = null;
            IsBottomProgressBarVisible = false;
        }
        if (!CanSelectOnDemandQuality)
        {
            Sources.Clear();
            SelectedSource = null;
        }
        Danmaku.ClearAll();
        ResetChapters();
        ResetHighEnergy();
        IsChapterVisible = SettingsToolkit.ReadLocalSetting(SettingNames.IsChapterVisible, true);
        UseIntegrationOperation = !IsEmbedded && SettingsToolkit.ReadLocalSetting(SettingNames.HideMainWindowOnPlay, true)
            && SettingsToolkit.ReadLocalSetting(SettingNames.UseIntegrationWhenSinglePlayWindow, true);
        BackwardTip = string.Format(ResourceToolkit.GetLocalizedString(StringNames.BackwardTemplate), SettingsToolkit.ReadLocalSetting(SettingNames.StepBackwardSecond, 10d));
        ForwardTip = string.Format(ResourceToolkit.GetLocalizedString(StringNames.ForwardTemplate), SettingsToolkit.ReadLocalSetting(SettingNames.StepForwardSecond, 30d));
        RequestHideNextTip?.Invoke(this, EventArgs.Empty);
        if (IsLiveMedia)
        {
            await InitializeLiveMediaAsync(previousHistoryResolver);
            return;
        }
        if (HasOwnedLiveResources)
        {
            await LeaveLiveMediaAsync();
            CheckMediaAdmission();
        }
        if (Client != null)
        {
            await Client.PauseAsync();
            CheckMediaAdmission();

            await Client.StopAsync();
        }

        CheckMediaAdmission();

        await InitializeInternalAsync();
        CheckMediaAdmission();

        if (Connector != null)
        {
            System.Diagnostics.Debug.WriteLine($"Player initialized with connector: {Connector.GetType().Name}");
            await Connector.InitializeAsync(_snapshot, default, _activeMediaToken);
            CheckMediaAdmission();
            if (Connector is VideoConnectorViewModel { IsInteractionVideo: true } interactiveVideo)
            {
                await InitializeInteractiveVideoAsync(interactiveVideo);
                CheckMediaAdmission();
            }
            InitializeCommandDanmaku();
            InitializeVideoChapters();
            InitializeVideoHighEnergy();
        }

        Title = Connector switch
        {
            VideoConnectorViewModel videoVM => videoVM.Title,
            PgcConnectorViewModel pgcVM => pgcVM.Title,
            _ => string.Empty
        };

        // TODO: 创建源处理器
        switch (_snapshot.Type)
        {
            case BiliMediaType.Video:
                {
                    var resolver = this.Get<VideoMediaSourceResolver>();
                    var connector = Connector as VideoConnectorViewModel;
                    resolver.Initialize(_snapshot, connector._part);
                    _sourceResolver = resolver;
                }
                break;
            case BiliMediaType.Pgc:
                {
                    var resolver = this.Get<PgcMediaSourceResolver>();
                    var connector = Connector as PgcConnectorViewModel;
                    resolver.Initialize(_snapshot, connector._episode);
                    _sourceResolver = resolver;
                }
                break;
            case BiliMediaType.Live:
                _sourceResolver = null;
                break;
            default:
                _sourceResolver = null;
                break;
        }

        if (OnDemandResolver is { } onDemandResolver)
        {
            onDemandResolver.SetInitializationCancellation(_activeMediaToken);
            onDemandResolver.WindowHandle = Window!.RenderHwnd;
        }
        StartNetworkMonitor();

        if (previousHistoryResolver != null && Player != null)
        {
            await previousHistoryResolver.SaveHistoryAsync(Player.Position, Player.Duration, Richasy.MpvKernel.Core.Enums.MpvPlayerState.End, true);
            CheckMediaAdmission();
        }

        // TODO: 创建历史记录处理器
        _historyResolver = null;
        switch (_snapshot.Type)
        {
            case BiliMediaType.Video:
                {
                    var resolver = this.Get<VideoMediaHistoryResolver>();
                    var connector = Connector as VideoConnectorViewModel;
                    resolver.Initialize(connector._view, connector._part, _snapshot, startFromBeginning: _interactiveGraph is not null);
                    _historyResolver = resolver;
                }
                break;
            case BiliMediaType.Pgc:
                {
                    var resolver = this.Get<PgcMediaHistoryResolver>();
                    var connector = Connector as PgcConnectorViewModel;
                    resolver.Initialize(connector._view, connector._episode, _snapshot);
                    _historyResolver = resolver;
                }
                break;
            case BiliMediaType.Live:
                break;
            default:
                break;
        }

        CheckMediaAdmission();

        if (Player is null)
        {
            // Video and PGC sources carry the addresses of their streams and are read through the
            // loopback relay of the player; a source without them plays directly.
            Player = new Richasy.MpvKernel.Player.MpvPlayer(Client!, _sourceResolver, _historyResolver, logger: logger)
            {
                RelayOptions = CreateRelayOptions(),
            };
            Player.PropertyChanged += OnPlayerPropertyChanged;
            Player.RelayUpstreamFailed += OnRelayUpstreamFailed;
            Client!.ReachFileLoaded += OnChapterFileLoaded;
        }
        else
        {
            Player.UpdateResolvers(_sourceResolver, _historyResolver);
            Player.RelayOptions = CreateRelayOptions();
        }

        CheckMediaAdmission();
        CheckHostReady();
        WatchAutomaticAudio();
        if (CanSelectOnDemandQuality && OnDemandResolver is IAdaptiveQualityResolver adaptive)
        {
            adaptive.WillRelayNextLoad = Player.WillRelayNextOnDemandLoad;
            ConfigureAdaptiveCaps(adaptive);
        }
        try
        {
            await ResolvePlaybackAccessAsync();
        }
        catch (Exception ex) when (IsInteractiveVideo && !_activeMediaToken.IsCancellationRequested && !IsPlaybackClosing)
        {
            ReportInteractionFailure(ex);
            ErrorMessage = ex.InnerException is PlaybackRestrictionException
                ? ex.Message : ResourceToolkit.GetLocalizedString(StringNames.MpvErrorNotingToPlay);
            CheckBlackBackgroundVisible();
            return;
        }
        CheckMediaAdmission();
        await Player.InitializeAsync();

        CheckMediaAdmission();

        await ResetPlayerPresenterModeAsync();
        CheckMediaAdmission();

        CheckFullScreen();
        CheckCompactOverlay();
        if (CanSeek) ProgressChanged?.Invoke(this, 0);
        await LoadSourcesAsync();
        CheckMediaAdmission();
        SyncTelemetryPlaybackContext();

        LoadAudioSelections();

        await LoadSubtitlesAsync();
    }

    private async Task ResolvePlaybackAccessAsync()
    {
        // Ask the resolver before mpv translates a source exception to a generic native error.
        // Both calls share the same cached playurl result with the real load.
        try
        {
            if (_sourceResolver is VideoMediaSourceResolver video)
                await video.LoadMediaInfoAsync();
            else if (_sourceResolver is PgcMediaSourceResolver pgc)
                await pgc.LoadMediaInfoAsync();
        }
        catch (PlaybackRestrictionException ex)
        {
            var key = ex.Restriction switch
            {
                PlaybackRestriction.CreatorSupport => StringNames.PlaybackRequiresCreatorSupport,
                PlaybackRestriction.Purchase => StringNames.PlaybackRequiresPurchase,
                _ => StringNames.PlaybackRequiresVip,
            };
            throw new InvalidOperationException(ResourceToolkit.GetLocalizedString(key), ex);
        }
    }

    partial void ConfigureAdaptiveCaps(IAdaptiveQualityResolver resolver);

    public void UpdateTheme(ElementTheme theme)
        => Window?.SetTheme(theme);

    [System.Diagnostics.CodeAnalysis.MemberNotNull(nameof(Window))]
    private void CheckHostReady()
    {
        if (!_hostReady || Window is null || Window.IsClosed || Window.IsDisposed || Window.RenderHwnd == IntPtr.Zero)
            throw new InvalidOperationException("The owned player host must be ready before media initialization.");
    }

    private void ShowPlayerWindow()
    {
        CheckHostReady();
        if (IsEmbedded)
        {
            BindHost();
            return;
        }

        var hideMainWindowOnPlay = SettingsToolkit.ReadLocalSetting(SettingNames.HideMainWindowOnPlay, true);

        if (!Window.GetWindow().IsVisible)
        {
            Window!.Show(Player == null && !hideMainWindowOnPlay);
        }

        var isFirstLoad = !_independentWindowShown;
        BindHost();

        if (hideMainWindowOnPlay && isFirstLoad)
        {
            var mainWnd = this.Get<Core.AppViewModel>().Windows.First(p => p is MainWindow);
            if (mainWnd.AppWindow.IsVisible)
            {
                var scaleFactor = HwndExtensions.GetDpiForWindow(mainWnd.GetWindowHandle()) / 96d;
                var windowLeft = SettingsToolkit.ReadLocalSetting(SettingNames.MainWindowPositionLeft, 0);
                var windowTop = SettingsToolkit.ReadLocalSetting(SettingNames.MainWindowPositionTop, 0);
                var windowWidth = SettingsToolkit.ReadLocalSetting(SettingNames.MainWindowWidth, 1120d);
                var windowHeight = SettingsToolkit.ReadLocalSetting(SettingNames.MainWindowHeight, 740d);
                if (windowLeft != 0 || windowTop != 0)
                {
                    Window.GetWindow().MoveAndResize(new Windows.Graphics.RectInt32(windowLeft, windowTop, Convert.ToInt32(windowWidth * scaleFactor), Convert.ToInt32(windowHeight * scaleFactor)));
                }
                if (SettingsToolkit.ReadLocalSetting(SettingNames.IsMainWindowMaximized, false))
                {
                    (Window.GetWindow().Presenter as OverlappedPresenter)?.Maximize();
                }

                mainWnd.Hide();
            }
        }

        if (isFirstLoad)
        {
            var defaultPresenter = SettingsToolkit.ReadLocalSetting(SettingNames.PlayerPresenterMode, PlayerPresenterMode.Default);
            if (defaultPresenter == PlayerPresenterMode.FullScreen)
            {
                Window.EnterFullScreen();
            }
            else if (defaultPresenter == PlayerPresenterMode.CompactOverlay)
            {
                Window.EnterCompactOverlay();
            }
        }

        IsVerticalScreen = Window!.GetWindow().Presenter.Kind is Microsoft.UI.Windowing.AppWindowPresenterKind.FullScreen or Microsoft.UI.Windowing.AppWindowPresenterKind.CompactOverlay
            ? Window.GetWindow().Size.Height > Window.GetWindow().Size.Width
            : Window.GetWindow().Size.Height >= Window.GetWindow().Size.Width;
        CheckBlackBackgroundVisible();
        _independentWindowShown = true;
    }

    private bool _independentWindowShown;
    private InputPointerSource? _pointerSource;

    private void BindHost()
    {
        if (_uiElementSetted) return;
        WatchWindowsSession(Window!.OwnerHwnd);
        Window!.SetActiveAction(OnPlayerWindowActiveChanged);
        Window.SizeChanged += OnWindowSizeChanged;
        Window.CloseRequested += OnHostCloseRequested;
        Window.PresentationChanged += OnHostPresentationChanged;
        var overlay = new PlayerOverlay { ViewModel = this, IsTabStop = true };
        _playerOverlay = overlay;
        BindSponsorApplication(overlay);
        overlay.KeyDown += OnPlayerKeyDown;
        overlay.AddHandler(UIElement.KeyUpEvent, new Microsoft.UI.Xaml.Input.KeyEventHandler(OnPlayerKeyUp), true);
        overlay.LostFocus += OnPlayerInputLostFocus;
        Window.SetUIElement(overlay);
        if (Window.XamlRoot?.ContentIsland is { } island)
        {
            _pointerSource = InputPointerSource.GetForIsland(island);
            _pointerSource.PointerReleased += OnWindowPointerReleased;
        }
        Window.SetTheme(SettingsToolkit.ReadLocalSetting(SettingNames.AppTheme, ElementTheme.Default));
        Window.ResetFocus();
        _uiElementSetted = true;
        OnHostPresentationChanged(Window, EventArgs.Empty);
    }

    private void CheckBottomProgressBarVisible()
        => IsBottomProgressBarVisible = CanSeek && !IsControlsVisible && SettingsToolkit.ReadLocalSetting(SettingNames.IsBottomProgressBarVisible, true);

    partial void OnIsControlsVisibleChanged(bool value)
        => Window?.SetCaptionButtonVisibility(value);

    partial void OnIsControlsVisibleChanged(bool oldValue, bool newValue)
    {
        IsTopMost = Window?.IsTopMost() ?? false;
        CheckBottomProgressBarVisible();
    }

    partial void OnIsSubtitleEnabledChanged(bool value)
    {
        ToggleSubtitleEnabledCommand.Execute(value);
    }
}
