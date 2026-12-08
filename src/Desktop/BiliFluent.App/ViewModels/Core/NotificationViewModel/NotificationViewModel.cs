// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.Services.Notifications;
using BiliCopilot.UI.Toolkits;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Richasy.BiliKernel.Bili.Moment;
using Richasy.WinUIKernel.Share.ViewModels;
using Windows.UI.Notifications;
using Windows.UI.StartScreen;

namespace BiliCopilot.UI.ViewModels.Core;

/// <summary>
/// 通知视图模型.
/// </summary>
public sealed partial class NotificationViewModel : ViewModelBase
{
    /// <summary>
    /// Initializes a new instance of the <see cref="NotificationViewModel"/> class.
    /// </summary>
    public NotificationViewModel(
        IMomentDiscoveryService momentService,
        ILogger<NotificationViewModel> logger)
    {
        _momentService = momentService;
        _logger = logger;
    }

    [RelayCommand]
    private async Task TryStartAsync()
    {
        var isNotifyEnabled = SettingsToolkit.ReadLocalSetting(Models.Constants.SettingNames.IsNotificationEnabled, true);
        var isVideoNotifyEnabled = SettingsToolkit.ReadLocalSetting(Models.Constants.SettingNames.IsVideoMomentNotificationEnabled, true);
        _ = BackgroundNotificationRegistrar.SyncRegistrationAsync(isSignedIn: true);

        if (!isNotifyEnabled || !isVideoNotifyEnabled)
        {
            _timer?.Stop();
            return;
        }

        EnsureForegroundTimer();
        if (!_timer!.IsEnabled)
        {
            _timer.Start();
        }

        await InitializeCommand.ExecuteAsync(default);
        TrySendVideoMomentNotificationsCommand.Execute(default);
    }

    [RelayCommand]
    private void SetPollingEnabled(bool isEnabled)
    {
        _ = BackgroundNotificationRegistrar.SyncRegistrationAsync(isSignedIn: true);

        var videoEnabled = SettingsToolkit.ReadLocalSetting(Models.Constants.SettingNames.IsVideoMomentNotificationEnabled, true);
        var shouldPoll = isEnabled && videoEnabled;
        if (shouldPoll)
        {
            EnsureForegroundTimer();
            if (!_timer!.IsEnabled)
            {
                _timer.Start();
            }
        }
        else if (_timer is not null && _timer.IsEnabled)
        {
            _timer.Stop();
        }
    }

    [RelayCommand]
    private async Task SyncScheduleAsync()
    {
        var isNotifyEnabled = SettingsToolkit.ReadLocalSetting(Models.Constants.SettingNames.IsNotificationEnabled, true);
        var isVideoNotifyEnabled = SettingsToolkit.ReadLocalSetting(Models.Constants.SettingNames.IsVideoMomentNotificationEnabled, true);
        var interval = TimeSpan.FromMinutes(NotificationLocalSettings.ReadBackgroundNotificationIntervalMinutes());

        if (_timer is not null && _timer.Interval != interval)
        {
            _timer.Interval = interval;
        }

        if (isNotifyEnabled && isVideoNotifyEnabled)
        {
            EnsureForegroundTimer();
            if (!_timer!.IsEnabled)
            {
                _timer.Start();
            }
        }
        else if (_timer is not null && _timer.IsEnabled)
        {
            _timer.Stop();
        }

        _ = await BackgroundNotificationRegistrar.SyncRegistrationAsync(isSignedIn: true);
    }

    [RelayCommand]
    private async Task InitializeAsync()
    {
        var entry = (await Package.Current.GetAppListEntriesAsync()).First();
        _isTileSupport = StartScreenManager.GetDefault().SupportsAppListEntry(entry);

        if (_isTileSupport)
        {
            TileUpdateManager.CreateTileUpdaterForApplication().EnableNotificationQueue(true);
        }
    }

    private void EnsureForegroundTimer()
    {
        var interval = TimeSpan.FromMinutes(NotificationLocalSettings.ReadBackgroundNotificationIntervalMinutes());
        if (_timer is null)
        {
            _timer = new DispatcherTimer
            {
                Interval = interval,
            };
            _timer.Tick += OnTimerTick;
        }
        else if (_timer.Interval != interval)
        {
            _timer.Interval = interval;
        }
    }

    private void OnTimerTick(object? sender, object e)
        => TrySendVideoMomentNotificationsCommand.Execute(default);
}
