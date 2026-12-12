// Copyright (c) BiliFluent. All rights reserved.

using BiliCopilot.UI.Features.Playback;
using BiliCopilot.UI.Models.Constants;
using BiliCopilot.UI.Toolkits;
using System.ComponentModel;

namespace BiliCopilot.UI.Controls.Settings;

public sealed partial class PlaybackRenderingSettingControl : SettingsPageControlBase
{
    private static readonly ShaderContentScope[] Scopes =
        [ShaderContentScope.AnimeAndPgcOnly, ShaderContentScope.AllVideos, ShaderContentScope.RegularVideosOnly];
    private static readonly ShaderMaxSourceHeight[] Heights =
        [ShaderMaxSourceHeight.UpTo1080p, ShaderMaxSourceHeight.UpTo720p, ShaderMaxSourceHeight.Unlimited];

    private bool _loaded;
    private long _statusVersion;
    private PlaybackRenderingPreferences _preferences;

    public PlaybackRenderingSettingControl()
    {
        InitializeComponent();
        var unset = Text(StringNames.ShaderOff);
        Configure<ShaderEnhancementMode>(ShaderModeBox, OnModeChanged,
            [unset, Text(StringNames.ShaderAutoRecommended), Text(StringNames.ShaderCustom)]);
        Configure<ShaderContentScope>(ShaderScopeBox, OnScopeChanged,
            [Text(StringNames.ShaderScopeAnime), Text(StringNames.ShaderScopeAll), Text(StringNames.ShaderScopeRegular)], Scopes);
        Configure<ShaderMaxSourceHeight>(ShaderHeightBox, height => SaveShaders(_preferences with { MaxSourceHeight = height }),
            [Text(StringNames.ShaderHeight1080p), Text(StringNames.ShaderHeight720p), Text(StringNames.ShaderHeightUnlimited)], Heights);
        Configure<Anime4KMode>(Anime4KBox, mode => SaveCustom(_preferences.CustomSelection with { Anime4K = mode }),
            [unset, Text(StringNames.Anime4KALow), Text(StringNames.Anime4KBLow), Text(StringNames.Anime4KCLow),
                Text(StringNames.Anime4KAALow), Text(StringNames.Anime4KBBLow), Text(StringNames.Anime4KCALow),
                Text(StringNames.Anime4KAHigh), Text(StringNames.Anime4KBHigh), Text(StringNames.Anime4KCHigh),
                Text(StringNames.Anime4KAAHigh), Text(StringNames.Anime4KBBHigh), Text(StringNames.Anime4KCAHigh)]);
        Configure<ArtCNNMode>(ArtCNNBox, mode => SaveCustom(_preferences.CustomSelection with { ArtCNN = mode }),
            [unset, "C4F16", "C4F16 DN", "C4F16 DS", "C4F32", "C4F32 DN", "C4F32 DS"]);
        Configure<Nnedi3Mode>(Nnedi3Box, mode => SaveCustom(_preferences.CustomSelection with { Nnedi3 = mode }),
            [unset, "NNS 32", "NNS 64", "NNS 128", "NNS 256"]);
        Configure<RavuMode>(RavuBox, mode => SaveCustom(_preferences.CustomSelection with { Ravu = mode }),
            [unset, "Lite AR R2", "Lite AR R3", "Lite AR R4", "Lite R2", "Lite R3", "Lite R4"]);
        Configure<CuNNyMode>(CuNNyBox, mode => SaveCustom(_preferences.CustomSelection with { CuNNy = mode }),
            [unset, "VeryFast SOFT", "Fast SOFT", "4×12 SOFT", "4×12 DS"]);
        Configure<VsrScale>(HardwareVsrBox, OnHardwareVsrChanged,
            [unset, "1.5×", "2.0×", "3.0×", "4.0×"]);
        InitializeShaderPacks();
    }

    protected override void OnControlLoaded()
    {
        _preferences = ViewModel.ReadPlaybackRendering();
        ShowPreferences();
        ViewModel.PropertyChanged += OnSettingsPropertyChanged;
        ViewModel.ShaderPackActivityChanged += OnShaderPackActivityChanged;
        RefreshShaderPackCards();
        RefreshCustomShaders();
        _ = RefreshModeDescriptionAsync();
    }

    protected override void OnControlUnloaded()
    {
        _loaded = false;
        ++_statusVersion;
        ViewModel.PropertyChanged -= OnSettingsPropertyChanged;
        ViewModel.ShaderPackActivityChanged -= OnShaderPackActivityChanged;
    }

    private void ShowPreferences()
    {
        _loaded = false;
        var custom = _preferences.CustomSelection;
        ShaderModeBox.SelectedIndex = (int)_preferences.Mode;
        ShaderScopeBox.SelectedIndex = Array.IndexOf(Scopes, _preferences.Scope);
        ShaderHeightBox.SelectedIndex = Array.IndexOf(Heights, _preferences.MaxSourceHeight);
        Anime4KBox.SelectedIndex = (int)custom.Anime4K;
        ArtCNNBox.SelectedIndex = (int)custom.ArtCNN;
        Nnedi3Box.SelectedIndex = (int)custom.Nnedi3;
        RavuBox.SelectedIndex = (int)custom.Ravu;
        CuNNyBox.SelectedIndex = (int)custom.CuNNy;
        AdaptiveSharpenSwitch.IsOn = custom.AdaptiveSharpen;
        HardwareVsrBox.SelectedIndex = (int)_preferences.HardwareVsr;

        ShaderScopeCard.Visibility = ShaderHeightCard.Visibility =
            _preferences.Mode != ShaderEnhancementMode.Off ? Visibility.Visible : Visibility.Collapsed;
        var customVisibility = _preferences.Mode == ShaderEnhancementMode.Custom ? Visibility.Visible : Visibility.Collapsed;
        Anime4KCard.Visibility = ArtCNNCard.Visibility = Nnedi3Card.Visibility = RavuCard.Visibility =
            CuNNyCard.Visibility = AdaptiveSharpenCard.Visibility = ShaderPacksExpander.Visibility =
                CustomShaderCard.Visibility = customVisibility;
        _loaded = true;
    }

    private void OnModeChanged(ShaderEnhancementMode mode)
    {
        _preferences = ViewModel.SelectShaderMode(mode);
        ShowPreferences();
        if (mode == ShaderEnhancementMode.Custom)
            RefreshCustomShaders();
        _ = RefreshModeDescriptionAsync();
    }

    private void OnScopeChanged(ShaderContentScope scope)
    {
        SaveShaders(_preferences with { Scope = scope });
        _ = RefreshModeDescriptionAsync();
    }

    private void OnSettingsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ViewModel.MpvBuiltInProfile) or nameof(ViewModel.PreferDecode)
            or nameof(ViewModel.D3D11AdapterName) or nameof(ViewModel.VulkanDeviceName))
            _ = RefreshModeDescriptionAsync();
    }

    private async Task RefreshModeDescriptionAsync()
    {
        var version = ++_statusVersion;
        var description = _preferences.Mode switch
        {
            ShaderEnhancementMode.Auto => StringNames.ShaderAutoCheckingGpu,
            ShaderEnhancementMode.Custom => StringNames.ShaderCustomDescription,
            _ => StringNames.ShaderOffDescription,
        };
        SetDescription(description);
        var (isLowPower, vendor) = await ViewModel.GetRenderingCapabilitiesAsync();
        if (_loaded && version == _statusVersion)
        {
            ShowHardwareVsr(vendor);
            if (_preferences.Mode == ShaderEnhancementMode.Auto)
                SetDescription(isLowPower ? StringNames.ShaderAutoLowPowerGpu : _preferences.Scope switch
                {
                    ShaderContentScope.AnimeAndPgcOnly => StringNames.ShaderAutoAnime,
                    ShaderContentScope.RegularVideosOnly => StringNames.ShaderAutoRegular,
                    _ => StringNames.ShaderAutoAll,
                });
        }

        void SetDescription(StringNames name)
            => ShaderModeCard.Description = $"{Text(name)} {Text(StringNames.PlaybackRenderingAppliesNext)}";
    }

    private void ShowHardwareVsr(HardwareVsrVendor vendor)
    {
        HardwareVsrCard.Visibility = vendor == HardwareVsrVendor.Unknown ? Visibility.Collapsed : Visibility.Visible;
        if (vendor == HardwareVsrVendor.Unknown) return;
        var (header, description) = vendor switch
        {
            HardwareVsrVendor.Nvidia => (StringNames.NvidiaVsr, StringNames.ShaderNvidiaVsrDescription),
            HardwareVsrVendor.Intel => (StringNames.ShaderIntelVsr, StringNames.ShaderIntelVsrDescription),
            _ => (StringNames.ShaderAmdVsr, StringNames.ShaderAmdVsrDescription),
        };
        HardwareVsrCard.Header = Text(header);
        HardwareVsrCard.Description = Text(description);
        HardwareVsrBox.Visibility = HardwareVsrPolicy.GetScalingMode(vendor) is not null ? Visibility.Visible : Visibility.Collapsed;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(HardwareVsrBox, Text(header));
    }

    private void OnResetShadersClick(object sender, RoutedEventArgs e)
    {
        SaveShaders(PlaybackRenderingPreferences.Defaults with { HardwareVsr = _preferences.HardwareVsr });
        ShowPreferences();
        RefreshCustomShaders();
        _ = RefreshModeDescriptionAsync();
    }

    private void OnHardwareVsrChanged(VsrScale scale)
    {
        ViewModel.WriteHardwareVsr(scale);
        _preferences = _preferences with { HardwareVsr = scale };
    }

    private void OnAdaptiveSharpenToggled(object sender, RoutedEventArgs e)
    {
        if (_loaded)
            SaveCustom(_preferences.CustomSelection with { AdaptiveSharpen = AdaptiveSharpenSwitch.IsOn });
    }

    private void SaveCustom(ShaderSelection custom)
        => SaveShaders(_preferences with { CustomSelection = custom });

    private void SaveShaders(PlaybackRenderingPreferences preferences)
    {
        ViewModel.WriteShaderPreferences(preferences);
        _preferences = preferences;
    }

    private void Configure<T>(ComboBox box, Action<T> changed, string[] labels, T[]? orderedModes = null) where T : struct, Enum
    {
        var modes = orderedModes ?? Enum.GetValues<T>();
        foreach (var label in labels)
            box.Items.Add(new ComboBoxItem { Content = label });
        box.SelectionChanged += (_, _) =>
        {
            var index = box.SelectedIndex;
            if (_loaded && index >= 0 && index < modes.Length)
                changed(modes[index]);
        };
    }

    private static string Text(StringNames name) => ResourceToolkit.GetLocalizedString(name);
}
