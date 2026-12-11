// Copyright (c) BiliFluent. All rights reserved.

using BiliCopilot.UI.Models.Constants;
using BiliCopilot.UI.Toolkits;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BiliCopilot.UI.ViewModels.View;

public sealed partial class SettingsPageViewModel
{
    [ObservableProperty]
    public partial int CardMiddleClickActionIndex { get; set; } = (int)CardMiddleClickAction.OpenInNewWindow;

    [ObservableProperty]
    public partial int StartupPageIndex { get; set; } = (int)StartupPageChoice.RememberLast;

    [ObservableProperty]
    public partial bool IsPlayerInformationVisible { get; set; } = true;

    [ObservableProperty]
    public partial bool IsPlayerCommentsVisible { get; set; } = true;

    [ObservableProperty]
    public partial bool IsPlayerRelatedVisible { get; set; } = true;

    private void LoadNavigationPreferences()
    {
        CardMiddleClickActionIndex = (int)CardMiddleClickPolicy.Resolve(
            SettingsToolkit.ReadLocalSetting(SettingNames.CardMiddleClickAction, (int)CardMiddleClickAction.OpenInNewWindow));
        StartupPageIndex = (int)StartupPagePolicy.Parse(
            SettingsToolkit.ReadLocalSetting(SettingNames.StartupPage, (int)StartupPageChoice.RememberLast));
        var hidden = PlayerSideSectionPolicy.Parse(SettingsToolkit.ReadLocalSetting(SettingNames.HiddenPlayerSideSections, 0));
        IsPlayerInformationVisible = PlayerSideSectionPolicy.IsVisible(hidden, PlayerSideSection.Information);
        IsPlayerCommentsVisible = PlayerSideSectionPolicy.IsVisible(hidden, PlayerSideSection.Comments);
        IsPlayerRelatedVisible = PlayerSideSectionPolicy.IsVisible(hidden, PlayerSideSection.Related);
    }

    partial void OnCardMiddleClickActionIndexChanged(int value)
    {
        if (_isInitialized && Enum.IsDefined((CardMiddleClickAction)value))
        {
            SettingsToolkit.WriteLocalSetting(SettingNames.CardMiddleClickAction, value);
        }
    }

    partial void OnStartupPageIndexChanged(int value)
    {
        if (_isInitialized && Enum.IsDefined((StartupPageChoice)value))
        {
            SettingsToolkit.WriteLocalSetting(SettingNames.StartupPage, value);
        }
    }

    partial void OnIsPlayerInformationVisibleChanged(bool value) => SavePlayerSectionVisibility(PlayerSideSection.Information, value);

    partial void OnIsPlayerCommentsVisibleChanged(bool value) => SavePlayerSectionVisibility(PlayerSideSection.Comments, value);

    partial void OnIsPlayerRelatedVisibleChanged(bool value) => SavePlayerSectionVisibility(PlayerSideSection.Related, value);

    private void SavePlayerSectionVisibility(PlayerSideSection section, bool isVisible)
    {
        if (!_isInitialized)
        {
            return;
        }

        var stored = SettingsToolkit.ReadLocalSetting(SettingNames.HiddenPlayerSideSections, 0);
        var hidden = PlayerSideSectionPolicy.SetVisibility((PlayerSideSection)stored, section, isVisible);
        SettingsToolkit.WriteLocalSetting(SettingNames.HiddenPlayerSideSections, (int)hidden);
    }
}
