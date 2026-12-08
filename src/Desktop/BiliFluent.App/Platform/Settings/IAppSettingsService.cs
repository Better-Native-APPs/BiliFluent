// Copyright (c) BiliFluent. All rights reserved.

using BiliCopilot.UI.Models.Constants;

namespace BiliCopilot.UI.Platform.Settings;

/// <summary>
/// Application settings with compatibility behavior for existing installations.
/// </summary>
public interface IAppSettingsService
{
    /// <summary>Reads a setting with the supplied default.</summary>
    T ReadLocalSetting<T>(SettingNames settingName, T defaultValue);

    /// <summary>Writes a setting and applies any compatibility side effects.</summary>
    void WriteLocalSetting<T>(SettingNames settingName, T value);

    /// <summary>Deletes a local setting.</summary>
    void DeleteLocalSetting(SettingNames settingName);

    /// <summary>Returns whether a local setting exists.</summary>
    bool IsSettingKeyExist(SettingNames settingName);

    /// <summary>Reads the mpv profile after applying the one-time migration.</summary>
    MpvBuiltInProfile ReadMpvBuiltInProfile();
}
