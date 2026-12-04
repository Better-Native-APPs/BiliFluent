// Copyright (c) BiliFluent. All rights reserved.

using Microsoft.Windows.AppNotifications;
using Serilog;
using Windows.ApplicationModel.Background;
using Windows.System.Power;
using WinAppSdkBackgroundTaskBuilder = Microsoft.Windows.ApplicationModel.Background.BackgroundTaskBuilder;

namespace BiliCopilot.UI.Services.Notifications;

internal readonly record struct NotificationSystemStatusSnapshot(
    AppNotificationSetting NotificationSetting,
    bool IsBackgroundAccessKnown,
    BackgroundAccessStatus BackgroundAccess,
    EnergySaverStatus EnergySaverStatus,
    bool IsTaskRegistered);

/// <summary>
/// Manages MSIX out-of-process COM background task registration and queries Windows notification/background policy state.
/// </summary>
internal static class BackgroundNotificationRegistrar
{
    public const string TaskName = "BiliFluent.VideoMomentBackgroundTask";

    private static readonly SemaphoreSlim SyncLock = new(1, 1);

    public static async Task<BackgroundAccessStatus> SyncRegistrationAsync(bool isSignedIn)
    {
        await SyncLock.WaitAsync().ConfigureAwait(false);
        try
        {
            var masterEnabled = NotificationLocalSettings.ReadIsNotificationEnabled();
            var videoEnabled = NotificationLocalSettings.ReadIsVideoMomentNotificationEnabled();
            var bgEnabled = NotificationLocalSettings.ReadIsBackgroundNotificationEnabled();
            var intervalMinutes = NotificationLocalSettings.ReadBackgroundNotificationIntervalMinutes();

            if (!isSignedIn || !masterEnabled || !videoEnabled || !bgEnabled)
            {
                var reason = !isSignedIn
                    ? "signed-out"
                    : !masterEnabled
                        ? "master-disabled"
                        : !videoEnabled
                            ? "video-disabled"
                            : "background-disabled";
                UnregisterCore(reason);
                return QueryAccessStatusSafe();
            }

            var access = BackgroundAccessStatus.Unspecified;
            try
            {
                access = await BackgroundExecutionManager.RequestAccessAsync();
            }
            catch (Exception ex)
            {
                Log.Warning("BgNotify | request-access failed ({ErrorType})", ex.GetType().Name);
                return BackgroundAccessStatus.Unspecified;
            }

            if (access is BackgroundAccessStatus.DeniedByUser or BackgroundAccessStatus.DeniedBySystemPolicy)
            {
                UnregisterCore($"denied-{access}");
                return access;
            }

            var existing = FindExistingTask();
            var registeredInterval = NotificationLocalSettings.ReadRegisteredIntervalMinutes();
            if (existing is not null && registeredInterval == intervalMinutes)
            {
                Log.Information("BgNotify | kept interval={Interval} access={Access}", intervalMinutes, access);
                return access;
            }

            if (existing is not null)
            {
                existing.Unregister(cancelTask: false);
            }

            var builder = new WinAppSdkBackgroundTaskBuilder
            {
                Name = TaskName,
            };
            builder.SetTaskEntryPointClsid(VideoMomentBackgroundTask.Clsid);
            builder.SetTrigger(new TimeTrigger((uint)intervalMinutes, oneShot: false));
            builder.AddCondition(new SystemCondition(SystemConditionType.InternetAvailable));
            _ = builder.Register();

            NotificationLocalSettings.WriteRegisteredIntervalMinutes(intervalMinutes);
            Log.Information("BgNotify | registered interval={Interval} access={Access}", intervalMinutes, access);
            return access;
        }
        catch (Exception ex)
        {
            Log.Warning("BgNotify | register failed ({ErrorType})", ex.GetType().Name);
            return QueryAccessStatusSafe();
        }
        finally
        {
            SyncLock.Release();
        }
    }

    public static void Unregister(string reason)
    {
        SyncLock.Wait();
        try
        {
            UnregisterCore(reason);
        }
        finally
        {
            SyncLock.Release();
        }
    }

    public static NotificationSystemStatusSnapshot QuerySystemStatus()
    {
        var notificationSetting = AppNotificationSetting.Enabled;
        try
        {
            notificationSetting = AppNotificationManager.Default.Setting;
        }
        catch
        {
            notificationSetting = AppNotificationSetting.Enabled;
        }

        var accessKnown = false;
        var access = BackgroundAccessStatus.Unspecified;
        try
        {
            access = BackgroundExecutionManager.GetAccessStatus();
            accessKnown = true;
        }
        catch
        {
            accessKnown = false;
        }

        var energySaver = EnergySaverStatus.Off;
        try
        {
            energySaver = PowerManager.EnergySaverStatus;
        }
        catch
        {
            energySaver = EnergySaverStatus.Off;
        }

        var isRegistered = FindExistingTask() is not null;
        return new NotificationSystemStatusSnapshot(
            notificationSetting,
            accessKnown,
            access,
            energySaver,
            isRegistered);
    }

    private static void UnregisterCore(string reason)
    {
        var removed = false;
        try
        {
            foreach (var entry in BackgroundTaskRegistration.AllTasks)
            {
                if (string.Equals(entry.Value.Name, TaskName, StringComparison.Ordinal))
                {
                    entry.Value.Unregister(cancelTask: false);
                    removed = true;
                }
            }
        }
        catch (Exception ex)
        {
            Log.Warning("BgNotify | unregister failed ({ErrorType})", ex.GetType().Name);
        }

        NotificationLocalSettings.ClearRegisteredIntervalMinutes();
        if (removed)
        {
            Log.Information("BgNotify | unregistered reason={Reason}", reason);
        }
    }

    private static IBackgroundTaskRegistration? FindExistingTask()
    {
        try
        {
            foreach (var entry in BackgroundTaskRegistration.AllTasks)
            {
                if (string.Equals(entry.Value.Name, TaskName, StringComparison.Ordinal))
                {
                    return entry.Value;
                }
            }
        }
        catch
        {
            // Ignore when running outside packaged context.
        }

        return null;
    }

    private static BackgroundAccessStatus QueryAccessStatusSafe()
    {
        try
        {
            return BackgroundExecutionManager.GetAccessStatus();
        }
        catch
        {
            return BackgroundAccessStatus.Unspecified;
        }
    }
}
