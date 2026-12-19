// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.Models.Constants;
using BiliCopilot.UI.Diagnostics;
using BiliCopilot.UI.Controls;
using BiliCopilot.UI.Features.Playback;
using BiliCopilot.UI.Services;
using BiliCopilot.UI.Services.Articles;
using BiliCopilot.UI.Pages;
using BiliCopilot.UI.Platform.Settings;
using BiliCopilot.UI.Resolvers;
using BiliCopilot.UI.Services.Favorites;
using BiliCopilot.UI.Services.Notifications;
using BiliCopilot.UI.Toolkits;
using BiliCopilot.UI.ViewModels.Core;
using CommunityToolkit.Mvvm.Input;
using Humanizer;
using Microsoft.Extensions.Logging;
using Richasy.BiliKernel.Models.Media;
using Richasy.MpvKernel;
using Richasy.MpvKernel.Core.Enums;
using Richasy.WinUIKernel.Share;
using Richasy.WinUIKernel.Share.Base;
using Richasy.WinUIKernel.Share.Toolkits;
using Richasy.WinUIKernel.Share.ViewModels;
using Windows.Storage;
using Windows.System;

namespace BiliCopilot.UI.ViewModels.View;

/// <summary>
/// 设置页面视图模型.
/// </summary>
public sealed partial class SettingsPageViewModel(
    IAppSettingsService appSettings,
    AppViewModel app,
    NavigationViewModel navigation,
    NotificationViewModel notifications,
    IAppToolkit appToolkit,
    IFileToolkit fileToolkit,
    IXamlRootProvider xamlRootProvider,
    IInvalidFavoriteRestoreService favoriteRestore,
    ILogger<SettingsPageViewModel> logger) : ViewModelBase
{
    private const long CacheSizeLifetimeMilliseconds = 30_000;
    private long _cacheSizeRefreshVersion;
    private long _cacheSizeLoadVersion;
    private long _cacheSizeValidUntil;
    private Task? _cacheSizeLoad;
    private int _cacheClearOperations;

    internal PlaybackRenderingPreferences ReadPlaybackRendering() => PlaybackRenderingPreferences.Read(appSettings);

    internal PlaybackRenderingPreferences SelectShaderMode(ShaderEnhancementMode mode)
        => PlaybackRenderingPreferences.SelectMode(appSettings, mode);

    internal void WriteShaderPreferences(PlaybackRenderingPreferences preferences)
        => preferences.WriteShaders(appSettings);

    internal void WriteHardwareVsr(VsrScale scale)
        => PlaybackRenderingPreferences.WriteHardwareVsr(appSettings, scale);

    internal async Task<(bool LowPower, HardwareVsrVendor Vendor)> GetRenderingCapabilitiesAsync()
    {
        var hasCustomConfig = PreferDecode == PreferDecodeType.Custom;
        var profile = MpvBuiltInProfile;
        var preferredAdapter = MpvGpuAdapterPolicy.SelectPreferredAdapterName(
            PreferDecode, hasCustomConfig, D3D11AdapterName, VulkanDeviceName);
        var selection = await DxgiRenderAdapterQuery.TryQueryAdapterAsync(preferredAdapter);
        var adapter = selection.Adapter;
        return (MpvRenderProfilePolicy.IsLowPowerForShaders(MpvRenderProfilePolicy.Decide(profile, adapter, hasCustomConfig), adapter),
            adapter.IsSoftware ? HardwareVsrVendor.Unknown : HardwareVsrPolicy.ResolveVendor(adapter.VendorId));
    }

    [RelayCommand]
    private void Initialize()
    {
        IsCommandDanmakuEnabled = appSettings.ReadLocalSetting(SettingNames.IsCommandDanmakuEnabled, true);
        IsHighEnergyBarVisible = appSettings.ReadLocalSetting(SettingNames.IsHighEnergyBarVisible, true);
        IsVolumeNormalizationEnabled = appSettings.ReadLocalSetting(SettingNames.IsVolumeNormalizationEnabled, false);
        RefreshDanmakuSettings();
        if (_isInitialized)
        {
            IsErrorTelemetryEnabled = appSettings.ReadLocalSetting(SettingNames.IsErrorTelemetryEnabled, false);
            return;
        }

        AppTheme = appSettings.ReadLocalSetting(SettingNames.AppTheme, ElementTheme.Default);
        CheckTheme();
        LogLevel = appSettings.ReadLocalSetting(SettingNames.MpvLogLevel, MpvLogLevel.Warn);
        AppLogLevel = AppLogLevelController.GetSelectedLevel();
        PerformanceSamplingEnabled = appSettings.ReadLocalSetting(SettingNames.PerformanceSamplingEnabled, false);
        IsErrorTelemetryEnabled = appSettings.ReadLocalSetting(SettingNames.IsErrorTelemetryEnabled, false);
        PlaybackStutterDiagnosticsEnabled = appSettings.ReadLocalSetting(SettingNames.PlaybackStutterDiagnosticsEnabled, false);
        DisableMpvCurlForDiagnostics = appSettings.ReadLocalSetting(SettingNames.DisableMpvCurlForDiagnostics, false);
        UseDisplaySyncForDiagnostics = appSettings.ReadLocalSetting(SettingNames.UseDisplaySyncForDiagnostics, false);
        HideMainWindowOnPlay = appSettings.ReadLocalSetting(SettingNames.HideMainWindowOnPlay, true);
        IsTopNavShown = appSettings.ReadLocalSetting(SettingNames.IsTopNavBarShown, true);
        VideoCardDensityIndex = (int)VideoCardDensityToolkit.Read();
        IsAutoPlayNextRecommendVideo = appSettings.ReadLocalSetting(SettingNames.AutoPlayNextRecommendVideo, false);
        PlayNextWithoutTip = appSettings.ReadLocalSetting(SettingNames.PlayNextWithoutTip, false);
        EndWithPlaylist = appSettings.ReadLocalSetting(SettingNames.EndWithPlaylist, true);
        IsCopyScreenshot = appSettings.ReadLocalSetting(SettingNames.CopyAfterScreenshot, true);
        IsOpenScreenshotFile = appSettings.ReadLocalSetting(SettingNames.OpenAfterScreenshot, true);
        PlayerSpeedEnhancement = appSettings.ReadLocalSetting(SettingNames.IsPlayerSpeedEnhancement, false);
        GlobalPlayerSpeed = appSettings.ReadLocalSetting(SettingNames.IsPlayerSpeedShare, true);
        HideWhenCloseWindow = appSettings.ReadLocalSetting(SettingNames.HideWhenCloseWindow, false);
        IsNotificationEnabled = appSettings.ReadLocalSetting(SettingNames.IsNotificationEnabled, true);
        IsVideoMomentNotificationEnabled = appSettings.ReadLocalSetting(SettingNames.IsVideoMomentNotificationEnabled, true);
        IsBackgroundNotificationEnabled = appSettings.ReadLocalSetting(SettingNames.IsBackgroundNotificationEnabled, true);
        var savedBgInterval = appSettings.ReadLocalSetting(SettingNames.BackgroundNotificationIntervalMinutes, VideoMomentNotificationPolicy.DefaultIntervalMinutes);
        BackgroundNotificationIntervalIndex = VideoMomentNotificationPolicy.GetIntervalIndex(savedBgInterval);
        PauseBackgroundNotificationOnBatterySaver = appSettings.ReadLocalSetting(SettingNames.PauseBackgroundNotificationOnBatterySaver, true);
        RefreshNotificationSystemStatus();
        NoP2P = appSettings.ReadLocalSetting(SettingNames.PlayWithoutP2P, false);
        PlayerDisplayModeCollection = Enum.GetValues<PlayerDisplayMode>().ToList();
        PreferCodecCollection = Enum.GetValues<PreferCodecType>().ToList();
        // "High" plays what "Auto" plays, so the list offers it only as "Auto".
        PreferQualityCollection = [
            PreferQualityType.Auto, PreferQualityType.UHD8K, PreferQualityType.DolbyVision, PreferQualityType.HDR,
            PreferQualityType.UHD, PreferQualityType.HD1080P60, PreferQualityType.HD1080PPlus, PreferQualityType.HD,
            PreferQualityType.HD720P60, PreferQualityType.HD720P, PreferQualityType.SD480P, PreferQualityType.SD360P, PreferQualityType.SD240P,
        ];
        PreferDecodeCollection = Enum.GetValues<PreferDecodeType>().ToList();
        MTCBehaviorCollection = Enum.GetValues<MTCBehavior>().ToList();
        DefaultPlayerDisplayMode = appSettings.ReadLocalSetting(SettingNames.DefaultPlayerDisplayMode, PlayerDisplayMode.Default);
        PreferCodec = appSettings.ReadLocalSetting(SettingNames.PreferCodec, PreferCodecType.H264);
        var preferQuality = appSettings.ReadLocalSetting(SettingNames.PreferQuality, PreferQualityType.Auto);
        PreferQuality = preferQuality == PreferQualityType.High ? PreferQualityType.Auto : preferQuality;
        HomeRecommendationFeedSourceCollection = [RecommendationFeedSource.Web, RecommendationFeedSource.App];
        HomeRecommendationFeedSource = appSettings.ReadLocalSetting(SettingNames.HomeRecommendationFeedSource, RecommendationFeedSource.Web);
        IsPopularNavVisible = appSettings.ReadLocalSetting($"Is{typeof(PopularPage).Name}Visible", true);
        IsMomentNavVisible = appSettings.ReadLocalSetting($"Is{typeof(MomentPage).Name}Visible", true);
        IsVideoNavVisible = appSettings.ReadLocalSetting($"Is{typeof(VideoPartitionPage).Name}Visible", true);
        IsLiveNavVisible = appSettings.ReadLocalSetting($"Is{typeof(LivePartitionPage).Name}Visible", true);
        IsAnimeNavVisible = appSettings.ReadLocalSetting($"Is{typeof(AnimePage).Name}Visible", true);
        IsCinemaNavVisible = appSettings.ReadLocalSetting($"Is{typeof(CinemaPage).Name}Visible", true);
        IsArticleNavVisible = appSettings.ReadLocalSetting($"Is{typeof(ArticlePartitionPage).Name}Visible", true);
        LoadNavigationPreferences();
        StepBackwardSecond = appSettings.ReadLocalSetting(SettingNames.StepBackwardSecond, 10d);
        StepForwardSecond = appSettings.ReadLocalSetting(SettingNames.StepForwardSecond, 30d);
        PreferAudioChannelLayout = appSettings.ReadLocalSetting(SettingNames.PreferAudioChannelLayout, Richasy.MpvKernel.Core.Enums.AudioChannelLayoutType.Auto);
        MpvBuiltInProfile = appSettings.ReadMpvBuiltInProfile();
        UseIntegrationWhenSinglePlayWindow = appSettings.ReadLocalSetting(SettingNames.UseIntegrationWhenSinglePlayWindow, true);
        MaxCacheSize = appSettings.ReadLocalSetting(SettingNames.MaxCacheSize, 64d); // Default to 64 MiB
        MaxBackCacheSize = appSettings.ReadLocalSetting(SettingNames.MaxBackCacheSize, Resolvers.PlaybackNetworkPolicy.DefaultBackCacheMebibytes);
        MaxCacheSeconds = appSettings.ReadLocalSetting(SettingNames.MaxCacheSeconds, 60d); // Default to 60 seconds
        HrSeek = appSettings.ReadLocalSetting(SettingNames.HrSeek, HrSeekType.Default);
        MaxVolume = appSettings.ReadLocalSetting(SettingNames.MaxVolume, 100d);
        AudioExclusiveEnabled = appSettings.ReadLocalSetting(SettingNames.AudioExclusiveEnabled, false);
        CacheOnDisk = appSettings.ReadLocalSetting(SettingNames.CacheOnDisk, false);
        var cacheDir = appSettings.ReadLocalSetting(SettingNames.CacheDir, string.Empty);
        HasCustomCacheDir = !string.IsNullOrEmpty(cacheDir);
        CacheDirDescription = string.IsNullOrEmpty(cacheDir) ? "--demuxer-cache-dir" : cacheDir;
        TempPlaybackRate = PlayerViewModel.ReadTemporaryAccelerationFactor();
        try
        {
            PreferDecode = appSettings.ReadLocalSetting(SettingNames.PreferDecode, PreferDecodeType.Auto);
        }
        catch (Exception)
        {
            appSettings.WriteLocalSetting(SettingNames.PreferDecode, PreferDecodeType.Auto);
            PreferDecode = PreferDecodeType.Auto;
        }

        MTCBehavior = appSettings.ReadLocalSetting(SettingNames.MTCBehavior, MTCBehavior.Automatic);
        BottomProgressVisible = appSettings.ReadLocalSetting(SettingNames.IsBottomProgressBarVisible, true);
        ShowSearchRecommend = appSettings.ReadLocalSetting(SettingNames.ShowSearchRecommend, true);
        RestoreInvalidFavoriteVideos = appSettings.ReadLocalSetting(SettingNames.RestoreInvalidFavoriteVideos, InvalidFavoriteRestoreService.DefaultRestoreEnabled);

        ScreenshotAction = appSettings.ReadLocalSetting(SettingNames.ScreenshotAction, ScreenshotAction.Open);
        var customScreenshotFolderPath = appSettings.ReadLocalSetting(SettingNames.CustomScreenshotFolderPath, string.Empty);
        if (string.IsNullOrEmpty(customScreenshotFolderPath) || !Directory.Exists(customScreenshotFolderPath))
        {
            ScreenshotFolderPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Bili screenshots");
        }
        else
        {
            ScreenshotFolderPath = customScreenshotFolderPath;
        }

        var copyrightTemplate = ResourceToolkit.GetLocalizedString(StringNames.Copyright);
        Copyright = string.Format(copyrightTemplate, 2026);
        PackageVersion = appToolkit.GetPackageVersion();
        CheckMpvConfigVisible();
        LoadCustomLibmpvSettings();
        if (GpuDevices.Count == 0)
        {
            GpuDevices.Add("Auto");
            foreach (var name in AppToolkit.GetGpuNames())
            {
                GpuDevices.Add(name);
            }

            var localD3D11Name = appSettings.ReadLocalSetting(SettingNames.D3D11AdapterName, "Auto")?.Trim();
            D3D11AdapterName = GpuDevices.FirstOrDefault(item => string.Equals(item, localD3D11Name, StringComparison.OrdinalIgnoreCase)) ?? "Auto";
            var localVulkanName = appSettings.ReadLocalSetting(SettingNames.VulkanDeviceName, "Auto")?.Trim();
            VulkanDeviceName = GpuDevices.FirstOrDefault(item => string.Equals(item, localVulkanName, StringComparison.OrdinalIgnoreCase)) ?? "Auto";
        }

        _isInitialized = true;
    }

    [RelayCommand]
    private async Task OpenMpvConfigInEditorAsync()
    {
        try
        {
            var path = await AppToolkit.EnsureMpvConfigExistAsync();
            var file = await StorageFile.GetFileFromPathAsync(path).AsTask();
            var isSuccess = await Launcher.LaunchFileAsync(file).AsTask();
            if (!isSuccess)
            {
                await AppToolkit.OpenAndSelectFileInExplorerAsync(file.Path, false);
            }

            var isFirstOpen = appSettings.ReadLocalSetting(SettingNames.FirstOpenMpvEditor, true);
            if (isFirstOpen)
            {
                var dialog = new ContentDialog
                {
                    Title = ResourceToolkit.GetLocalizedString(StringNames.Tip),
                    Content = ResourceToolkit.GetLocalizedString(StringNames.FirstOpenMpvConfigTip),
                    CloseButtonText = ResourceToolkit.GetLocalizedString(StringNames.Confirm),
                    DefaultButton = ContentDialogButton.Close,
                    XamlRoot = xamlRootProvider.XamlRoot,
                };

                await dialog.ShowAsync();
                appSettings.WriteLocalSetting(SettingNames.FirstOpenMpvEditor, false);
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "打开MPV配置文件失败");
            app.ShowTipCommand.Execute((ex.Message, InfoType.Error));
        }
    }

    [RelayCommand]
    private async Task ClearCacheAsync()
    {
        var dialog = new ContentDialog
        {
            Title = ResourceToolkit.GetLocalizedString(StringNames.ClearCache),
            Content = ResourceToolkit.GetLocalizedString(StringNames.ClearCacheTip),
            PrimaryButtonText = ResourceToolkit.GetLocalizedString(StringNames.Confirm),
            CloseButtonText = ResourceToolkit.GetLocalizedString(StringNames.Cancel),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = xamlRootProvider.XamlRoot,
        };
        var result = await dialog.ShowAsync();
        if (result == ContentDialogResult.Primary)
        {
            // Invalidate pending scans before deletion, not just when the next scan starts.
            InvalidateCacheSize();
            _cacheClearOperations++;
            try
            {
                await Task.Run(async () =>
                {
                    NativeCoverImageCache.Clear();
                    favoriteRestore.ClearCache();
                    await ArticleTempCache.Shared.ClearAsync().ConfigureAwait(false);
                    ManagedTemporaryCache.ClearDirectory(ManagedTemporaryCache.GetDirectory("InvalidFavoriteCache"));
                    ManagedTemporaryCache.ClearDirectory(AppLogLevelController.GetEffectiveLogDirectory(), unlockedOnly: true);
                });
            }
            finally
            {
                _cacheClearOperations--;
            }

            await LoadCacheSizeAsync();
        }
    }

    internal Task LoadCacheSizeAsync()
    {
        // These counters and bound properties are accessed only on the existing UI context.
        if (_cacheClearOperations > 0 || Environment.TickCount64 < _cacheSizeValidUntil)
        {
            return Task.CompletedTask;
        }

        if (_cacheSizeLoad is { IsCompleted: false } pending && _cacheSizeLoadVersion == _cacheSizeRefreshVersion)
        {
            return pending;
        }

        _cacheSizeLoadVersion = _cacheSizeRefreshVersion;
        return _cacheSizeLoad = CalculateCacheSizeAsync(_cacheSizeLoadVersion);
    }

    private void InvalidateCacheSize()
    {
        _cacheSizeRefreshVersion++;
        _cacheSizeValidUntil = 0;
    }

    private async Task CalculateCacheSizeAsync(long refreshVersion)
    {
        try
        {
            var size = await Task.Run(() =>
            {
                ManagedTemporaryCache.ClearLegacyImageCache();
                return ManagedTemporaryCache.CalculateSize(NativeCoverImageCache.CacheDirectory)
                    + ManagedTemporaryCache.CalculateSize(ManagedTemporaryCache.GetDirectory("InvalidFavoriteCache"))
                    + ManagedTemporaryCache.CalculateSize(ArticleTempCache.CacheDirectory)
                    + ManagedTemporaryCache.CalculateSize(AppLogLevelController.GetEffectiveLogDirectory(), unlockedOnly: true);
            });
            if (refreshVersion != _cacheSizeRefreshVersion)
            {
                return;
            }

            IsTotalImageCacheClearEnabled = size > 0;
            TotalImageCacheSize = size == 0
                ? ResourceToolkit.GetLocalizedString(StringNames.NoCache)
                : size.Bytes().Humanize();
            _cacheSizeValidUntil = Environment.TickCount64 + CacheSizeLifetimeMilliseconds;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "计算临时缓存大小失败");
            if (refreshVersion == _cacheSizeRefreshVersion)
            {
                // Keep the last displayed total; a failed scan is not an empty cache.
                app.ShowTipCommand.Execute((ex.Message, InfoType.Error));
            }
        }
    }

    private void LoadCustomLibmpvSettings()
    {
        var customLibmpvPath = appSettings.ReadLocalSetting(SettingNames.CustomLibmpvPath, string.Empty);
        var isValidMpvPath = !string.IsNullOrEmpty(customLibmpvPath) && File.Exists(customLibmpvPath);
        if (!isValidMpvPath && !string.IsNullOrEmpty(customLibmpvPath))
        {
            appSettings.DeleteLocalSetting(SettingNames.CustomLibmpvPath);
        }

        _initialCustomLibMpvPath = isValidMpvPath ? customLibmpvPath : ResourceToolkit.GetLocalizedString(StringNames.InternalLibMpv);
        CustomLibMpvPath = _initialCustomLibMpvPath;
        CanResetLibMpvPath = isValidMpvPath;
    }

    private void CheckRestartTip()
        => IsRestartTipShown = CustomLibMpvPath != _initialCustomLibMpvPath;

    [RelayCommand]
    private async Task SelectLibMpvFileAsync()
    {
        var file = await fileToolkit.PickFileAsync(".dll", app.ActivatedWindow);
        if (file is not null)
        {
            CustomLibMpvPath = file.Path;
            appSettings.WriteLocalSetting(SettingNames.CustomLibmpvPath, CustomLibMpvPath);
            CanResetLibMpvPath = true;
        }

        CheckRestartTip();
    }

    [RelayCommand]
    private void ResetLibMpvPath()
    {
        CustomLibMpvPath = ResourceToolkit.GetLocalizedString(StringNames.InternalLibMpv);
        appSettings.DeleteLocalSetting(SettingNames.CustomLibmpvPath);
        CanResetLibMpvPath = false;
        CheckRestartTip();
    }

    [RelayCommand]
    private async Task PickScreenshotFolderAsync()
    {
        var folder = await fileToolkit.PickFolderAsync(app.ActivatedWindow);
        if (folder != null)
        {
            appSettings.WriteLocalSetting(SettingNames.CustomScreenshotFolderPath, folder.Path);
            ScreenshotFolderPath = folder.Path;
        }
    }

    private void CheckMpvConfigVisible()
    {
        IsMpvCustomOptionVisible = PreferDecode == PreferDecodeType.Custom;
        if (IsMpvCustomOptionVisible)
        {
            IsMpvExtraSettingExpanded = false;
        }
    }

    private void CheckTheme()
    {
        AppThemeText = AppTheme switch
        {
            ElementTheme.Light => ResourceToolkit.GetLocalizedString(StringNames.LightTheme),
            ElementTheme.Dark => ResourceToolkit.GetLocalizedString(StringNames.DarkTheme),
            _ => ResourceToolkit.GetLocalizedString(StringNames.SystemDefault),
        };
    }

    private void WriteNavVisibleSetting(Type pageType, bool isVisible)
    {
        appSettings.WriteLocalSetting($"Is{pageType.Name}Visible", isVisible);
        navigation.SetNavItemVisibility(pageType, isVisible);
    }

    partial void OnAppThemeChanged(ElementTheme value)
    {
        appSettings.WriteLocalSetting(SettingNames.AppTheme, value);
        CheckTheme();
        app.ChangeThemeCommand.Execute(value);
    }

    partial void OnLogLevelChanged(MpvLogLevel value)
        => appSettings.WriteLocalSetting(SettingNames.MpvLogLevel, value);

    partial void OnAppLogLevelChanged(AppLogLevel value)
    {
        if (!_isInitialized) return;
        appSettings.WriteLocalSetting(SettingNames.AppLogLevel, value);
        AppLogLevelController.RefreshFromSettings();
    }

    partial void OnPerformanceSamplingEnabledChanged(bool value)
    {
        appSettings.WriteLocalSetting(SettingNames.PerformanceSamplingEnabled, value);
        AppLogLevelController.RefreshFromSettings();
        App.Current.RefreshProcessCpuDiagnostics();
    }

    partial void OnIsErrorTelemetryEnabledChanged(bool value)
    {
        if (!_isInitialized) return;
        appSettings.WriteLocalSetting(SettingNames.IsErrorTelemetryEnabled, value);
    }

    internal void SyncErrorTelemetrySetting(bool enabled)
    {
        if (_isInitialized && IsErrorTelemetryEnabled != enabled)
        {
            IsErrorTelemetryEnabled = enabled;
        }
    }

    partial void OnPlaybackStutterDiagnosticsEnabledChanged(bool value)
    {
        appSettings.WriteLocalSetting(SettingNames.PlaybackStutterDiagnosticsEnabled, value);
        AppLogLevelController.RefreshFromSettings();
        App.Current.UpdateProcessCpuStutterDiagnostics(value);
        foreach (var player in app.Players)
        {
            player.RefreshPlaybackDiagnostics();
        }
    }

    partial void OnDisableMpvCurlForDiagnosticsChanged(bool value)
        => appSettings.WriteLocalSetting(SettingNames.DisableMpvCurlForDiagnostics, value);

    partial void OnUseDisplaySyncForDiagnosticsChanged(bool value)
        => appSettings.WriteLocalSetting(SettingNames.UseDisplaySyncForDiagnostics, value);

    partial void OnIsCommandDanmakuEnabledChanged(bool value)
    {
        appSettings.WriteLocalSetting(SettingNames.IsCommandDanmakuEnabled, value);
        foreach (var player in app.Players) player.IsCommandDanmakuEnabled = value;
        if (app.EmbeddedPlayer is { } embedded) embedded.IsCommandDanmakuEnabled = value;
    }

    partial void OnIsHighEnergyBarVisibleChanged(bool value)
    {
        if (!_isInitialized) return;
        appSettings.WriteLocalSetting(SettingNames.IsHighEnergyBarVisible, value);
        foreach (var player in app.Players) player.IsHighEnergyBarVisible = value;
        if (app.EmbeddedPlayer is { } embedded) embedded.IsHighEnergyBarVisible = value;
    }

    partial void OnIsVolumeNormalizationEnabledChanged(bool value)
    {
        if (!_isInitialized) return;
        appSettings.WriteLocalSetting(SettingNames.IsVolumeNormalizationEnabled, value);
        foreach (var player in app.Players) player.IsVolumeNormalizationEnabled = value;
        if (app.EmbeddedPlayer is { } embedded) embedded.IsVolumeNormalizationEnabled = value;
    }

    partial void OnHideMainWindowOnPlayChanged(bool value)
        => appSettings.WriteLocalSetting(SettingNames.HideMainWindowOnPlay, value);

    partial void OnStepBackwardSecondChanged(double value)
        => appSettings.WriteLocalSetting(SettingNames.StepBackwardSecond, value);

    partial void OnStepForwardSecondChanged(double value)
        => appSettings.WriteLocalSetting(SettingNames.StepForwardSecond, value);

    partial void OnMaxCacheSizeChanged(double value)
        => appSettings.WriteLocalSetting(SettingNames.MaxCacheSize, value);

    partial void OnMaxCacheSecondsChanged(double value)
        => appSettings.WriteLocalSetting(SettingNames.MaxCacheSeconds, value);

    partial void OnMpvBuiltInProfileChanged(MpvBuiltInProfile value)
    {
        if (_isInitialized)
        {
            appSettings.WriteLocalSetting(SettingNames.MpvBuiltInProfile, value);
        }
    }

    partial void OnHrSeekChanged(HrSeekType value)
        => appSettings.WriteLocalSetting(SettingNames.HrSeek, value);

    partial void OnUseIntegrationWhenSinglePlayWindowChanged(bool value)
        => appSettings.WriteLocalSetting(SettingNames.UseIntegrationWhenSinglePlayWindow, value);

    partial void OnPreferAudioChannelLayoutChanged(AudioChannelLayoutType value)
        => appSettings.WriteLocalSetting(SettingNames.PreferAudioChannelLayout, value);

    partial void OnDefaultPlayerDisplayModeChanged(PlayerDisplayMode value)
        => appSettings.WriteLocalSetting(SettingNames.DefaultPlayerDisplayMode, value);

    partial void OnPreferCodecChanged(PreferCodecType value)
        => appSettings.WriteLocalSetting(SettingNames.PreferCodec, value);

    partial void OnPreferDecodeChanged(PreferDecodeType value)
    {
        appSettings.WriteLocalSetting(SettingNames.PreferDecode, value);
        CheckMpvConfigVisible();
    }

    partial void OnIsCopyScreenshotChanged(bool value)
        => appSettings.WriteLocalSetting(SettingNames.CopyAfterScreenshot, value);

    partial void OnIsOpenScreenshotFileChanged(bool value)
        => appSettings.WriteLocalSetting(SettingNames.OpenAfterScreenshot, value);

    partial void OnPlayerSpeedEnhancementChanged(bool value)
        => appSettings.WriteLocalSetting(SettingNames.IsPlayerSpeedEnhancement, value);

    partial void OnGlobalPlayerSpeedChanged(bool value)
    {
        if (!value)
        {
            appSettings.WriteLocalSetting(SettingNames.PlayerSpeed, 1.0d);
        }

        appSettings.WriteLocalSetting(SettingNames.IsPlayerSpeedShare, value);
    }

    partial void OnIsAutoPlayNextRecommendVideoChanged(bool value)
        => appSettings.WriteLocalSetting(SettingNames.AutoPlayNextRecommendVideo, value);

    partial void OnPreferQualityChanged(PreferQualityType value)
    {
        var saved = appSettings.ReadLocalSetting(SettingNames.PreferQuality, PreferQualityType.Auto);
        if (saved == value || (saved == PreferQualityType.High && value == PreferQualityType.Auto))
        {
            // Loading the page is not a change.
            return;
        }

        appSettings.WriteLocalSetting(SettingNames.PreferQuality, value);

        // A new preference takes effect at once: a quality chosen by hand in the player no longer overrides it.
        appSettings.DeleteLocalSetting(SettingNames.ManualVideoQuality);
    }

    partial void OnHideWhenCloseWindowChanged(bool value)
        => appSettings.WriteLocalSetting(SettingNames.HideWhenCloseWindow, value);

    partial void OnIsNotificationEnabledChanged(bool value)
    {
        appSettings.WriteLocalSetting(SettingNames.IsNotificationEnabled, value);
        if (_isInitialized)
        {
            notifications.SetPollingEnabledCommand.Execute(value);
            _ = SyncBackgroundNotificationAndRefreshStatusAsync();
        }
    }

    partial void OnIsVideoMomentNotificationEnabledChanged(bool value)
    {
        appSettings.WriteLocalSetting(SettingNames.IsVideoMomentNotificationEnabled, value);
        if (_isInitialized)
        {
            _ = SyncBackgroundNotificationAndRefreshStatusAsync();
        }
    }

    partial void OnIsBackgroundNotificationEnabledChanged(bool value)
    {
        appSettings.WriteLocalSetting(SettingNames.IsBackgroundNotificationEnabled, value);
        if (_isInitialized)
        {
            _ = SyncBackgroundNotificationAndRefreshStatusAsync();
        }
    }

    partial void OnBackgroundNotificationIntervalIndexChanged(int value)
    {
        var minutes = VideoMomentNotificationPolicy.GetIntervalByIndex(value);
        appSettings.WriteLocalSetting(SettingNames.BackgroundNotificationIntervalMinutes, minutes);
        if (_isInitialized)
        {
            _ = SyncBackgroundNotificationAndRefreshStatusAsync();
        }
    }

    partial void OnPauseBackgroundNotificationOnBatterySaverChanged(bool value)
    {
        appSettings.WriteLocalSetting(SettingNames.PauseBackgroundNotificationOnBatterySaver, value);
        if (_isInitialized)
        {
            RefreshNotificationSystemStatus();
        }
    }

    [RelayCommand]
    private void RefreshNotificationSystemStatus()
    {
        var snapshot = BackgroundNotificationRegistrar.QuerySystemStatus();
        var interval = VideoMomentNotificationPolicy.GetIntervalByIndex(BackgroundNotificationIntervalIndex);
        var health = VideoMomentNotificationPolicy.EvaluateSystemHealth(new NotificationSystemPolicyInput(
            IsNotificationEnabled: IsNotificationEnabled,
            IsVideoMomentNotificationEnabled: IsVideoMomentNotificationEnabled,
            IsBackgroundNotificationEnabled: IsBackgroundNotificationEnabled,
            PauseOnBatterySaver: PauseBackgroundNotificationOnBatterySaver,
            IntervalMinutes: interval,
            IsWindowsNotificationsAllowed: snapshot.NotificationSetting == Microsoft.Windows.AppNotifications.AppNotificationSetting.Enabled,
            IsWindowsBackgroundKnown: snapshot.IsBackgroundAccessKnown,
            IsWindowsBackgroundDenied: snapshot.BackgroundAccess is Windows.ApplicationModel.Background.BackgroundAccessStatus.DeniedByUser or Windows.ApplicationModel.Background.BackgroundAccessStatus.DeniedBySystemPolicy,
            IsWindowsBackgroundAlwaysAllowed: snapshot.BackgroundAccess == Windows.ApplicationModel.Background.BackgroundAccessStatus.AlwaysAllowed,
            IsEnergySaverOn: snapshot.EnergySaverStatus == Windows.System.Power.EnergySaverStatus.On));

        NotificationSystemStatusText = health switch
        {
            NotificationSystemHealth.DisabledByApp => ResourceToolkit.GetLocalizedString(StringNames.NotificationStatusDisabledByApp),
            NotificationSystemHealth.ForegroundOnly => ResourceToolkit.GetLocalizedString(StringNames.NotificationStatusForegroundOnly),
            NotificationSystemHealth.DeniedBySystemNotifications => ResourceToolkit.GetLocalizedString(StringNames.NotificationStatusDeniedBySystemNotifications),
            NotificationSystemHealth.DeniedBySystemBackground => ResourceToolkit.GetLocalizedString(StringNames.NotificationStatusDeniedBySystemBackground),
            NotificationSystemHealth.PausedByBatterySaver => ResourceToolkit.GetLocalizedString(StringNames.NotificationStatusPausedByBatterySaver),
            NotificationSystemHealth.ReadyAlwaysAllowed => ResourceToolkit.GetLocalizedString(StringNames.NotificationStatusReadyAlwaysAllowed),
            NotificationSystemHealth.ReadySystemManaged => ResourceToolkit.GetLocalizedString(StringNames.NotificationStatusReadySystemManaged),
            _ => ResourceToolkit.GetLocalizedString(StringNames.NotificationStatusUnknown),
        };
    }

    [RelayCommand]
    private async Task OpenSystemNotificationSettingsAsync()
    {
        _ = await Launcher.LaunchUriAsync(new Uri("ms-settings:notifications"));
    }

    [RelayCommand]
    private async Task OpenSystemBackgroundSettingsAsync()
    {
        var opened = await Launcher.LaunchUriAsync(new Uri("ms-settings:appsfeatures-app"));
        if (!opened)
        {
            _ = await Launcher.LaunchUriAsync(new Uri("ms-settings:powersleep"));
        }
    }

    private async Task SyncBackgroundNotificationAndRefreshStatusAsync()
    {
        await notifications.SyncScheduleCommand.ExecuteAsync(default);
        RefreshNotificationSystemStatus();
    }

    partial void OnBottomProgressVisibleChanged(bool value)
        => appSettings.WriteLocalSetting(SettingNames.IsBottomProgressBarVisible, value);

    partial void OnNoP2PChanged(bool value)
        => appSettings.WriteLocalSetting(SettingNames.PlayWithoutP2P, value);

    partial void OnPlayNextWithoutTipChanged(bool value)
        => appSettings.WriteLocalSetting(SettingNames.PlayNextWithoutTip, value);

    partial void OnIsTopNavShownChanged(bool value)
    {
        appSettings.WriteLocalSetting(SettingNames.IsTopNavBarShown, value);
        navigation.IsTopNavBarShown = value;
    }

    partial void OnVideoCardDensityIndexChanged(int value)
    {
        var density = (VideoCardDensity)value;
        if (!VideoCardDensityToolkit.IsSupported(density) || density == VideoCardDensityToolkit.Read()) return;

        appSettings.WriteLocalSetting(SettingNames.VideoCardDensity, value);
        VideoCardDensityToolkit.Apply(density);
    }

    partial void OnMTCBehaviorChanged(MTCBehavior value)
        => appSettings.WriteLocalSetting(SettingNames.MTCBehavior, value);

    partial void OnShowSearchRecommendChanged(bool value)
        => appSettings.WriteLocalSetting(SettingNames.ShowSearchRecommend, value);

    partial void OnRestoreInvalidFavoriteVideosChanged(bool value)
    {
        appSettings.WriteLocalSetting(SettingNames.RestoreInvalidFavoriteVideos, value);
        if (!value && _isInitialized)
        {
            favoriteRestore.ClearCache();
            InvalidateCacheSize();
        }
    }

    partial void OnHomeRecommendationFeedSourceChanged(RecommendationFeedSource value)
        => appSettings.WriteLocalSetting(SettingNames.HomeRecommendationFeedSource, value);

    partial void OnIsPopularNavVisibleChanged(bool value)
        => WriteNavVisibleSetting(typeof(PopularPage), value);

    partial void OnIsMomentNavVisibleChanged(bool value)
        => WriteNavVisibleSetting(typeof(MomentPage), value);

    partial void OnIsVideoNavVisibleChanged(bool value)
        => WriteNavVisibleSetting(typeof(VideoPartitionPage), value);

    partial void OnIsLiveNavVisibleChanged(bool value)
        => WriteNavVisibleSetting(typeof(LivePartitionPage), value);

    partial void OnIsAnimeNavVisibleChanged(bool value)
        => WriteNavVisibleSetting(typeof(AnimePage), value);

    partial void OnIsCinemaNavVisibleChanged(bool value)
        => WriteNavVisibleSetting(typeof(CinemaPage), value);

    partial void OnIsArticleNavVisibleChanged(bool value)
        => WriteNavVisibleSetting(typeof(ArticlePartitionPage), value);

    partial void OnScreenshotActionChanged(ScreenshotAction value)
        => appSettings.WriteLocalSetting(SettingNames.ScreenshotAction, value);

    partial void OnScreenshotFolderPathChanged(string? value)
        => appSettings.WriteLocalSetting(SettingNames.CustomScreenshotFolderPath, value ?? string.Empty);

    partial void OnMaxVolumeChanged(double value)
        => appSettings.WriteLocalSetting(SettingNames.MaxVolume, value);

    partial void OnAudioExclusiveEnabledChanged(bool value)
        => appSettings.WriteLocalSetting(SettingNames.AudioExclusiveEnabled, value);

    partial void OnMaxBackCacheSizeChanged(double value)
    {
        if (double.IsNaN(value))
        {
            return;
        }

        appSettings.WriteLocalSetting(SettingNames.MaxBackCacheSize, value);
    }

    partial void OnCacheOnDiskChanged(bool value)
        => appSettings.WriteLocalSetting(SettingNames.CacheOnDisk, value);

    partial void OnTempPlaybackRateChanged(double value)
        => PlayerViewModel.WriteTemporaryAccelerationFactor(value);

    partial void OnD3D11AdapterNameChanged(string value)
    {
        if (!_isInitialized)
        {
            return;
        }

        appSettings.WriteLocalSetting(SettingNames.D3D11AdapterName, string.IsNullOrWhiteSpace(value) ? "Auto" : value.Trim());
    }

    partial void OnVulkanDeviceNameChanged(string value)
    {
        if (!_isInitialized)
        {
            return;
        }

        appSettings.WriteLocalSetting(SettingNames.VulkanDeviceName, string.IsNullOrWhiteSpace(value) ? "Auto" : value.Trim());
    }
}
