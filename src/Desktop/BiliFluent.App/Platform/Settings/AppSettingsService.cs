// Copyright (c) BiliFluent. All rights reserved.

using BiliCopilot.UI.Models.Constants;
using BiliCopilot.UI.Features.Playback;
using BiliCopilot.UI.Resolvers;
using BiliCopilot.UI.Services;
using Richasy.WinUIKernel.Share.Toolkits;

namespace BiliCopilot.UI.Platform.Settings;

internal sealed class AppSettingsService(ISettingsToolkit toolkit) : IAppSettingsService
{
    private readonly object _mpvProfileMigrationLock = new();

    public T ReadLocalSetting<T>(SettingNames settingName, T defaultValue)
        => ReadLocalSetting(settingName.ToString(), defaultValue);

    public T ReadLocalSetting<T>(string settingKey, T defaultValue)
        => toolkit.ReadLocalSetting(settingKey, defaultValue);

    public void WriteLocalSetting<T>(SettingNames settingName, T value)
    {
        var decodingChanged = settingName == SettingNames.PreferDecode && value is PreferDecodeType decode
            && toolkit.ReadLocalSetting(settingName.ToString(), PreferDecodeType.Auto) != decode;
        var profileChanged = settingName == SettingNames.MpvBuiltInProfile && value is MpvBuiltInProfile profile
            && toolkit.ReadLocalSetting(settingName.ToString(), MpvBuiltInProfile.Auto) != profile;

        WriteLocalSetting(settingName.ToString(), value);
        if (decodingChanged || profileChanged)
        {
            toolkit.DeleteLocalSetting(SettingNames.AdaptiveDeviceCapMemory.ToString());
            try
            {
                File.Delete(AdaptiveDeviceMemoryCoordinator.GetMemoryPath());
            }
            catch (Exception ex) when (ManagedTemporaryCache.IsAccessFailure(ex)) { }

            AdaptiveDeviceMemory.InvalidateSettings();
        }
    }

    public void WriteLocalSetting<T>(string settingKey, T value)
        => toolkit.WriteLocalSetting(settingKey, value);

    public void DeleteLocalSetting(SettingNames settingName)
        => toolkit.DeleteLocalSetting(settingName.ToString());

    public bool IsSettingKeyExist(SettingNames settingName)
        => toolkit.IsSettingKeyExist(settingName.ToString());

    public MpvBuiltInProfile ReadMpvBuiltInProfile()
    {
        lock (_mpvProfileMigrationLock)
        {
            var profile = ReadLocalSetting(SettingNames.MpvBuiltInProfile, MpvBuiltInProfile.Auto);
            if (!ReadLocalSetting(SettingNames.MpvBuiltInProfileAutoMigrated, false))
            {
                // Older versions persisted HighQuality even without an explicit user selection.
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
}
