// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.Models.Constants;
using BiliCopilot.UI.Resolvers;
using BiliCopilot.UI.Toolkits;
using BiliCopilot.UI.ViewModels.Core;
using Richasy.MpvKernel.Core.Enums;
using Richasy.WinUIKernel.Share.Toolkits;
using System.ComponentModel;

namespace BiliCopilot.UI.Controls.Settings;

public sealed partial class MpvExtraSettingControl : SettingsPageControlBase
{
    private bool _isLoaded;

    public MpvExtraSettingControl()
    {
        InitializeComponent();
    }

    protected override void OnControlLoaded()
    {
        _isLoaded = false;
        AudioChannelLayoutComboBox.SelectedIndex = (int)ViewModel.PreferAudioChannelLayout;
        ProfileComboBox.SelectedIndex = MpvRenderProfilePolicy.ToComboBoxIndex(ViewModel.MpvBuiltInProfile);
        HrSeekComboBox.SelectedIndex = (int)ViewModel.HrSeek;
        CacheSizeBox.Value = ViewModel.MaxCacheSize;
        CacheSecondsBox.Value = ViewModel.MaxCacheSeconds;
        MaxVolumeBox.Value = ViewModel.MaxVolume;
        BackCacheSizeBox.Value = ViewModel.MaxBackCacheSize;

        _isLoaded = true;
        ViewModel.PropertyChanged += OnSettingsPropertyChanged;
        _ = UpdateProfileDescriptionAsync();
    }

    protected override void OnControlUnloaded()
    {
        _isLoaded = false;
        ViewModel.PropertyChanged -= OnSettingsPropertyChanged;
    }

    private void OnSettingsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ViewModel.MpvBuiltInProfile)
            or nameof(ViewModel.D3D11AdapterName)
            or nameof(ViewModel.VulkanDeviceName)
            or nameof(ViewModel.PreferDecode))
        {
            _ = UpdateProfileDescriptionAsync();
        }
    }

    private async Task UpdateProfileDescriptionAsync()
    {
        Profile.Description = "--profile";
        if (ViewModel.MpvBuiltInProfile != MpvBuiltInProfile.Auto)
        {
            return;
        }

        var preferredAdapter = MpvGpuAdapterPolicy.SelectPreferredAdapterName(
            ViewModel.PreferDecode,
            ViewModel.PreferDecode == PreferDecodeType.Custom,
            ViewModel.D3D11AdapterName,
            ViewModel.VulkanDeviceName);
        var adapter = preferredAdapter is null
            ? await DxgiRenderAdapterQuery.GetAsync()
            : (await DxgiRenderAdapterQuery.TryQueryAdapterAsync(preferredAdapter)).Adapter;
        var currentPreferred = MpvGpuAdapterPolicy.SelectPreferredAdapterName(
            ViewModel.PreferDecode,
            ViewModel.PreferDecode == PreferDecodeType.Custom,
            ViewModel.D3D11AdapterName,
            ViewModel.VulkanDeviceName);
        if (!_isLoaded || ViewModel.MpvBuiltInProfile != MpvBuiltInProfile.Auto || !string.Equals(preferredAdapter, currentPreferred, StringComparison.Ordinal))
        {
            return;
        }

        var decision = MpvRenderProfilePolicy.Decide(MpvBuiltInProfile.Auto, adapter);
        var description = ResourceToolkit.GetLocalizedString(decision.UseFast
            ? StringNames.MpvAutoProfileFast : StringNames.MpvAutoProfileHighQuality);
        Profile.Description = $"--profile · {description}";
    }

    private void OnAudioChannelLayoutChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isLoaded)
        {
            return;
        }

        var selectedIndex = AudioChannelLayoutComboBox.SelectedIndex;
        ViewModel.PreferAudioChannelLayout = (AudioChannelLayoutType)selectedIndex;
    }

    private void OnCacheSizeChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (!_isLoaded)
        {
            return;
        }

        ViewModel.MaxCacheSize = (int)args.NewValue;
    }

    private void OnCacheSecondsChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (!_isLoaded)
        {
            return;
        }

        ViewModel.MaxCacheSeconds = (int)args.NewValue;
    }

    private void OnProfileChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isLoaded)
        {
            return;
        }

        var selectedIndex = ProfileComboBox.SelectedIndex;
        ViewModel.MpvBuiltInProfile = MpvRenderProfilePolicy.FromComboBoxIndex(selectedIndex);
    }

    private void OnHrSeekChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isLoaded)
        {
            return;
        }

        var selectedIndex = HrSeekComboBox.SelectedIndex;
        ViewModel.HrSeek = (HrSeekType)selectedIndex;
    }

    private void OnMaxVolumeChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (!_isLoaded)
        {
            return;
        }

        ViewModel.MaxVolume = (int)args.NewValue;
    }

    private async void OnCacheDirButtonClick(object sender, RoutedEventArgs e)
    {
        var folder = await this.Get<IFileToolkit>().PickFolderAsync(this.Get<AppViewModel>().ActivatedWindow);
        if (folder != null)
        {
            SettingsToolkit.WriteLocalSetting(SettingNames.CacheDir, folder.Path);
            ViewModel.CacheDirDescription = folder.Path;
            ViewModel.HasCustomCacheDir = true;
        }
    }

    private void OnRemoveCacheDirButtonClick(object sender, RoutedEventArgs e)
    {
        SettingsToolkit.DeleteLocalSetting(SettingNames.CacheDir);
        ViewModel.CacheDirDescription = "--demuxer-cache-dir";
        ViewModel.HasCustomCacheDir = false;
    }

    private void OnBackCacheSizeChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (!_isLoaded)
        {
            return;
        }

        ViewModel.MaxBackCacheSize = (int)args.NewValue;
    }
}
