// Copyright (c) BiliFluent. All rights reserved.

using BiliCopilot.UI.Controls.Danmaku;
using BiliCopilot.UI.Models.Constants;
using BiliCopilot.UI.Toolkits;
using BiliCopilot.UI.ViewModels.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Richasy.WinUIKernel.Share.Toolkits;

namespace BiliCopilot.UI.ViewModels.View;

public sealed partial class SettingsPageViewModel
{
    private const string LegacyDefaultDanmakuFontFamily = "Segoe UI";
    private const string HoverActionsSettingKey = "IsDanmakuHoverActionsEnabled";
    private const string AdvancedDanmakuSettingKey = "IsAdvancedDanmakuEnabled";

    private bool _isDanmakuSettingsLoaded;
    private bool _isSyncingDanmakuSettings;

    [ObservableProperty]
    public partial bool IsShowDanmaku { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDanmakuHoverActionsAvailable))]
    public partial DanmakuRendererType DanmakuRenderer { get; set; } = DanmakuRendererType.Auto;

    public bool IsDanmakuHoverActionsAvailable => DanmakuRenderer != DanmakuRendererType.Mpv;

    [ObservableProperty]
    public partial string DanmakuFontFamily { get; set; } = DanmakuRenderViewModel.DefaultDanmakuFontFamily;

    [ObservableProperty]
    public partial IReadOnlyList<SystemFont> DanmakuFonts { get; set; } = [];

    [ObservableProperty]
    public partial bool IsDanmakuBold { get; set; } = true;

    [ObservableProperty]
    public partial double DanmakuOpacity { get; set; } = 0.8;

    [ObservableProperty]
    public partial double DanmakuFontSize { get; set; } = 1.2;

    [ObservableProperty]
    public partial double DanmakuArea { get; set; } = 1.0;

    [ObservableProperty]
    public partial double DanmakuSpeed { get; set; } = 1.2;

    [ObservableProperty]
    public partial double DanmakuOutlineSize { get; set; } = 1.0;

    [ObservableProperty]
    public partial int DanmakuBlockLevel { get; set; }

    [ObservableProperty]
    public partial bool IsRollingDanmakuEnabled { get; set; } = true;

    [ObservableProperty]
    public partial bool IsTopDanmakuEnabled { get; set; } = true;

    [ObservableProperty]
    public partial bool IsBottomDanmakuEnabled { get; set; } = true;

    [ObservableProperty]
    public partial bool IsAdvancedDanmakuEnabled { get; set; } = true;

    [ObservableProperty]
    public partial bool IsDanmakuHoverActionsEnabled { get; set; } = true;

    internal void RefreshDanmakuSettings()
    {
        _isSyncingDanmakuSettings = true;
        try
        {
            if (!SettingsToolkit.ReadLocalSetting(SettingNames.DanmakuRendererAutoMigrated, false))
            {
                SettingsToolkit.WriteLocalSetting(SettingNames.DanmakuRenderer, DanmakuRendererType.Auto);
                SettingsToolkit.WriteLocalSetting(SettingNames.DanmakuRendererAutoMigrated, true);
            }

            if (!SettingsToolkit.ReadLocalSetting(SettingNames.DanmakuDefaultFontMigrated, false))
            {
                if (SettingsToolkit.ReadLocalSetting(SettingNames.DanmakuFontFamily, DanmakuRenderViewModel.DefaultDanmakuFontFamily) == LegacyDefaultDanmakuFontFamily)
                {
                    SettingsToolkit.WriteLocalSetting(SettingNames.DanmakuFontFamily, DanmakuRenderViewModel.DefaultDanmakuFontFamily);
                }

                SettingsToolkit.WriteLocalSetting(SettingNames.DanmakuDefaultFontMigrated, true);
            }

            IsShowDanmaku = SettingsToolkit.ReadLocalSetting(SettingNames.IsShowDanmaku, true);
            var renderer = SettingsToolkit.ReadLocalSetting(SettingNames.DanmakuRenderer, DanmakuRendererType.Auto);
            DanmakuRenderer = renderer is DanmakuRendererType.Auto or DanmakuRendererType.Composition
                or DanmakuRendererType.Win2D or DanmakuRendererType.Mpv ? renderer : DanmakuRendererType.Win2D;

            var font = SettingsToolkit.ReadLocalSetting(SettingNames.DanmakuFontFamily, DanmakuRenderViewModel.DefaultDanmakuFontFamily);
            DanmakuFontFamily = string.IsNullOrWhiteSpace(font) ? DanmakuRenderViewModel.DefaultDanmakuFontFamily : font;
            IsDanmakuBold = SettingsToolkit.ReadLocalSetting(SettingNames.IsDanmakuBold, true);
            DanmakuOpacity = Math.Clamp(SettingsToolkit.ReadLocalSetting(SettingNames.DanmakuOpacity, 0.8), 0.0, 1.0);
            DanmakuFontSize = Math.Clamp(SettingsToolkit.ReadLocalSetting(SettingNames.DanmakuFontSize, 1.2d), 0.5, 2.5);
            DanmakuArea = Math.Clamp(SettingsToolkit.ReadLocalSetting(SettingNames.DanmakuArea, 1.0d), 0.05, 1.0);
            DanmakuSpeed = Math.Clamp(SettingsToolkit.ReadLocalSetting(SettingNames.DanmakuSpeed, 1.2d), 0.1, 2.0);
            DanmakuOutlineSize = Math.Clamp(SettingsToolkit.ReadLocalSetting(SettingNames.DanmakuOutlineSize, 1.0d), 0.1, 10.0);
            DanmakuBlockLevel = DanmakuFilterSettings.BlockLevel;
            IsRollingDanmakuEnabled = SettingsToolkit.ReadLocalSetting(SettingNames.IsRollingDanmakuEnabled, true);
            IsTopDanmakuEnabled = SettingsToolkit.ReadLocalSetting(SettingNames.IsTopDanmakuEnabled, true);
            IsBottomDanmakuEnabled = SettingsToolkit.ReadLocalSetting(SettingNames.IsBottomDanmakuEnabled, true);

            var toolkit = this.Get<ISettingsToolkit>();
            IsAdvancedDanmakuEnabled = toolkit.ReadLocalSetting(AdvancedDanmakuSettingKey, true);
            IsDanmakuHoverActionsEnabled = toolkit.ReadLocalSetting(HoverActionsSettingKey, true);
            _isDanmakuSettingsLoaded = true;
        }
        finally
        {
            _isSyncingDanmakuSettings = false;
        }
    }

    internal void SyncDanmakuBlockLevelFromFilter()
    {
        var level = DanmakuFilterSettings.BlockLevel;
        if (DanmakuBlockLevel == level) return;

        _isSyncingDanmakuSettings = true;
        try
        {
            DanmakuBlockLevel = level;
        }
        finally
        {
            _isSyncingDanmakuSettings = false;
        }
    }

    [RelayCommand]
    private async Task LoadDanmakuFontsAsync()
    {
        if (DanmakuFonts.Count > 0)
        {
            return;
        }

        IReadOnlyList<SystemFont> fonts;
        try
        {
            fonts = await DanmakuFontCatalog.LoadAsync();
        }
        catch (Exception ex)
        {
            this.Get<ILogger<SettingsPageViewModel>>().LogError(ex, "Failed to load system fonts for danmaku settings.");
            return;
        }

        DanmakuFonts = fonts;
        if (DanmakuFontCatalog.Find(fonts, DanmakuFontFamily) is null)
        {
            DanmakuFontFamily = DanmakuRenderViewModel.DefaultDanmakuFontFamily;
        }
    }

    private void ApplyToActiveDanmakuPlayers(Action<DanmakuRenderViewModel> apply)
    {
        var app = this.Get<AppViewModel>();
        foreach (var player in app.Players)
        {
            apply(player.Danmaku);
        }

        if (app.EmbeddedPlayer is { } embedded)
        {
            apply(embedded.Danmaku);
        }
    }

    partial void OnIsShowDanmakuChanged(bool value)
    {
        if (_isSyncingDanmakuSettings || !_isDanmakuSettingsLoaded) return;
        SettingsToolkit.WriteLocalSetting(SettingNames.IsShowDanmaku, value);
        ApplyToActiveDanmakuPlayers(d => { if (d.IsShowDanmaku != value) d.IsShowDanmaku = value; });
    }

    partial void OnDanmakuRendererChanged(DanmakuRendererType value)
    {
        if (_isSyncingDanmakuSettings || !_isDanmakuSettingsLoaded) return;
        SettingsToolkit.WriteLocalSetting(SettingNames.DanmakuRenderer, value);
        ApplyToActiveDanmakuPlayers(d => { if (d.Renderer != value) d.Renderer = value; });
    }

    partial void OnDanmakuFontFamilyChanged(string value)
    {
        if (_isSyncingDanmakuSettings || !_isDanmakuSettingsLoaded || string.IsNullOrWhiteSpace(value)) return;
        SettingsToolkit.WriteLocalSetting(SettingNames.DanmakuFontFamily, value);
        ApplyToActiveDanmakuPlayers(d => { if (!string.Equals(d.DanmakuFontFamily, value, StringComparison.Ordinal)) d.DanmakuFontFamily = value; });
    }

    partial void OnIsDanmakuBoldChanged(bool value)
    {
        if (_isSyncingDanmakuSettings || !_isDanmakuSettingsLoaded) return;
        SettingsToolkit.WriteLocalSetting(SettingNames.IsDanmakuBold, value);
        ApplyToActiveDanmakuPlayers(d => { if (d.IsDanmakuBold != value) d.IsDanmakuBold = value; });
    }

    partial void OnDanmakuOpacityChanged(double value)
    {
        if (_isSyncingDanmakuSettings || !_isDanmakuSettingsLoaded) return;
        var clamped = Math.Round(Math.Clamp(value, 0.0, 1.0), 2);
        SettingsToolkit.WriteLocalSetting(SettingNames.DanmakuOpacity, clamped);
        ApplyToActiveDanmakuPlayers(d => { if (Math.Abs(d.DanmakuOpacity - clamped) > 0.001) d.DanmakuOpacity = clamped; });
    }

    partial void OnDanmakuFontSizeChanged(double value)
    {
        if (_isSyncingDanmakuSettings || !_isDanmakuSettingsLoaded) return;
        var clamped = Math.Round(Math.Clamp(value, 0.5, 2.5), 2);
        SettingsToolkit.WriteLocalSetting(SettingNames.DanmakuFontSize, clamped);
        ApplyToActiveDanmakuPlayers(d => { if (Math.Abs(d.DanmakuFontSize - clamped) > 0.001) d.DanmakuFontSize = clamped; });
    }

    partial void OnDanmakuAreaChanged(double value)
    {
        if (_isSyncingDanmakuSettings || !_isDanmakuSettingsLoaded) return;
        var clamped = Math.Round(Math.Clamp(value, 0.05, 1.0), 2);
        SettingsToolkit.WriteLocalSetting(SettingNames.DanmakuArea, clamped);
        ApplyToActiveDanmakuPlayers(d => { if (Math.Abs(d.DanmakuArea - clamped) > 0.001) d.DanmakuArea = clamped; });
    }

    partial void OnDanmakuSpeedChanged(double value)
    {
        if (_isSyncingDanmakuSettings || !_isDanmakuSettingsLoaded) return;
        var clamped = Math.Round(Math.Clamp(value, 0.1, 2.0), 2);
        SettingsToolkit.WriteLocalSetting(SettingNames.DanmakuSpeed, clamped);
        ApplyToActiveDanmakuPlayers(d => { if (Math.Abs(d.DanmakuSpeed - clamped) > 0.001) d.DanmakuSpeed = clamped; });
    }

    partial void OnDanmakuOutlineSizeChanged(double value)
    {
        if (_isSyncingDanmakuSettings || !_isDanmakuSettingsLoaded) return;
        var clamped = Math.Round(Math.Clamp(value, 0.1, 10.0), 2);
        SettingsToolkit.WriteLocalSetting(SettingNames.DanmakuOutlineSize, clamped);
        ApplyToActiveDanmakuPlayers(d => { if (Math.Abs(d.OutlineSize - clamped) > 0.001) d.OutlineSize = clamped; });
    }

    partial void OnDanmakuBlockLevelChanged(int value)
    {
        if (_isSyncingDanmakuSettings || !_isDanmakuSettingsLoaded) return;
        DanmakuFilterSettings.BlockLevel = Math.Clamp(value, 0, 10);
    }

    partial void OnIsRollingDanmakuEnabledChanged(bool value)
    {
        if (_isSyncingDanmakuSettings || !_isDanmakuSettingsLoaded) return;
        SettingsToolkit.WriteLocalSetting(SettingNames.IsRollingDanmakuEnabled, value);
        ApplyToActiveDanmakuPlayers(d => { if (d.IsRollingEnabled != value) d.IsRollingEnabled = value; });
    }

    partial void OnIsTopDanmakuEnabledChanged(bool value)
    {
        if (_isSyncingDanmakuSettings || !_isDanmakuSettingsLoaded) return;
        SettingsToolkit.WriteLocalSetting(SettingNames.IsTopDanmakuEnabled, value);
        ApplyToActiveDanmakuPlayers(d => { if (d.IsTopEnabled != value) d.IsTopEnabled = value; });
    }

    partial void OnIsBottomDanmakuEnabledChanged(bool value)
    {
        if (_isSyncingDanmakuSettings || !_isDanmakuSettingsLoaded) return;
        SettingsToolkit.WriteLocalSetting(SettingNames.IsBottomDanmakuEnabled, value);
        ApplyToActiveDanmakuPlayers(d => { if (d.IsBottomEnabled != value) d.IsBottomEnabled = value; });
    }

    partial void OnIsAdvancedDanmakuEnabledChanged(bool value)
    {
        if (_isSyncingDanmakuSettings || !_isDanmakuSettingsLoaded) return;
        this.Get<ISettingsToolkit>().WriteLocalSetting(AdvancedDanmakuSettingKey, value);
        ApplyToActiveDanmakuPlayers(d => { if (d.IsAdvancedEnabled != value) d.IsAdvancedEnabled = value; });
    }

    partial void OnIsDanmakuHoverActionsEnabledChanged(bool value)
    {
        if (_isSyncingDanmakuSettings || !_isDanmakuSettingsLoaded) return;
        this.Get<ISettingsToolkit>().WriteLocalSetting(HoverActionsSettingKey, value);
        ApplyToActiveDanmakuPlayers(d => { if (d.IsHoverActionsEnabled != value) d.IsHoverActionsEnabled = value; });
    }
}
