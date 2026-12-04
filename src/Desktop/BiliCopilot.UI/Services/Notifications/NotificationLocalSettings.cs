// Copyright (c) BiliFluent. All rights reserved.

using BiliCopilot.UI.Models.Constants;
using Microsoft.Windows.Storage;

namespace BiliCopilot.UI.Services.Notifications;

/// <summary>
/// Reads and writes notification settings directly from the app's packaged LocalSettings ("v1" container)
/// so both the main UI process and the headless background task share one consistent store.
/// </summary>
internal static class NotificationLocalSettings
{
    private const string ContainerName = "v1";
    private const string RegisteredIntervalKey = "BgNotifyRegisteredIntervalMinutes";

    public static bool ReadIsNotificationEnabled()
        => Read(SettingNames.IsNotificationEnabled.ToString(), true);

    public static bool ReadIsVideoMomentNotificationEnabled()
        => Read(SettingNames.IsVideoMomentNotificationEnabled.ToString(), true);

    public static bool ReadIsBackgroundNotificationEnabled()
        => Read(SettingNames.IsBackgroundNotificationEnabled.ToString(), true);

    public static int ReadBackgroundNotificationIntervalMinutes()
        => VideoMomentNotificationPolicy.NormalizeIntervalMinutes(
            Read(SettingNames.BackgroundNotificationIntervalMinutes.ToString(), VideoMomentNotificationPolicy.DefaultIntervalMinutes));

    public static bool ReadPauseOnBatterySaver()
        => Read(SettingNames.PauseBackgroundNotificationOnBatterySaver.ToString(), true);

    public static IReadOnlyList<string> ReadSeenMomentIds()
        => VideoMomentNotificationPolicy.ParseSeenMomentIds(
            Read(SettingNames.LastTenMomentIds.ToString(), string.Empty));

    public static void WriteSeenMomentIds(IReadOnlyList<string> ids)
        => Write(SettingNames.LastTenMomentIds.ToString(), VideoMomentNotificationPolicy.FormatSeenMomentIds(ids));

    public static int ReadRegisteredIntervalMinutes()
        => Read(RegisteredIntervalKey, 0);

    public static void WriteRegisteredIntervalMinutes(int minutes)
        => Write(RegisteredIntervalKey, minutes);

    public static void ClearRegisteredIntervalMinutes()
    {
        try
        {
            var values = GetContainer().Values;
            _ = values.Remove(RegisteredIntervalKey);
        }
        catch
        {
            // Ignore settings teardown errors.
        }
    }

    private static ApplicationDataContainer GetContainer()
        => ApplicationData.GetDefault().LocalSettings.CreateContainer(
            ContainerName,
            ApplicationDataCreateDisposition.Always);

    private static T Read<T>(string key, T defaultValue)
    {
        try
        {
            var values = GetContainer().Values;
            if (values.TryGetValue(key, out var raw) && raw is T typed)
            {
                return typed;
            }
        }
        catch
        {
            // Fall back to default value if packaged settings are momentarily unavailable.
        }

        return defaultValue;
    }

    private static void Write<T>(string key, T value)
    {
        var values = GetContainer().Values;
        values[key] = value!;
    }
}
