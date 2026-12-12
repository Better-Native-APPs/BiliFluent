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
            [unset, "C4F16", "C4F16 DN", "C4F16 DS", "C4F32", "C4F32 DN", "C4F32 DS", "Ani4K C4F32 i2", "AniSD C4F32 i4"]);
        Configure<Nnedi3Mode>(Nnedi3Box, mode => SaveCustom(_preferences.CustomSelection with { Nnedi3 = mode }),
            [unset, "NNS 32", "NNS 64", "NNS 128", "NNS 256"]);
        Configure<RavuMode>(RavuBox, mode => SaveCustom(_preferences.CustomSelection with { Ravu = mode }),
            [unset, "Lite AR R2", "Lite AR R3", "Lite AR R4", "Lite R2", "Lite R3", "Lite R4"]);
        Configure<VsrScale>(NvidiaVsrBox, OnNvidiaVsrChanged,
            [unset, "1.5×", "2.0×", "3.0×", "4.0×"]);
    }

    protected override void OnControlLoaded()
    {
        _preferences = ViewModel.ReadPlaybackRendering();
        ShowPreferences();
        NvidiaVsrCard.Visibility = ViewModel.HasNvidiaGpu ? Visibility.Visible : Visibility.Collapsed;
        ViewModel.PropertyChanged += OnSettingsPropertyChanged;
        _ = RefreshModeDescriptionAsync();
    }

    protected override void OnControlUnloaded()
    {
        _loaded = false;
        ++_statusVersion;
        ViewModel.PropertyChanged -= OnSettingsPropertyChanged;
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
        AdaptiveSharpenSwitch.IsOn = custom.AdaptiveSharpen;
        NvidiaVsrBox.SelectedIndex = (int)_preferences.NvidiaVsr;

        ShaderScopeCard.Visibility = ShaderHeightCard.Visibility =
            _preferences.Mode != ShaderEnhancementMode.Off ? Visibility.Visible : Visibility.Collapsed;
        var customVisibility = _preferences.Mode == ShaderEnhancementMode.Custom ? Visibility.Visible : Visibility.Collapsed;
        Anime4KCard.Visibility = ArtCNNCard.Visibility = Nnedi3Card.Visibility = RavuCard.Visibility =
            AdaptiveSharpenCard.Visibility = customVisibility;
        _loaded = true;
    }

    private void OnModeChanged(ShaderEnhancementMode mode)
    {
        _preferences = ViewModel.SelectShaderMode(mode);
        ShowPreferences();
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
        if (_preferences.Mode != ShaderEnhancementMode.Auto) return;

        var isLowPower = await ViewModel.IsLowPowerForShaderAutoAsync();
        if (_loaded && version == _statusVersion)
        {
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

    private void OnResetShadersClick(object sender, RoutedEventArgs e)
    {
        SaveShaders(PlaybackRenderingPreferences.Defaults with { NvidiaVsr = _preferences.NvidiaVsr });
        ShowPreferences();
        _ = RefreshModeDescriptionAsync();
    }

    private void OnNvidiaVsrChanged(VsrScale scale)
    {
        ViewModel.WriteNvidiaVsr(scale);
        _preferences = _preferences with { NvidiaVsr = scale };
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
        box.ItemsSource = labels;
        box.SelectionChanged += (_, _) =>
        {
            var index = box.SelectedIndex;
            if (_loaded && index >= 0 && index < modes.Length)
                changed(modes[index]);
        };
    }

    private static string Text(StringNames name) => ResourceToolkit.GetLocalizedString(name);
}
