// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.Controls.Danmaku;
using BiliCopilot.UI.Diagnostics;
using BiliCopilot.UI.Forms;
using BiliCopilot.UI.Hosting;
using BiliCopilot.UI.Models;
using BiliCopilot.UI.Models.Constants;
using BiliCopilot.UI.Resolvers;
using BiliCopilot.UI.Toolkits;
using BiliCopilot.UI.ViewModels.Items;
using Humanizer;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Richasy.BiliKernel.Bili.Media;
using Richasy.BiliKernel.Models.Media;
using Richasy.MpvKernel;
using Richasy.MpvKernel.Core;
using Richasy.MpvKernel.Core.Enums;
using Richasy.MpvKernel.Core.Models;
using Richasy.WinUIKernel.Share.Base;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace BiliCopilot.UI.ViewModels.Core;

/// <summary>
/// 播放器视图模型.
/// </summary>
public sealed partial class PlayerViewModel
{
    private static readonly PropertyChangedEventArgs _positionChangedEventArgs = new(nameof(Player.Position));
    private static readonly TimeSpan _sponsorPositionObservationInterval = TimeSpan.FromMilliseconds(150);
    private bool _clientConfigured;
    private int _positionUpdateQueued;
    private object? _pendingPositionSender;
    private long _pendingPositionMediaVersion;
    private int _forceSponsorPositionObservation = 1;
    private long _lastSponsorPositionObservation;
    private long _lastPositionFanOut;
    private double _lastObservedPosition;
    private double? _pendingFanOutPosition;
    private long _lastCacheSpeedTextUpdate;
    private bool _playNextWithoutTip;
    private bool _isHardwareDecodeChecked;
    private long _positionTextSecond = -1;
    private int _chapterFlagsCount = -1;
    private double _chapterFlagsPosition = double.NaN;
    private double _chapterFlagsLowerBound = double.NegativeInfinity;
    private double _chapterFlagsUpperBound = double.PositiveInfinity;

    /// <summary>
    /// 初始化播放器.
    /// </summary>
    /// <returns><see cref="Task"/>.</returns>
    private async Task InitializeInternalAsync()
    {
        _playNextWithoutTip = SettingsToolkit.ReadLocalSetting(SettingNames.PlayNextWithoutTip, false);
        _isHardwareDecodeChecked = false;
        _positionTextSecond = -1;
        _chapterFlagsCount = -1;
        _lastSponsorPositionObservation = 0;
        _lastPositionFanOut = 0;
        _lastObservedPosition = 0;
        _pendingFanOutPosition = null;
        _lastCacheSpeedTextUpdate = 0;
        Volatile.Write(ref _forceSponsorPositionObservation, 1);
        if (Connector is not null && !(_snapshot.Type == BiliMediaType.Video && Connector is VideoConnectorViewModel)
            && !(_snapshot.Type == BiliMediaType.Pgc && Connector is PgcConnectorViewModel)
            && !(_snapshot.Type == BiliMediaType.Live && Connector is LiveConnectorViewModel live && ReferenceEquals(live.Room, _liveRoom)))
        {
            Connector.InvalidateRequests();
            Connector.PlaylistInitialized -= OnConnectorPlaylistInitialized;
            Connector.NewMediaRequest -= OnConnectorNewMediaRequest;
            Connector.RequestOpenExtraPanel -= OnRequestOpenExtraPanel;
            Connector.PropertiesUpdated -= OnConnectorPropertiesUpdated;
            Connector = null;
        }
        if (Connector is null)
        {
            Connector = _snapshot.Type switch
            {
                BiliMediaType.Video => videoConnectorFactory.Create(this),
                BiliMediaType.Pgc => new PgcConnectorViewModel(this),
                BiliMediaType.Live => new LiveConnectorViewModel(_liveRoom!, () => IsLiveMedia && !IsConnecting && !_liveMediaPending && !IsPlaybackClosing && !IsLiveReleaseBlocked),
                _ => default,
            };

            if (Connector != null)
            {
                Connector.PlaylistInitialized += OnConnectorPlaylistInitialized;
                Connector.NewMediaRequest += OnConnectorNewMediaRequest;
                Connector.RequestOpenExtraPanel += OnRequestOpenExtraPanel;
                Connector.PropertiesUpdated += OnConnectorPropertiesUpdated;
            }
        }

        Subtitles.Clear();
        IsSubtitleEmpty = true;

        if (Client is not null && !_clientConfigured && Player is null)
        {
            Client.ErrorOccurred -= OnClientErrorOccurred;
            Client.CacheStateChanged -= OnClientCacheStateChanged;
            await MpvShutdownHelper.QuitCoreAsync(Client, logger, TimeSpan.FromSeconds(3));
            await Client.DisposeAsync();
            Client = null;
            ReleaseSystemMediaTransportControls(_smtc);
            _nativeMp?.Dispose();
            _nativeMp = null;
            _smtc = null;
            CheckMediaAdmission();
        }

        if (Client?.IsDisposed != false)
        {
            InitializeSystemMediaTransportControls();
            var gpuNames = await Task.Run(AppToolkit.GetGpuNames);
            CheckMediaAdmission();
            HasNvidiaGpu = gpuNames.Any(p => p.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase));
            var mpvPath = SettingsToolkit.ReadLocalSetting(SettingNames.CustomLibmpvPath, string.Empty);
            if (string.IsNullOrEmpty(mpvPath) || !File.Exists(mpvPath))
            {
                var architecture = RuntimeInformation.ProcessArchitecture;
                var identifier = architecture == Architecture.Arm64 ? "arm64" : "x64";
                mpvPath = Path.Combine(Package.Current.InstalledPath, "Assets", "libmpv", identifier, "libmpv-2.dll");
            }

            var configPath = string.Empty;
            var decodeType = IsLiveMedia ? PreferDecodeType.Auto
                : DecodeOverride ?? SettingsToolkit.ReadLocalSetting(SettingNames.PreferDecode, PreferDecodeType.Auto);
            if (decodeType == PreferDecodeType.Custom)
            {
                configPath = await AppToolkit.EnsureMpvConfigExistAsync();
                CheckMediaAdmission();
            }

            var hasCustomConfig = !string.IsNullOrEmpty(configPath);
            var d3d11AdapterSetting = SettingsToolkit.ReadLocalSetting(SettingNames.D3D11AdapterName, "Auto");
            var vulkanDeviceSetting = SettingsToolkit.ReadLocalSetting(SettingNames.VulkanDeviceName, "Auto");
            var preferredAdapterName = MpvGpuAdapterPolicy.SelectPreferredAdapterName(
                decodeType, hasCustomConfig, d3d11AdapterSetting, vulkanDeviceSetting);
            var adapterSelection = await DxgiRenderAdapterQuery.TryQueryAdapterAsync(preferredAdapterName);
            CheckMediaAdmission();
            var gpuAdapterPlan = MpvGpuAdapterPolicy.Resolve(
                decodeType, hasCustomConfig, d3d11AdapterSetting, vulkanDeviceSetting, adapterSelection);
            var adapter = adapterSelection.Adapter;

            var options = new MpvInitializeOptions
            {
                UseConfig = false,
                LoadScripts = true,
                DisableCurl = !IsLiveMedia && SettingsToolkit.ReadLocalSetting(SettingNames.PlaybackStutterDiagnosticsEnabled, false)
                    && SettingsToolkit.ReadLocalSetting(SettingNames.DisableMpvCurlForDiagnostics, false),
                UseDisplayResample = !IsLiveMedia && SettingsToolkit.ReadLocalSetting(SettingNames.PlaybackStutterDiagnosticsEnabled, false)
                    && SettingsToolkit.ReadLocalSetting(SettingNames.UseDisplaySyncForDiagnostics, false),
                D3D11Adapter = gpuAdapterPlan.EffectiveD3D11Adapter,
                VulkanDevice = gpuAdapterPlan.EffectiveVulkanDevice,
            };
            _curlDisableRequested = options.DisableCurl;
            _displaySyncRequested = options.UseDisplayResample;
            var client = await MpvClient.CreateAsync(mpvPath, options, logger: IsLiveMedia ? NullLogger.Instance : logger);
            Client = client;
            CheckMediaAdmission();
            if (options.UseConfig != true && string.IsNullOrEmpty(configPath))
            {
                // The client exposes these options only after initialization; keep stats and user scripts enabled.
                string[] scriptOptions = ["load-console", "load-select", "load-positioning", "load-commands"];
                foreach (var scriptOption in scriptOptions)
                {
                    await AwaitInitializationStepAsync(async () =>
                    {
                        var errorCode = await Task.Run(() => client.SetOptionString(scriptOption, "no"));
                        if (errorCode != MpvError.Success)
                        {
                            if (logger.IsEnabled(LogLevel.Debug))
                            {
                                logger.LogDebug("Unable to disable MPV built-in script via {Option}: {Error}.", scriptOption, errorCode);
                            }
                        }
                    });
                }
            }

            Client.ErrorOccurred += OnClientErrorOccurred;
            Client.CacheStateChanged += OnClientCacheStateChanged;
            SetSubtitleDelaySecondsCommand.Execute(SubtitleDelaySeconds);

            if (decodeType == PreferDecodeType.Auto)
            {
                await AwaitInitializationStepAsync(() => Client.SetVideoOutputAsync(VideoOutputType.GpuNext));
                await AwaitInitializationStepAsync(() => Client.SetGpuApiAsync(GpuApiType.D3D11));
                await AwaitInitializationStepAsync(() => Client.SetGpuContextAsync(GpuContextType.Auto));
                await AwaitInitializationStepAsync(() => Client.SetHardwareDecodeAsync(HardwareDecodeType.Auto));
            }
            else if (decodeType == PreferDecodeType.D3D11)
            {
                await AwaitInitializationStepAsync(() => Client.SetVideoOutputAsync(VideoOutputType.GpuNext));
                await AwaitInitializationStepAsync(() => Client.SetGpuApiAsync(GpuApiType.D3D11));
                await AwaitInitializationStepAsync(() => Client.SetGpuContextAsync(GpuContextType.D3D11));
                await AwaitInitializationStepAsync(() => Client.SetHardwareDecodeAsync(HardwareDecodeType.D3D11va));
            }
            else if (decodeType == PreferDecodeType.D3D12)
            {
                await AwaitInitializationStepAsync(() => Client.SetVideoOutputAsync(VideoOutputType.GpuNext));
                await AwaitInitializationStepAsync(() => Client.SetGpuApiAsync(GpuApiType.D3D11));
                await AwaitInitializationStepAsync(() => Client.SetGpuContextAsync(GpuContextType.D3D11));
                await AwaitInitializationStepAsync(() => Client.SetHardwareDecodeAsync(HardwareDecodeType.D3D12vaCopy));
            }
            else if (decodeType == PreferDecodeType.NVDEC)
            {
                await AwaitInitializationStepAsync(() => Client.SetVideoOutputAsync(VideoOutputType.GpuNext));
                await AwaitInitializationStepAsync(() => Client.SetGpuApiAsync(GpuApiType.D3D11));
                await AwaitInitializationStepAsync(() => Client.SetGpuContextAsync(GpuContextType.D3D11));
                await AwaitInitializationStepAsync(() => Client.SetHardwareDecodeAsync(HardwareDecodeType.Nvdec));
            }
            else if (decodeType == PreferDecodeType.Vulkan)
            {
                await AwaitInitializationStepAsync(() => Client.SetVideoOutputAsync(VideoOutputType.GpuNext));
                await AwaitInitializationStepAsync(() => Client.SetGpuApiAsync(GpuApiType.Vulkan));
                await AwaitInitializationStepAsync(() => Client.SetGpuContextAsync(GpuContextType.WindowsVulkan));
                await AwaitInitializationStepAsync(() => Client.SetHardwareDecodeAsync(HardwareDecodeType.Vulkan));
            }
            else if (decodeType == PreferDecodeType.Software)
            {
                // Software decoding still needs a color-managed GPU output for HDR.
                await AwaitInitializationStepAsync(() => Client.SetVideoOutputAsync(VideoOutputType.GpuNext));
                await AwaitInitializationStepAsync(() => Client.SetGpuApiAsync(GpuApiType.D3D11));
                await AwaitInitializationStepAsync(() => Client.SetGpuContextAsync(GpuContextType.Auto));
                await AwaitInitializationStepAsync(() => Client.SetHardwareDecodeAsync(HardwareDecodeType.None));
            }

            var profile = SettingsToolkit.ReadMpvBuiltInProfile();
            var renderProfile = MpvRenderProfilePolicy.Decide(profile, adapter, hasCustomConfig: !string.IsNullOrEmpty(configPath));
            if (renderProfile.UseFast)
            {
                await AwaitInitializationStepAsync(() => Client.SetBuiltInProfileAsync("fast"));
            }

            if (adapterSelection.MatchedAdapterName is { Length: > 0 } matchedGpu)
            {
                ErrorTelemetryContext.RecordHardwareSummary(matchedGpu, (int)Math.Min(int.MaxValue, adapter.DedicatedMebibytes));
            }
            RecordTelemetryPlaybackConfig(decodeType, configPath, renderProfile.UseFast);

            if (logger.IsEnabled(LogLevel.Information))
            {
                var adapterApplied = gpuAdapterPlan.EffectiveD3D11Adapter is not null
                    ? "d3d11"
                    : gpuAdapterPlan.EffectiveVulkanDevice is not null
                        ? "vulkan"
                        : "none";
                logger.LogInformation(
                    "Playback | render-profile setting={Setting} applied={Applied} vendor=0x{Vendor:x4} dedicated-mb={DedicatedMb} reason={Reason} adapter-requested={AdapterRequested} adapter-matched={AdapterMatched} adapter-applied={AdapterApplied}",
                    profile.ToString().ToLowerInvariant(),
                    renderProfile.UseFast ? "fast" : "default",
                    adapter.VendorId,
                    adapter.DedicatedMebibytes,
                    renderProfile.Reason,
                    adapterSelection.WasPreferredRequested ? "true" : "false",
                    adapterSelection.AdapterMatched ? "true" : "false",
                    adapterApplied);
            }

            if (decodeType != PreferDecodeType.Custom && string.IsNullOrEmpty(configPath))
            {
                await AwaitInitializationStepAsync(() => Client.ConfigureHdrOutputAsync(useD3D11: decodeType != PreferDecodeType.Vulkan));
            }

            await AwaitInitializationStepAsync(() => Client.SetMuteAsync(IsMute));

            if (!string.IsNullOrEmpty(configPath))
            {
                var configLines = await File.ReadAllLinesAsync(configPath);
                if (IsPlaybackClosing)
                {
                    return;
                }

                MaxVolume = 130;

                // 查找以 volume-max 开头的行，获取等号后面的数字值.
                var volumeMaxLine = Array.Find(configLines, line => line.TrimStart().StartsWith("volume-max", StringComparison.OrdinalIgnoreCase));
                if (volumeMaxLine != null)
                {
                    // 提取等号后的数字值（等号后可能跟着空格）.
                    var match = Regex.Match(volumeMaxLine, @"=\s*(\d+(\.\d+)?)");
                    if (match.Success && double.TryParse(match.Groups[1].Value, out var maxVolume))
                    {
                        MaxVolume = maxVolume;
                    }
                }

                await AwaitInitializationStepAsync(() => Client.SetConfigFileAsync(configPath));
            }
            else if (!IsLiveMedia)
            {
                // 未使用自定义配置文件时，使用附加设置.
                var preferAudioChannelLayout = SettingsToolkit.ReadLocalSetting(SettingNames.PreferAudioChannelLayout, Richasy.MpvKernel.Core.Enums.AudioChannelLayoutType.Auto);
                if (preferAudioChannelLayout != AudioChannelLayoutType.Auto)
                {
                    if (preferAudioChannelLayout == AudioChannelLayoutType.Custom)
                    {
                        await AwaitInitializationStepAsync(() => Client.SetAudioChannelLayoutAsync(AudioChannelLayoutType.Custom, ["7.1", "5.1", "stereo"]));
                    }
                    else
                    {
                        await AwaitInitializationStepAsync(() => Client.SetAudioChannelLayoutAsync(preferAudioChannelLayout));
                    }
                }

                var cacheSize = SettingsToolkit.ReadLocalSetting(SettingNames.MaxCacheSize, 64d);
                var cacheSeconds = SettingsToolkit.ReadLocalSetting(SettingNames.MaxCacheSeconds, 60d);
                var backCacheSize = SettingsToolkit.ReadLocalSetting(SettingNames.MaxBackCacheSize, PlaybackNetworkPolicy.DefaultBackCacheMebibytes);
                await AwaitInitializationStepAsync(() => Client.SetDemuxerMaxBytesAsync($"{Convert.ToInt32(cacheSize)}MiB"));
                await AwaitInitializationStepAsync(() => Client.SetDemuxerReadheadSecondsAsync(Convert.ToInt32(cacheSeconds)));
                await AwaitInitializationStepAsync(() => Client.SetDemuxerMaxBackBytesAsync($"{Convert.ToInt32(backCacheSize)}MiB"));
                if (CanUseOnDemandNetwork)
                    await AwaitInitializationStepAsync(() => Client.SetCachePauseWaitAsync(PlaybackNetworkPolicy.CachePauseWaitSeconds));

                var useCacheOnDisk = SettingsToolkit.ReadLocalSetting(SettingNames.CacheOnDisk, false);
                await AwaitInitializationStepAsync(() => Client.SetCacheOnDiskAsync(useCacheOnDisk));
                if (useCacheOnDisk)
                {
                    var cacheDir = SettingsToolkit.ReadLocalSetting(SettingNames.CacheDir, string.Empty);
                    if (!string.IsNullOrEmpty(cacheDir) && Directory.Exists(cacheDir))
                    {
                        try
                        {
                            await Client.SetCacheDirAsync(cacheDir);
                        }
                        catch
                        {
                        }

                        if (IsPlaybackClosing)
                        {
                            return;
                        }
                    }
                }

                var hrSeek = SettingsToolkit.ReadLocalSetting(SettingNames.HrSeek, HrSeekType.Default);
                if (CanSeek) await AwaitInitializationStepAsync(() => Client.SetHrSeekAsync(hrSeek));

                MaxVolume = PlayerVolumePolicy.GetMaximum(SettingsToolkit.ReadLocalSetting(SettingNames.MaxVolume, PlayerVolumePolicy.DefaultVolume));
                await AwaitInitializationStepAsync(() => Client.SetMaxVolumeAsync(Convert.ToInt32(MaxVolume)));

                var audioExclusive = SettingsToolkit.ReadLocalSetting(SettingNames.AudioExclusiveEnabled, false);
                await AwaitInitializationStepAsync(() => Client.SetAudioExclusiveAsync(audioExclusive));
            }
            else
            {
                // 直播不套用点播的解码与缓存偏好，但音量上限仍按用户设置；上限留在 0 时音量滑块、快捷键与手势都调不动.
                MaxVolume = PlayerVolumePolicy.GetMaximum(SettingsToolkit.ReadLocalSetting(SettingNames.MaxVolume, PlayerVolumePolicy.DefaultVolume));
                await AwaitInitializationStepAsync(() => Client.SetMaxVolumeAsync(Convert.ToInt32(MaxVolume)));
            }

            // Native messages can contain signed live URLs and credentials, including in DEBUG output.
            var logLevel = IsLiveMedia ? MpvLogLevel.None : SettingsToolkit.ReadLocalSetting(SettingNames.MpvLogLevel, MpvLogLevel.Warn);
            await AwaitInitializationStepAsync(() => Client.SetLogLevelAsync(logLevel));
            await AwaitInitializationStepAsync(() => Client.UseIdleAsync(true));
            await AwaitInitializationStepAsync(() => Client.UseKeepOpenAsync(true));
#if DEBUG
            await AwaitInitializationStepAsync(() => Client.SetTlsVerifyAsync(false));
#else
            await AwaitInitializationStepAsync(() => Client.SetTlsVerifyAsync(true));
#endif
            await AwaitInitializationStepAsync(() => Client.SetAutoCreatePlaylistAsync(AutoCreatePlaylistKind.No));
            ConfigureSponsorCacheClient(Client, !IsLiveMedia && string.IsNullOrEmpty(configPath) && decodeType != PreferDecodeType.Custom);
            _clientConfigured = true;
            await ApplySessionScreensaverAsync();
        }

        RefreshPlaybackDiagnostics(startCurrentPlayback: false);

        if (_tripleTimer == null)
        {
            _tripleTimer = queue.CreateTimer();
            _tripleTimer.Interval = TimeSpan.FromSeconds(0.2);
            _tripleTimer.Tick += OnTripleTimerTick;
        }
    }

    partial void ConfigureSponsorCacheClient(MpvClient client, bool managed);

    // Stops managed initialization continuations after close; this does not
    // cancel a native operation that has already been issued.
    private async Task AwaitInitializationStepAsync(Func<Task> step)
    {
        CheckMediaAdmission();
        await step();
        CheckMediaAdmission();
    }

    private void OnTripleTimerTick(DispatcherQueueTimer sender, object args)
    {
        if (_altSpeedHeld && (PInvoke.GetAsyncKeyState(0x12) & 0x8000) == 0)
        {
            _altSpeedHeld = false;
            _ = ReleaseTemporarySpeedAsync(AltSpeedOwner);
        }

        if (!IsTouching)
        {
            _ = ReleaseTemporarySpeedAsync(TouchSpeedOwner);
        }
    }

    private readonly object _cacheStateUpdateLock = new();
    private MpvCacheStateEventArgs? _pendingCacheState;
    private long _pendingCacheStateMediaVersion;
    private bool _cacheStateUpdateQueued;

    private void OnClientCacheStateChanged(object? sender, MpvCacheStateEventArgs e)
    {
        Volatile.Write(ref _forwardCacheBytes, e.FwBytes);
        Volatile.Write(ref _rawInputRate, e.RawInputRate);
        Volatile.Write(ref _cacheState, e);
        lock (_cacheStateUpdateLock)
        {
            _pendingCacheState = e;
            _pendingCacheStateMediaVersion = CurrentGeneration;
            if (_cacheStateUpdateQueued) return;
            _cacheStateUpdateQueued = true;
        }
        if (!queue.TryEnqueue(ProcessCacheStateUpdate))
        {
            lock (_cacheStateUpdateLock) _cacheStateUpdateQueued = false;
        }
    }

    private void ProcessCacheStateUpdate()
    {
        MpvCacheStateEventArgs? state;
        long version;
        lock (_cacheStateUpdateLock)
        {
            state = _pendingCacheState;
            version = _pendingCacheStateMediaVersion;
            _pendingCacheState = null;
            _cacheStateUpdateQueued = false;
        }
        if (state is not null && IsCurrentPlayback(version)) CacheStateChanged?.Invoke(this, state);
    }

    private async void OnClientErrorOccurred(object? sender, MpvError e)
    {
        if (!queue.HasThreadAccess)
        {
            var version = CurrentGeneration;
            queue.TryEnqueue(() => { if (IsCurrentPlayback(version)) OnClientErrorOccurred(sender, e); });
            return;
        }
        if (!IsCurrentPlayback(CurrentGeneration) || Player is null || !ReferenceEquals(sender, Client) || IsLiveMedia) return;
        var mediaVersion = CurrentGeneration;
        if (e == MpvError.TlsError)
        {
            if (!_isTlsFailed)
            {
                _isTlsFailed = true;
                return;
            }

            return;
        }
        else if (TryDeferLoadError(e))
        {
            // The automatic node switch answers for this load once it has succeeded or failed.
            return;
        }
        else if (CanAutoReplay && Player.Duration < 1 && !_isBroken)
        {
            _isBroken = true;
            try { await ReplayAsync(); }
            catch (Exception ex) { if (IsCurrentPlayback(mediaVersion)) ReportPlaybackFailure(ex); }
            return;
        }

        queue.TryEnqueue(() =>
        {
            if (!IsCurrentPlayback(mediaVersion)) return;
            var errorContent = e switch
            {
                MpvError.Nomem => ResourceToolkit.GetLocalizedString(StringNames.MpvErrorNoMemory),
                MpvError.Uninitialized => ResourceToolkit.GetLocalizedString(StringNames.MpvErrorUninitialized),
                MpvError.LoadingFailed => ResourceToolkit.GetLocalizedString(StringNames.MpvErrorLoadingFailed),
                MpvError.AoInitFailed => ResourceToolkit.GetLocalizedString(StringNames.MpvErrorAudioFailed),
                MpvError.VoInitFailed => ResourceToolkit.GetLocalizedString(StringNames.MpvErrorVideoFailed),
                MpvError.NothingToPlay => ResourceToolkit.GetLocalizedString(StringNames.MpvErrorNotingToPlay),
                MpvError.UnknownFormat => ResourceToolkit.GetLocalizedString(StringNames.MpvErrorUnknownFormat),
                MpvError.Unsupported => ResourceToolkit.GetLocalizedString(StringNames.MpvErrorUnsupported),
                _ => default,
            };

            if (!string.IsNullOrEmpty(errorContent) && (Player.Duration < 1 || e == MpvError.PassthroughFormatUnsupported))
            {
                ErrorMessage = errorContent;
                if (IsInteractiveVideo && e is MpvError.LoadingFailed or MpvError.NothingToPlay or MpvError.Unsupported)
                    IsInteractiveVideoUnavailable = true;
                ErrorTelemetryReporter.ReportPlaybackFailure($"MpvError.{e}", $"mpv-error; code={(int)e}");
            }
            else
            {
                WarningOccurred?.Invoke(this, ResourceToolkit.GetLocalizedString(StringNames.MpvErrorGeneric));
            }

            CheckBlackBackgroundVisible();
        });
    }

    private async Task ResetPlayerPresenterModeAsync()
    {
        if (Window is null || Client is null || IsPlaybackClosing)
        {
            return;
        }

        await Client.SetFullScreenStateAsync(IsFullScreen);
        if (IsPlaybackClosing) return;
        await Client.SetCompactOverlayStateAsync(Presentation == PlayerPresentationMode.CompactOverlay);
    }

    private void CheckFullScreen()
    {
        OnHostPresentationChanged(Window, EventArgs.Empty);
    }

    private void CheckCompactOverlay()
    {
        OnHostPresentationChanged(Window, EventArgs.Empty);
    }

    private void ShowMainWindow()
    {
        var mainWnd = AppOwner.Windows.Find(p => p is MainWindow);
        if (!AppOwner.IsClosed && mainWnd is not null)
        {
            var canReadHost = _hostReady && Window is { IsClosed: false, IsDisposed: false };
            if (canReadHost && !PInvoke.IsZoomed(new(Window!.Handle)))
            {
                var currentPos = Window!.GetWindow().Position;
                var currentSize = Window.GetWindow().Size;
                if (Window.GetWindow().Presenter.Kind == AppWindowPresenterKind.Overlapped)
                {
                    mainWnd.AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(currentPos.X, currentPos.Y, currentSize.Width, currentSize.Height));
                }
            }

            mainWnd.Activate();
        }
    }

    private void CheckBlackBackgroundVisible()
        => IsBlackBackgroundVisible = (IsLiveMedia ? !IsLiveReady : Player?.IsPlaybackInitialized != true) || !string.IsNullOrEmpty(ErrorMessage);

    private void OnWindowSizeChanged(object? sender, Size e)
    {
        queue.TryEnqueue(() =>
        {
            var isVertical = e.Height > e.Width;
            if (isVertical != IsVerticalScreen)
            {
                IsVerticalScreen = isVertical;
                ResetSubtitlePositionCommand.Execute(default);
            }
        });
    }

    private async void OnPlayerPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!queue.HasThreadAccess)
        {
            if (e.PropertyName == nameof(Player.Position))
            {
                QueuePlayerPositionUpdate(sender);
            }
            else
            {
                QueuePlayerPropertyChanged(sender, e);
            }
            return;
        }
        if (!IsCurrentPlayback(CurrentGeneration) || !ReferenceEquals(sender, Player))
        {
            return;
        }

        ObserveAudioResumeSourcePresentation(e.PropertyName);
        if (e.PropertyName is nameof(Player.Position) or nameof(Player.Duration) or nameof(Player.PlaybackState)
            or nameof(Player.IsLoading) or nameof(Player.IsPlaybackInitialized))
        {
            UpdateInteractionPlayback();
        }
        var diagnostics = PlaybackStutterDiagnostics.IsEnabled;
        var handlerStarted = diagnostics ? Stopwatch.GetTimestamp() : 0;
        long synchronousTicks = -1;
        if (e.PropertyName is nameof(Player.Position) or nameof(Player.IsPlaybackInitialized) or nameof(Player.PlaybackState))
            UpdateCommandDanmakuPosition(Player.Position);

        // Notifications are reread prompts only; never feed this event's old payload into Sponsor.
        if (e.PropertyName == nameof(Player.Position))
        {
            ObserveSeekRunPosition(Player.Position);
            var timestamp = Stopwatch.GetTimestamp();
            if (Interlocked.Exchange(ref _forceSponsorPositionObservation, 0) != 0
                || _lastSponsorPositionObservation == 0
                || Stopwatch.GetElapsedTime(_lastSponsorPositionObservation, timestamp) >= _sponsorPositionObservationInterval)
            {
                _lastSponsorPositionObservation = timestamp;
                _sponsor?.RequestObservation();
            }
        }
        else if (RequiresImmediateSponsorObservation(e.PropertyName))
        {
            Volatile.Write(ref _forceSponsorPositionObservation, 1);
            _sponsor?.RequestObservation();
        }

        if (e.PropertyName == nameof(Player.Position) && !ShouldFanOutPlayerPosition())
        {
            if (diagnostics) ReportSlowPlayerPropertyChanged(e.PropertyName, handlerStarted, synchronousTicks);
            return;
        }

        var flushPendingPosition = e.PropertyName is nameof(Player.Duration)
            or nameof(Player.PlaybackState) or nameof(Player.IsPlaybackInitialized);
        if (flushPendingPosition)
        {
            _lastPositionFanOut = 0;
        }

        var mediaVersion = CurrentGeneration;
        try
        {
            ObserveSystemMediaPlayerPropertyChanged(e.PropertyName);
            var work = OwnWork(HandlePlayerPropertyChangedAsync(e, mediaVersion));
            // The UI thread has been held up to here; anything after the await may have yielded.
            if (diagnostics) synchronousTicks = Stopwatch.GetTimestamp() - handlerStarted;
            await work;
            if (flushPendingPosition && _pendingFanOutPosition.HasValue && IsCurrentPlayback(mediaVersion))
            {
                ShouldFanOutPlayerPosition(force: true);
                await OwnWork(HandlePlayerPropertyChangedAsync(_positionChangedEventArgs, mediaVersion));
            }
        }
        catch (Exception ex)
        {
            if (IsCurrentPlayback(mediaVersion))
            {
                ReportPlaybackFailure(ex);
            }
            else
            {
                logger.LogError(ex, "Stale playback event failed.");
            }
        }

        if (diagnostics) ReportSlowPlayerPropertyChanged(e.PropertyName, handlerStarted, synchronousTicks);
    }

    private static void ReportSlowPlayerPropertyChanged(string? propertyName, long started, long synchronousTicks)
    {
        if (!PlaybackStutterDiagnostics.IsSlow(started, out var milliseconds)) return;
        // sync-ms is the part before the first await, which is what blocks the UI thread.
        var synchronous = synchronousTicks < 0 ? milliseconds : synchronousTicks * 1000d / Stopwatch.Frequency;
        PlaybackStutterDiagnostics.ReportSlow("PlayerPropertyChanged", milliseconds,
            "property=" + (propertyName ?? "n/a") + " sync-ms=" + PlaybackStutterDiagnostics.FormatMilliseconds(synchronous));
    }

    private bool ShouldFanOutPlayerPosition(bool force = false)
    {
        var position = Player.Position;
        var delta = position - _lastObservedPosition;
        _lastObservedPosition = position;
        _pendingFanOutPosition = position;
        var timestamp = Environment.TickCount64;
        if (!force && _lastPositionFanOut != 0 && delta >= 0 && delta <= 1.5
            && Player.PlaybackState == MpvPlayerState.Playing
            && (Player.Duration <= 0 || position < Player.Duration - 1)
            && timestamp - _lastPositionFanOut < 250)
        {
            return false;
        }

        // State changes flush a skipped value even if playback stops producing positions.
        _lastPositionFanOut = timestamp;
        return true;
    }

    private void QueuePlayerPositionUpdate(object? sender)
    {
        // One queued reread uses the current player's latest position, not an old event payload.
        Volatile.Write(ref _pendingPositionSender, sender);
        Volatile.Write(ref _pendingPositionMediaVersion, CurrentGeneration);
        if (Interlocked.Exchange(ref _positionUpdateQueued, 1) != 0)
        {
            return;
        }

        if (!queue.TryEnqueue(ProcessPlayerPositionUpdate))
        {
            Interlocked.Exchange(ref _positionUpdateQueued, 0);
        }
    }

    private void ProcessPlayerPositionUpdate()
    {
        Interlocked.Exchange(ref _positionUpdateQueued, 0);
        var version = Volatile.Read(ref _pendingPositionMediaVersion);
        if (IsCurrentPlayback(version))
        {
            OnPlayerPropertyChanged(Volatile.Read(ref _pendingPositionSender), _positionChangedEventArgs);
        }
    }

    private void QueuePlayerPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (RequiresImmediateSponsorObservation(e.PropertyName))
        {
            // A queued position may run before this state/seek notification reaches the UI.
            Volatile.Write(ref _forceSponsorPositionObservation, 1);
        }

        var version = CurrentGeneration;
        queue.TryEnqueue(() => { if (IsCurrentPlayback(version)) OnPlayerPropertyChanged(sender, e); });
    }

    private static bool RequiresImmediateSponsorObservation(string? propertyName)
        => propertyName is nameof(Player.Duration) or nameof(Player.PlaybackRate)
            or nameof(Player.PlaybackState) or nameof(Player.IsPlaybackInitialized);

    private void UpdateChapterFlags(double position)
    {
        if (!CanUseChapters) return;
        if (_chapterFlagsCount == Chapters.Count && (_chapterFlagsPosition == position
            || (position >= _chapterFlagsLowerBound && position < _chapterFlagsUpperBound)))
        {
            return;
        }

        _chapterFlagsCount = Chapters.Count;
        _chapterFlagsPosition = position;
        _chapterFlagsLowerBound = double.NegativeInfinity;
        _chapterFlagsUpperBound = double.PositiveInfinity;
        ChapterItemViewModel? current = null;
        for (var i = 0; i < Chapters.Count; i++)
        {
            var chapter = Chapters[i];
            chapter.IsPlayed = chapter.Start <= position;
            if (current is null && chapter.Start <= position && position < chapter.End) current = chapter;
            chapter.IsPlaying = ReferenceEquals(current, chapter);
            UpdateChapterBoundary(chapter.Start, position);
            UpdateChapterBoundary(chapter.End, position);
        }

        CurrentChapter = current;
    }

    private void UpdateChapterBoundary(double boundary, double position)
    {
        if (boundary <= position)
        {
            _chapterFlagsLowerBound = Math.Max(_chapterFlagsLowerBound, boundary);
        }

        else
        {
            _chapterFlagsUpperBound = Math.Min(_chapterFlagsUpperBound, boundary);
        }
    }

    private void CheckHardwareDecode()
    {
        // Source setup owns native access before binding; never bypass a live Sponsor lane.
        if (_isHardwareDecodeChecked || Player?.IsPlaybackInitialized != true
            || Player.PlaybackState != MpvPlayerState.Playing || Client is not { IsDisposed: false } client
            || _sponsor?.HasBinding == true)
        {
            return;
        }

        var hwdec = client.GetPropertyString("hwdec-current");
        if (string.IsNullOrEmpty(hwdec))
        {
            return;
        }

        _isHardwareDecodeChecked = true;
        if (string.Equals(hwdec, "no", StringComparison.OrdinalIgnoreCase))
        {
            var codec = client.GetPropertyString("video-codec");
            if (codec is not null && (codec.Contains("av1", StringComparison.OrdinalIgnoreCase)
                || codec.Contains("hevc", StringComparison.OrdinalIgnoreCase) || codec.Contains("h265", StringComparison.OrdinalIgnoreCase)))
            {
                logger.LogWarning("MPV is software decoding {Codec}; prefer H.264 to reduce CPU usage.", codec);
            }
        }
    }

    private async Task HandlePlayerPropertyChangedAsync(PropertyChangedEventArgs e, long mediaVersion)
    {
        if (e.PropertyName == nameof(Player.Position))
        {
            IsPreviewProgressChanging = false;
            var position = _pendingFanOutPosition ?? Player.Position;
            _pendingFanOutPosition = null;
            if (CanSeek)
            {
                var positionTime = TimeSpan.FromSeconds(position);
                var positionSecond = positionTime.Ticks / TimeSpan.TicksPerSecond;
                if (_positionTextSecond != positionSecond)
                {
                    _positionTextSecond = positionSecond;
                    PositionText = positionTime.ToString(@"hh\:mm\:ss");
                }

                ProgressChanged?.Invoke(this, position);
            }

            if (CanLoadOnDemandDanmaku) Danmaku.UpdatePosition(Convert.ToInt32(position));
            UpdateChapterFlags(position);

            if (!IsInteractiveVideo && CanNavigatePlaylist && Player.Duration > 5)
            {
                IsEnd = false;
                if (!IsPlaybackLoopOff)
                {
                    if (Player.PlaybackState == MpvPlayerState.Playing) _isTlsFailed = false;
                    _prevPosition = Player.Position;
                    return;
                }

                var isShowTip = !_playNextWithoutTip;
                var endSec = isShowTip ? 2 : 0.1;
                if (Math.Abs(Player.Position - Player.Duration) < endSec)
                {
                    await CancelPlayerInputAsync();

                    // The same Player object is reused for another media. A reference
                    // check alone cannot reject a delayed end-of-media continuation.
                    if (!IsCurrentPlayback(mediaVersion) || IsConnecting || !IsPlaybackLoopOff)
                    {
                        return;
                    }

                    if (_isTlsFailed)
                    {
                        // 如果 TLS 失败了，可能会导致播放器无法正确获取位置，所以这里不处理跳过逻辑.
                        ErrorMessage = ResourceToolkit.GetLocalizedString(StringNames.SeekFailed);
                        CheckBlackBackgroundVisible();
                        return;
                    }

                    // 因为使用了 keep-open，所以视作播放结束.
                    var autoPlayNext = SettingsToolkit.ReadLocalSetting(SettingNames.AutoPlayNext, true);
                    if (autoPlayNext && IsNextButtonEnabled && !IsConnecting)
                    {
                        if (isShowTip)
                        {
                            if (!IsNextTipShown && !IsNextTipShownInThisMedia)
                            {
                                IsNextTipShownInThisMedia = true;
                                RequestShowNextTip?.Invoke(this, EventArgs.Empty);
                            }
                        }
                        else
                        {
                            PlayNextCommand.Execute(default);
                            _isTlsFailed = false;
                            return;
                        }
                    }
                    else
                    {
                        IsEnd = true;
                        IsControlsVisible = true;
                    }
                }
                else if (Math.Abs(Player.Position - Player.Duration) > 2 && IsNextTipShown)
                {
                    RequestHideNextTip?.Invoke(this, EventArgs.Empty);
                }

                if (Player.PlaybackState == MpvPlayerState.Playing && _isTlsFailed)
                {
                    _isTlsFailed = false;
                }

                _prevPosition = Player.Position;
            }
            else if (Player.Duration < 5)
            {
                return;
            }
        }
        else if (e.PropertyName == nameof(Player.PlaybackState) && Player.PlaybackState == MpvPlayerState.End)
        {
            if (!IsInteractiveVideo) await HandlePlaybackLoopAsync(mediaVersion);
        }
        else if (e.PropertyName == nameof(Player.Duration))
        {
            if (CanSeek) DurationText = TimeSpan.FromSeconds(Player.Duration).ToString(@"hh\:mm\:ss");
            UpdateChapterDuration();
        }
        else if (e.PropertyName == nameof(Player.IsFullScreen))
        {
            CheckFullScreen();
        }
        else if (e.PropertyName == nameof(Player.IsCompactOverlay))
        {
            CheckCompactOverlay();
        }
        else if (e.PropertyName == nameof(Player.Volume) && Player.IsPlaybackInitialized)
        {
            if (IsVolumeChanging)
            {
                if (DateTimeOffset.Now - LastVolumeChangingTime < TimeSpan.FromMilliseconds(500))
                {
                    return;
                } 

                IsVolumeChanging = false;
            }

            CurrentVolume = PlayerVolumePolicy.Clamp(Player.Volume, MaxVolume);
            // Persist successful user commands only, never startup transitions or delayed native echoes.
        }
        else if (e.PropertyName == nameof(Player.PlaybackRate))
        {
            Danmaku.ExtraSpeed = DanmakuPlaybackState.NormalizeRate(Player.PlaybackRate);
            // Persistence belongs exclusively to confirmed persistent user-rate intent, not MPV echoes.
        }
        else if (e.PropertyName == nameof(Player.IsPlaybackInitialized) && Player.IsPlaybackInitialized)
        {
            Danmaku.ExtraSpeed = DanmakuPlaybackState.NormalizeRate(Player.PlaybackRate);
            if (Window?.IsClosed != false) return;
            _playNextWithoutTip = SettingsToolkit.ReadLocalSetting(SettingNames.PlayNextWithoutTip, false);
            _isHardwareDecodeChecked = false;
            _positionTextSecond = -1;
            _chapterFlagsCount = -1;
            CheckHardwareDecode();
            if (!IsLiveMedia || IsLiveReady) ErrorMessage = default;
            _prevPosition = 0;
            CheckBlackBackgroundVisible();
            CheckBottomProgressBarVisible();
            ResetSubtitlePositionCommand.Execute(default);
            ChangeSubtitleFontFamilyCommand.Execute(SettingsToolkit.ReadLocalSetting(SettingNames.SubtitleFontFamily, "Segoe UI"));
            var subtitleFontSize = SettingsToolkit.ReadLocalSetting(SettingNames.SubtitleFontSize, 32d);
            ChangeSubtitleFontSizeCommand.Execute(Math.Max(1, subtitleFontSize));
            // 强制关闭可能开启的统计信息覆盖层.
            if (_sponsor?.CanUseBinding == true) await SendOpaqueUserKeyAsync("ESC");
            else if (_sponsor?.HasBinding != true) await Client!.SendKeyPressAsync("ESC"); // Initial source setup, before any Sponsor binding exists.
            if (!IsCurrentPlayback(mediaVersion))
            {
                return;
            }

            IsStatsOverlayShown = false;

            // Make sure playing.
            if (!IsLiveMedia && (InteractionPrompt is null || !IsInteractiveVideo) && Player.PlaybackState != MpvPlayerState.Playing)
            {
                if (_sponsor?.CanUseBinding == true) await SetUserPausedAsync(false);
                else if (_sponsor?.HasBinding != true) await Client!.ResumeAsync();
                if (!IsCurrentPlayback(mediaVersion))
                {
                    return;
                }
            }

            await VerifyChaptersAsync();
            if (!IsCurrentPlayback(mediaVersion))
            {
                return;
            }

            if (!_isDanmakuInitialized)
            {
                InitializeDanmakuCommand.Execute(default);
                _isDanmakuInitialized = true;
            }
        }
        else if (e.PropertyName == nameof(Player.CacheSpeed))
        {
            var timestamp = Environment.TickCount64;
            if (_lastCacheSpeedTextUpdate != 0 && timestamp - _lastCacheSpeedTextUpdate < 1000)
            {
                return;
            }

            _lastCacheSpeedTextUpdate = timestamp;
            var cacheSpeed = Player.CacheSpeed;
            var cacheSpeedText = cacheSpeed < 1 ? default : cacheSpeed.Bytes().Humanize() + "/s";
            if (CacheSpeedText != cacheSpeedText)
            {
                CacheSpeedText = cacheSpeedText;
            }
        }
        else if (e.PropertyName == nameof(Player.PlaybackState))
        {
            AppOwner.NotifyPlaybackActivityChanged();
            CheckHardwareDecode();
            if (IsDanmakuControlVisible && Danmaku.IsShowDanmaku)
            {
                if (Player.PlaybackState == MpvPlayerState.Playing)
                {
                    Danmaku.Resume();
                }
                else
                {
                    Danmaku.Pause();
                }
            }

            if (!IsLiveMedia && Player.PlaybackState is MpvPlayerState.Buffering or MpvPlayerState.Seeking && !string.IsNullOrEmpty(ErrorMessage))
            {
                ErrorMessage = default;
                CheckBlackBackgroundVisible();
            }

        }
    }

    private async void OnConnectorNewMediaRequest(object? sender, MediaSnapshot e)
    {
        if (!CanNavigatePlaylist || _snapshot == e || IsPlaybackClosing || !ReferenceEquals(sender, Connector))
        {
            return;
        }

        try
        {
            CarryAudioSelectionToEpisode(e);
            await InitializeAsync(e);
        }
        catch (Exception ex)
        {
            ReportPlaybackFailure(ex);
        }
    }

    private void OnConnectorPlaylistInitialized(object? sender, PlaylistInitializedEventArgs e)
    {
        if (!IsCurrentPlayback(CurrentGeneration) || !ReferenceEquals(sender, Connector))
        {
            return;
        }

        IsPrevButtonEnabled = CanNavigatePlaylist && e.CanPrev;
        IsNextButtonEnabled = CanNavigatePlaylist && e.CanNext;
        PrevButtonToolTip = string.Format(ResourceToolkit.GetLocalizedString(StringNames.PrevVideoTemplate), e.PrevTitle);
        NextButtonToolTip = string.Format(ResourceToolkit.GetLocalizedString(StringNames.NextVideoTemplate), e.NextTitle);
        IsVideoNavigationAvailable = CanNavigatePlaylist && (e.CanPrev || e.CanNext);
        NotifySystemMediaPlaylistInitialized();
    }

    private void OnRequestOpenExtraPanel(object? sender, EventArgs e)
    {
        if (!IsCurrentPlayback(CurrentGeneration) || !ReferenceEquals(sender, Connector)) return;
        if (IsControlsVisible)
        {
            IsControlsVisible = false;
        }

        IsExtraPanelVisible = true;
    }

    private void OnWindowPointerReleased(InputPointerSource sender, PointerEventArgs args)
    {
        if ((args.CurrentPoint.Properties.PointerUpdateKind is PointerUpdateKind.XButton1Released or PointerUpdateKind.XButton2Released) && UseIntegrationOperation)
        {
            BackCommand.Execute(default);
            args.Handled = true;
        }
    }

    private async Task VerifyChaptersAsync()
    {
        if (!CanUseChapters || !IsCurrentPlayback(CurrentGeneration) || !_chapterFileLoaded || Client is null || Player is not { Duration: > 0 } || _usingBilibiliChapters
            || TryApplyVideoChapters() || Chapters.Count > 0)
        {
            return;
        }

        var mediaVersion = CurrentGeneration;
        var revision = _chapterRevision;
        try
        {
            var chapters = await Client.GetChaptersAsync();
            if (!IsCurrentChapterRequest(mediaVersion, revision) || _usingBilibiliChapters || Chapters.Count > 0) return;
            if (chapters.IsSuccess && chapters.Value.Count >= 2)
            {
                var items = chapters.Value.OrderBy(chapter => chapter.Time)
                    .Select((chapter, index) => new ChapterItemViewModel(index, chapter.Title, chapter.Time))
                    .ToArray();
                SetChapters(items, fromBilibili: false);
            }
        }
        catch (Exception ex)
        {
            if (IsCurrentChapterRequest(mediaVersion, revision)) logger.LogWarning(ex, "Failed to load embedded chapters.");
        }
    }

    private async Task LoadSourcesAsync()
    {
        if (!CanSelectOnDemandQuality) return;
        var version = CurrentGeneration;
        try
        {
            if (_sourceResolver is VideoMediaSourceResolver videoResolver)
            {
                var sources = await videoResolver.GetSourcesAsync();
                if (!IsCurrentPlayback(version)) return;

                ResetSources(sources, version);
                var c = ((VideoConnectorViewModel)Connector);
                DanmakuSend.ResetData(c._view.Information.Identifier.Id, c._part.Identifier.Id);
            }
            else if (_sourceResolver is PgcMediaSourceResolver pgcResolver)
            {
                var sources = await pgcResolver.GetSourcesAsync();
                if (!IsCurrentPlayback(version)) return;

                ResetSources(sources, version);
                var c = ((PgcConnectorViewModel)Connector);
                var aid = c._episode.GetExtensionIfNotNull<long>(EpisodeExtensionDataId.Aid).ToString();
                var cid = c._episode.GetExtensionIfNotNull<long>(EpisodeExtensionDataId.Cid).ToString();
                DanmakuSend.ResetData(aid.ToString(), cid.ToString());
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "加载清晰度列表失败");
        }
    }

    // Fills the quality list: the automatic entry first, then the qualities of the media.
    private void ResetSources(List<PlayerFormatInformation>? sources, long version)
    {
        if (!CanSelectOnDemandQuality) return;
        IsSourceSelectable = sources?.Count > 1;
        Sources.Clear();
        if (sources is not { Count: > 0 })
        {
            SelectedSource = default;
            return;
        }

        Task Activate(SourceItemViewModel item)
            => IsCurrentPlayback(version) ? OwnWork(SelectQualityEntryAsync(item)) : Task.CompletedTask;

        Sources.Add(SourceItemViewModel.CreateAuto(Activate));
        foreach (var source in sources)
        {
            Sources.Add(new SourceItemViewModel(source, Activate));
        }

        MarkQualityMenu();
    }

    private async Task LoadSubtitlesAsync()
    {
        if (!CanUseSubtitles) return;
        var version = CurrentGeneration;
        var token = CurrentPlaybackToken;
        try
        {
            token.ThrowIfCancellationRequested();
            if (!IsSubtitleEnabled)
            {
                return;
            }

            var service = this.Get<ISubtitleService>();
            if (Connector is VideoConnectorViewModel videoVM)
            {
                var aid = videoVM._view.Information.Identifier.Id;
                var cid = videoVM._part.Identifier.Id;
                var metas = await service.GetSubtitleMetasAsync(aid, cid, token);
                if (!IsCurrentPlayback(version))
                {
                    return;
                }

                Subtitles.Clear();
                if (metas?.Count > 0)
                {
                    foreach (var item in metas)
                    {
                        var vm = new SubtitleItemViewModel(item,
                            selected => IsCurrentPlayback(version) ? OwnWork(SelectSubtitleAsync(selected)) : Task.CompletedTask,
                            selected => IsCurrentPlayback(version) ? OwnWork(DeselectSubtitleAsync(selected)) : Task.CompletedTask,
                            message => { if (IsCurrentPlayback(version)) Window?.ShowTip(message, InfoType.Error); }, token);
                        Subtitles.Add(vm);
                    }
                }

                if (Subtitles.Count > 0 && Subtitles.Any(p => !p.Data.IsAI))
                {
                    var firstNonAi = Subtitles.First(p => !p.Data.IsAI);
                    firstNonAi.SelectCommand.Execute(default);
                }

                IsSubtitleEmpty = Subtitles.Count == 0;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            logger.LogError(ex, "加载字幕列表失败");
        }
    }

    private async Task SelectSubtitleAsync(SubtitleItemViewModel vm)
    {
        if (!CanUseSubtitles) return;
        var version = CurrentGeneration;
        var token = CurrentPlaybackToken;
        var entered = false;
        try
        {
            // Share the media/replay boundary: a delayed download must not select a track
            // on another file, and a load failure must retain the previous selection.
            await _initializationGate.WaitAsync(token);
            entered = true;
            await SelectSubtitleCoreAsync(vm, version, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally
        {
            if (entered) _initializationGate.Release();
        }
    }

    private async Task SelectSubtitleCoreAsync(SubtitleItemViewModel vm, long version, CancellationToken token)
    {
        if (!CanUseSubtitles || !IsCurrentPlayback(version) || !Subtitles.Any(item => ReferenceEquals(item, vm)) || Client is null) return;

        if (string.IsNullOrEmpty(vm._srtFilePath))
        {
            Window?.ShowTip("字幕文件未生成，请重试。", InfoType.Error);
            return;
        }

        var result = await Client.SetExternalSubtitleTrackAsync(vm._srtFilePath, cancellationToken: token);
        if (!IsCurrentPlayback(version)) return;
        if (result.IsFailed)
        {
            ShowSubtitleFailure(result, selecting: true);
            return;
        }

        foreach (var item in Subtitles)
        {
            item.IsSelected = ReferenceEquals(item, vm);
        }
    }

    private async Task DeselectSubtitleAsync(SubtitleItemViewModel vm)
    {
        if (!CanUseSubtitles) return;
        var version = CurrentGeneration;
        var token = CurrentPlaybackToken;
        var entered = false;
        try
        {
            await _initializationGate.WaitAsync(token);
            entered = true;
            if (!CanUseSubtitles || !IsCurrentPlayback(version) || !Subtitles.Contains(vm) || Client is null) return;

            var result = await Client.SetSubtitleTrackAsync(default, token);
            if (!IsCurrentPlayback(version)) return;
            if (result.IsFailed)
            {
                ShowSubtitleFailure(result, selecting: false);
                return;
            }

            foreach (var item in Subtitles)
            {
                item.IsSelected = false;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (IsCurrentPlayback(version))
            {
                logger.LogWarning("取消字幕失败：{ErrorType}", ex.GetType().Name);
                Window?.ShowTip("取消字幕失败，请重试。", InfoType.Error);
            }
        }
        finally
        {
            if (entered) _initializationGate.Release();
        }
    }

    private void ShowSubtitleFailure(MpvResult result, bool selecting)
    {
        logger.LogWarning("Subtitle selection failed: {Reason}", result.ErrorMessage);
        var message = !selecting ? "取消字幕失败，请重试。"
            : result.ErrorMessage?.Contains("timed out", StringComparison.Ordinal) == true ? "字幕加载超时，请重试。"
            : "字幕加载失败，请重试。";
        Window?.ShowTip(message, InfoType.Error);
    }

    private static string[] FindAnime4KShaders(Anime4KMode mode)
    {
        if (mode == Anime4KMode.None)
        {
            return [];
        }

        var assetsFolder = Path.Combine(Package.Current.InstalledPath, "Assets", "Anime4K");
        if (mode == Anime4KMode.LowA)
        {
            return [GetShaderPath("Anime4K_Clamp_Highlights.glsl"), GetShaderPath("Anime4K_Restore_CNN_M.glsl"), GetShaderPath("Anime4K_Upscale_CNN_x2_M.glsl"), GetShaderPath("Anime4K_AutoDownscalePre_x2.glsl"), GetShaderPath("Anime4K_AutoDownscalePre_x4.glsl"), GetShaderPath("Anime4K_Upscale_CNN_x2_S.glsl")];
        }
        else if (mode == Anime4KMode.LowB)
        {
            return [GetShaderPath("Anime4K_Clamp_Highlights.glsl"), GetShaderPath("Anime4K_Restore_CNN_Soft_M.glsl"), GetShaderPath("Anime4K_Upscale_CNN_x2_M.glsl"), GetShaderPath("Anime4K_AutoDownscalePre_x2.glsl"), GetShaderPath("Anime4K_AutoDownscalePre_x4.glsl"), GetShaderPath("Anime4K_Upscale_CNN_x2_S.glsl")];
        }
        else if (mode == Anime4KMode.LowC)
        {
            return [GetShaderPath("Anime4K_Clamp_Highlights.glsl"), GetShaderPath("Anime4K_Upscale_Denoise_CNN_x2_M.glsl"), GetShaderPath("Anime4K_AutoDownscalePre_x2.glsl"), GetShaderPath("Anime4K_AutoDownscalePre_x4.glsl"), GetShaderPath("Anime4K_Upscale_CNN_x2_S.glsl")];
        }
        else if (mode == Anime4KMode.LowAA)
        {
            return [GetShaderPath("Anime4K_Clamp_Highlights.glsl"), GetShaderPath("Anime4K_Restore_CNN_M.glsl"), GetShaderPath("Anime4K_Upscale_CNN_x2_M.glsl"), GetShaderPath("Anime4K_Restore_CNN_S.glsl"), GetShaderPath("Anime4K_AutoDownscalePre_x2.glsl"), GetShaderPath("Anime4K_AutoDownscalePre_x4.glsl"), GetShaderPath("Anime4K_Upscale_CNN_x2_S.glsl")];
        }
        else if (mode == Anime4KMode.LowBB)
        {
            return [GetShaderPath("Anime4K_Clamp_Highlights.glsl"), GetShaderPath("Anime4K_Restore_CNN_Soft_M.glsl"), GetShaderPath("Anime4K_Upscale_CNN_x2_M.glsl"), GetShaderPath("Anime4K_AutoDownscalePre_x2.glsl"), GetShaderPath("Anime4K_AutoDownscalePre_x4.glsl"), GetShaderPath("Anime4K_Restore_CNN_Soft_S.glsl"), GetShaderPath("Anime4K_Upscale_CNN_x2_S.glsl")];
        }
        else if (mode == Anime4KMode.LowCA)
        {
            return [GetShaderPath("Anime4K_Clamp_Highlights.glsl"), GetShaderPath("Anime4K_Upscale_Denoise_CNN_x2_M.glsl"), GetShaderPath("Anime4K_AutoDownscalePre_x2.glsl"), GetShaderPath("Anime4K_AutoDownscalePre_x4.glsl"), GetShaderPath("Anime4K_Restore_CNN_S.glsl"), GetShaderPath("Anime4K_Upscale_CNN_x2_S.glsl")];
        }
        else if (mode == Anime4KMode.HighA)
        {
            return [GetShaderPath("Anime4K_Clamp_Highlights.glsl"), GetShaderPath("Anime4K_Restore_CNN_VL.glsl"), GetShaderPath("Anime4K_Upscale_CNN_x2_VL.glsl"), GetShaderPath("Anime4K_AutoDownscalePre_x2.glsl"), GetShaderPath("Anime4K_AutoDownscalePre_x4.glsl"), GetShaderPath("Anime4K_Upscale_CNN_x2_M.glsl")];
        }
        else if (mode == Anime4KMode.HighB)
        {
            return [GetShaderPath("Anime4K_Clamp_Highlights.glsl"), GetShaderPath("Anime4K_Restore_CNN_Soft_VL.glsl"), GetShaderPath("Anime4K_Upscale_CNN_x2_VL.glsl"), GetShaderPath("Anime4K_AutoDownscalePre_x2.glsl"), GetShaderPath("Anime4K_AutoDownscalePre_x4.glsl"), GetShaderPath("Anime4K_Upscale_CNN_x2_M.glsl")];
        }
        else if (mode == Anime4KMode.HighC)
        {
            return [GetShaderPath("Anime4K_Clamp_Highlights.glsl"), GetShaderPath("Anime4K_Upscale_Denoise_CNN_x2_VL.glsl"), GetShaderPath("Anime4K_AutoDownscalePre_x2.glsl"), GetShaderPath("Anime4K_AutoDownscalePre_x4.glsl"), GetShaderPath("Anime4K_Upscale_CNN_x2_M.glsl")];
        }
        else if (mode == Anime4KMode.HighAA)
        {
            return [GetShaderPath("Anime4K_Clamp_Highlights.glsl"), GetShaderPath("Anime4K_Restore_CNN_VL.glsl"), GetShaderPath("Anime4K_Upscale_CNN_x2_VL.glsl"), GetShaderPath("Anime4K_Restore_CNN_M.glsl"), GetShaderPath("Anime4K_AutoDownscalePre_x2.glsl"), GetShaderPath("Anime4K_AutoDownscalePre_x4.glsl"), GetShaderPath("Anime4K_Upscale_CNN_x2_M.glsl")];
        }
        else if (mode == Anime4KMode.HighBB)
        {
            return [GetShaderPath("Anime4K_Clamp_Highlights.glsl"), GetShaderPath("Anime4K_Restore_CNN_Soft_VL.glsl"), GetShaderPath("Anime4K_Upscale_CNN_x2_VL.glsl"), GetShaderPath("Anime4K_AutoDownscalePre_x2.glsl"), GetShaderPath("Anime4K_AutoDownscalePre_x4.glsl"), GetShaderPath("Anime4K_Restore_CNN_Soft_M.glsl"), GetShaderPath("Anime4K_Upscale_CNN_x2_M.glsl")];
        }
        else if (mode == Anime4KMode.HighCA)
        {
            return [GetShaderPath("Anime4K_Clamp_Highlights.glsl"), GetShaderPath("Anime4K_Upscale_Denoise_CNN_x2_VL.glsl"), GetShaderPath("Anime4K_AutoDownscalePre_x2.glsl"), GetShaderPath("Anime4K_AutoDownscalePre_x4.glsl"), GetShaderPath("Anime4K_Restore_CNN_M.glsl"), GetShaderPath("Anime4K_Upscale_CNN_x2_M.glsl")];
        }

        return [];

        string GetShaderPath(string shaderName) => Path.Combine(assetsFolder, shaderName);
    }

    private static string[] FindArtCNNShaders(ArtCNNMode mode)
    {
        if (mode == ArtCNNMode.None)
        {
            return [];
        }

        var assetsFolder = Path.Combine(Package.Current.InstalledPath, "Assets", "ArtCNN");
        if (mode == ArtCNNMode.C4F16)
        {
            return [GetShaderPath("ArtCNN_C4F16.glsl")];
        }
        else if (mode == ArtCNNMode.C4F16DN)
        {
            return [GetShaderPath("ArtCNN_C4F16_DN.glsl")];
        }
        else if (mode == ArtCNNMode.C4F16DS)
        {
            return [GetShaderPath("ArtCNN_C4F16_DS.glsl")];
        }
        else if (mode == ArtCNNMode.C4F32)
        {
            return [GetShaderPath("ArtCNN_C4F32.glsl")];
        }
        else if (mode == ArtCNNMode.C4F32DN)
        {
            return [GetShaderPath("ArtCNN_C4F32_DN.glsl")];
        }
        else if (mode == ArtCNNMode.C4F32DS)
        {
            return [GetShaderPath("ArtCNN_C4F32_DS.glsl")];
        }
        else if (mode == ArtCNNMode.C4F32Ani4KI2)
        {
            return [GetShaderPath("Ani4Kv2_ArtCNN_C4F32_i2.glsl")];
        }
        else if (mode == ArtCNNMode.C4F32AniSDI4)
        {
            return [GetShaderPath("AniSD_ArtCNN_C4F32_i4.glsl")];
        }

        return [];
        string GetShaderPath(string shaderName) => Path.Combine(assetsFolder, shaderName);
    }

    private static string[] FindNnedi3Shaders(Nnedi3Mode mode)
    {
        if (mode == Nnedi3Mode.None)
        {
            return [];
        }

        var assetsFolder = Path.Combine(Package.Current.InstalledPath, "Assets", "nnedi3");
        var igvFolder = Path.Combine(Package.Current.InstalledPath, "Assets", "igv");

        if (mode == Nnedi3Mode.Basic)
        {
            return [GetShaderPath("nnedi3-nns32-win8x4.glsl"), GetIgvShaderPath("adaptive-sharpen_luma.glsl")];
        }
        else if (mode == Nnedi3Mode.Plus)
        {
            return [GetShaderPath("nnedi3-nns64-win8x4.glsl"), GetIgvShaderPath("adaptive-sharpen_luma.glsl")];
        }
        else if (mode == Nnedi3Mode.Pro)
        {
            return [GetShaderPath("nnedi3-nns128-win8x4.glsl"), GetIgvShaderPath("adaptive-sharpen_luma.glsl")];
        }
        else if (mode == Nnedi3Mode.ProMax)
        {
            return [GetShaderPath("nnedi3-nns256-win8x4.glsl"), GetIgvShaderPath("adaptive-sharpen_luma.glsl")];
        }

        return [];

        string GetShaderPath(string shaderName) => Path.Combine(assetsFolder, shaderName);
        string GetIgvShaderPath(string shaderName) => Path.Combine(igvFolder, shaderName);
    }

    private static string[] FindRavuShaders(RavuMode mode)
    {
        if (mode == RavuMode.None)
        {
            return [];
        }

        var assetsFolder = Path.Combine(Package.Current.InstalledPath, "Assets", "Ravu");

        if (mode == RavuMode.LiteArR2)
        {
            return [GetShaderPath("ravu-lite-ar-r2.hook")];
        }
        else if (mode == RavuMode.LiteArR3)
        {
            return [GetShaderPath("ravu-lite-ar-r3.hook")];
        }
        else if (mode == RavuMode.LiteArR4)
        {
            return [GetShaderPath("ravu-lite-ar-r4.hook")];
        }
        else if (mode == RavuMode.LiteR2)
        {
            return [GetShaderPath("ravu-lite-r2.hook")];
        }
        else if (mode == RavuMode.LiteR3)
        {
            return [GetShaderPath("ravu-lite-r3.hook")];
        }
        else if (mode == RavuMode.LiteR4)
        {
            return [GetShaderPath("ravu-lite-r4.hook")];
        }

        return [];

        string GetShaderPath(string shaderName) => Path.Combine(assetsFolder, shaderName);
    }

    private string[] GetCombinedShaders()
    {
        var shaders = new List<string>();
        shaders.AddRange(FindAnime4KShaders(Anime4KMode));
        shaders.AddRange(FindArtCNNShaders(ArtCNNMode));
        shaders.AddRange(FindRavuShaders(RavuMode));
        shaders.AddRange(FindNnedi3Shaders(Nnedi3Mode));
        return [.. shaders.Distinct()];
    }

    private void CheckClearShaderEnabled()
    {
        IsClearShaderEnabled = Anime4KMode != Anime4KMode.None ||
                                 ArtCNNMode != ArtCNNMode.None ||
                                 RavuMode != RavuMode.None ||
                                 Nnedi3Mode != Nnedi3Mode.None;
    }
}
