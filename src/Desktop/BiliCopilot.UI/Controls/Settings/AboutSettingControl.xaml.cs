// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.Models.Constants;
using BiliCopilot.UI.Toolkits;
using Windows.Foundation.Metadata;
using Windows.Management.Deployment;

namespace BiliCopilot.UI.Controls.Settings;

/// <summary>
/// 关于设置控件，同时展示 Windows 应用安装程序自动更新状态.
/// </summary>
public sealed partial class AboutSettingControl : SettingsPageControlBase
{
    private const string EmptyLine = "\u200B";

    private static AppAutoUpdateStatus? _lastStatus;

    private int _refreshVersion;
    private bool _checkingUpdate;

    /// <summary>
    /// Initializes a new instance of the <see cref="AboutSettingControl"/> class.
    /// </summary>
    public AboutSettingControl()
    {
        InitializeComponent();
        if (_lastStatus is { } known)
        {
            ApplyStatus(known);
        }
        else
        {
            AutoUpdateStatusText.Text = EmptyLine;
        }

        Loaded += OnControlLoaded;
        Unloaded += OnControlUnloaded;
    }

    private enum AppAutoUpdateState
    {
        Unpackaged,
        NotRegistered,
        Active,
    }

    private sealed record AppAutoUpdateStatus(
        AppAutoUpdateState State,
        uint? HoursBetweenChecks,
        bool AutomaticBackgroundTask);

    private static AppAutoUpdateStatus QueryAppInstallerStatus()
    {
        Package currentPackage;
        try
        {
            currentPackage = Package.Current;
        }
        catch (Exception)
        {
            return new AppAutoUpdateStatus(AppAutoUpdateState.Unpackaged, null, false);
        }

        try
        {
            var packageManager = new PackageManager();
            var package = packageManager.FindPackageForUser(string.Empty, currentPackage.Id.FullName);
            var installerInfo = package?.GetAppInstallerInfo();
            if (installerInfo?.Uri is null)
            {
                return new AppAutoUpdateStatus(AppAutoUpdateState.NotRegistered, null, false);
            }

            uint? hours = null;
            var hasBackgroundTask = false;
            if (ApiInformation.IsPropertyPresent("Windows.ApplicationModel.AppInstallerInfo", "HoursBetweenUpdateChecks")
                && ApiInformation.IsPropertyPresent("Windows.ApplicationModel.AppInstallerInfo", "OnLaunch"))
            {
                try
                {
                    if (installerInfo.OnLaunch && installerInfo.HoursBetweenUpdateChecks > 0)
                    {
                        hours = installerInfo.HoursBetweenUpdateChecks;
                    }

                    if (ApiInformation.IsPropertyPresent("Windows.ApplicationModel.AppInstallerInfo", "AutomaticBackgroundTask"))
                    {
                        hasBackgroundTask = installerInfo.AutomaticBackgroundTask;
                    }
                }
                catch (Exception)
                {
                    hours = null;
                    hasBackgroundTask = false;
                }
            }

            return new AppAutoUpdateStatus(AppAutoUpdateState.Active, hours, hasBackgroundTask);
        }
        catch (Exception)
        {
            return new AppAutoUpdateStatus(AppAutoUpdateState.NotRegistered, null, false);
        }
    }

    private static string DescribeStatus(AppAutoUpdateStatus status)
        => status.State switch
        {
            AppAutoUpdateState.Active when status.HoursBetweenChecks is { } hours && status.AutomaticBackgroundTask
                => string.Format(ResourceToolkit.GetLocalizedString(StringNames.AppAutoUpdateActiveWithBackground), hours),
            AppAutoUpdateState.Active when status.HoursBetweenChecks is { } hours
                => string.Format(ResourceToolkit.GetLocalizedString(StringNames.AppAutoUpdateActiveWithSchedule), hours),
            AppAutoUpdateState.Active
                => ResourceToolkit.GetLocalizedString(StringNames.AppAutoUpdateActive),
            AppAutoUpdateState.Unpackaged
                => ResourceToolkit.GetLocalizedString(StringNames.AppAutoUpdateUnpackaged),
            _ => ResourceToolkit.GetLocalizedString(StringNames.AppAutoUpdateNotRegistered),
        };

    private void OnControlLoaded(object sender, RoutedEventArgs e)
        => _ = RefreshAutoUpdateStatusAsync();

    private void OnControlUnloaded(object sender, RoutedEventArgs e)
        => _refreshVersion++;

    private async Task RefreshAutoUpdateStatusAsync()
    {
        var version = ++_refreshVersion;
        var status = await Task.Run(QueryAppInstallerStatus);
        if (version != _refreshVersion || !IsLoaded)
        {
            return;
        }

        _lastStatus = status;
        if (!_checkingUpdate)
        {
            ApplyStatus(status);
        }
    }

    private void ApplyStatus(AppAutoUpdateStatus status)
    {
        AutoUpdateStatusText.Text = DescribeStatus(status);
        CheckUpdateButton.Visibility = status.State == AppAutoUpdateState.Active
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private async void OnCheckUpdateButtonClick(object sender, RoutedEventArgs e)
    {
        if (_checkingUpdate)
        {
            return;
        }

        _checkingUpdate = true;
        CheckUpdateButton.IsEnabled = false;
        AutoUpdateStatusText.Text = ResourceToolkit.GetLocalizedString(StringNames.AppAutoUpdateChecking);
        try
        {
            var result = await Package.Current.CheckUpdateAvailabilityAsync().AsTask();
            if (!IsLoaded)
            {
                return;
            }

            AutoUpdateStatusText.Text = result.Availability switch
            {
                PackageUpdateAvailability.NoUpdates => ResourceToolkit.GetLocalizedString(StringNames.AppAutoUpdateUpToDate),
                PackageUpdateAvailability.Available or PackageUpdateAvailability.Required => ResourceToolkit.GetLocalizedString(StringNames.AppAutoUpdateAvailable),
                _ => ResourceToolkit.GetLocalizedString(StringNames.AppAutoUpdateCheckFailed),
            };
        }
        catch (Exception)
        {
            if (IsLoaded)
            {
                AutoUpdateStatusText.Text = ResourceToolkit.GetLocalizedString(StringNames.AppAutoUpdateCheckFailed);
            }
        }
        finally
        {
            _checkingUpdate = false;
            CheckUpdateButton.IsEnabled = true;
        }
    }
}
