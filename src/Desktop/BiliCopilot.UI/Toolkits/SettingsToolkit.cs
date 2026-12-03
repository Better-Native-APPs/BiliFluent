// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.Models.Constants;
using BiliCopilot.UI.Resolvers;
using Richasy.WinUIKernel.Share.Toolkits;

namespace BiliCopilot.UI.Toolkits;

/// <summary>
/// Settings toolkit.
/// </summary>
internal sealed class SettingsToolkit : SharedSettingsToolkit
{
    private Microsoft.Windows.Storage.ApplicationDataContainer _settingContainer;

    /// <summary>
    /// Read local setting.
    /// </summary>
    /// <typeparam name="T">Type of read value.</typeparam>
    /// <param name="settingName">Setting name.</param>
    /// <param name="defaultValue">Default value provided when the setting does not exist.</param>
    /// <returns>Setting value obtained.</returns>
    public static T ReadLocalSetting<T>(SettingNames settingName, T defaultValue)
        => GlobalDependencies.Services.GetRequiredService<ISettingsToolkit>().ReadLocalSetting(settingName.ToString(), defaultValue);

    /// <summary>
    /// Write local setting.
    /// </summary>
    /// <typeparam name="T">Type of written value.</typeparam>
    /// <param name="settingName">Setting name.</param>
    /// <param name="value">Setting value.</param>
    public static void WriteLocalSetting<T>(SettingNames settingName, T value)
    {
        var toolkit = GlobalDependencies.Services.GetRequiredService<ISettingsToolkit>();
        var decodingChanged = settingName == SettingNames.PreferDecode && value is PreferDecodeType decode
            && toolkit.ReadLocalSetting(settingName.ToString(), PreferDecodeType.Auto) != decode;
        var profileChanged = settingName == SettingNames.MpvBuiltInProfile && value is MpvBuiltInProfile profile
            && toolkit.ReadLocalSetting(settingName.ToString(), MpvBuiltInProfile.Auto) != profile;
        if (decodingChanged || profileChanged)
        {
            toolkit.DeleteLocalSetting(SettingNames.AdaptiveDeviceCapMemory.ToString());
            AdaptiveDeviceMemory.InvalidateSettings();
        }
        toolkit.WriteLocalSetting(settingName.ToString(), value);
    }

    /// <summary>
    /// Delete local setting.
    /// </summary>
    /// <param name="settingName">Setting name.</param>
    public static void DeleteLocalSetting(SettingNames settingName)
        => GlobalDependencies.Services.GetRequiredService<ISettingsToolkit>().DeleteLocalSetting(settingName.ToString());

    /// <summary>
    /// Whether the setting to be read has been created locally.
    /// </summary>
    /// <param name="settingName">Setting name.</param>
    /// <returns><c>true</c> means the local setting exists, <c>false</c> means it does not exist.</returns>
    public static bool IsSettingKeyExist(SettingNames settingName)
        => GlobalDependencies.Services.GetRequiredService<ISettingsToolkit>().IsSettingKeyExist(settingName.ToString());

    // Older versions persisted HighQuality even without an explicit user selection.
    internal static MpvBuiltInProfile ReadMpvBuiltInProfile()
    {
        lock (_mpvProfileMigrationLock)
        {
            var profile = ReadLocalSetting(SettingNames.MpvBuiltInProfile, MpvBuiltInProfile.Auto);
            if (!ReadLocalSetting(SettingNames.MpvBuiltInProfileAutoMigrated, false))
            {
                if (profile == MpvBuiltInProfile.HighQuality)
                {
                    profile = MpvBuiltInProfile.Auto;
                    WriteLocalSetting(SettingNames.MpvBuiltInProfile, profile);
                }

                WriteLocalSetting(SettingNames.MpvBuiltInProfileAutoMigrated, true);
            }

            return profile;
        }
    }

    private static readonly object _mpvProfileMigrationLock = new();

    protected override Microsoft.Windows.Storage.ApplicationDataContainer GetSettingContainer()
    {
        if (_settingContainer != null)
        {
            return _settingContainer;
        }

        _settingContainer = Microsoft.Windows.Storage.ApplicationData.GetDefault().LocalSettings.CreateContainer("v1", Microsoft.Windows.Storage.ApplicationDataCreateDisposition.Always);
        return _settingContainer;
    }
}
