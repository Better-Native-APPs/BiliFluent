// Copyright (c) BiliFluent. All rights reserved.

using BiliCopilot.UI.Controls.Danmaku;
using BiliCopilot.UI.Models.Constants;
using BiliCopilot.UI.Toolkits;
using BiliCopilot.UI.ViewModels.Core;
using Microsoft.UI.Xaml.Controls.Primitives;
using Richasy.WinUIKernel.Share.Toolkits;
using System.ComponentModel;
using System.Globalization;

namespace BiliCopilot.UI.Controls.Settings;

/// <summary>
/// 弹幕设置卡片.
/// </summary>
public sealed partial class DanmakuSettingControl : SettingsPageControlBase
{
    private bool _isLoaded;
    private bool _isSyncing;

    public DanmakuSettingControl() => InitializeComponent();

    protected override void OnControlLoaded()
    {
        _isLoaded = false;
        ViewModel.RefreshDanmakuSettings();
        SynchronizeAllControls();
        _isLoaded = true;

        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        DanmakuFilterSettings.BlockLevelChanged += OnFilterBlockLevelChanged;
    }

    protected override void OnControlUnloaded()
    {
        _isLoaded = false;
        ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        DanmakuFilterSettings.BlockLevelChanged -= OnFilterBlockLevelChanged;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!_isLoaded) return;

        switch (e.PropertyName)
        {
            case nameof(ViewModel.DanmakuRenderer):
                SynchronizeRendererSelection();
                break;
            case nameof(ViewModel.DanmakuFontFamily):
            case nameof(ViewModel.DanmakuFonts):
                SynchronizeFontSelection();
                break;
            case nameof(ViewModel.DanmakuOpacity):
                SynchronizeOpacity();
                break;
            case nameof(ViewModel.DanmakuFontSize):
                SynchronizeFontSize();
                break;
            case nameof(ViewModel.DanmakuArea):
                SynchronizeArea();
                break;
            case nameof(ViewModel.DanmakuSpeed):
                SynchronizeSpeed();
                break;
            case nameof(ViewModel.DanmakuOutlineSize):
                SynchronizeOutlineSize();
                break;
            case nameof(ViewModel.DanmakuBlockLevel):
                SynchronizeBlockLevel();
                break;
        }
    }

    private void OnFilterBlockLevelChanged(object? sender, EventArgs e)
    {
        if (!DispatcherQueue.HasThreadAccess)
        {
            DispatcherQueue.TryEnqueue(() => OnFilterBlockLevelChanged(sender, e));
            return;
        }

        if (!_isLoaded) return;
        ViewModel.SyncDanmakuBlockLevelFromFilter();
        SynchronizeBlockLevel();
    }

    private void SynchronizeAllControls()
    {
        SynchronizeRendererSelection();
        SynchronizeFontSelection();
        SynchronizeOpacity();
        SynchronizeFontSize();
        SynchronizeArea();
        SynchronizeSpeed();
        SynchronizeOutlineSize();
        SynchronizeBlockLevel();
    }

    private void SynchronizeRendererSelection()
    {
        _isSyncing = true;
        try
        {
            RendererComboBox.SelectedIndex = ViewModel.DanmakuRenderer switch
            {
                DanmakuRendererType.Auto => 0,
                DanmakuRendererType.Composition => 1,
                DanmakuRendererType.Mpv => 3,
                _ => 2,
            };
        }
        finally
        {
            _isSyncing = false;
        }
    }

    private void SynchronizeFontSelection()
    {
        _isSyncing = true;
        try
        {
            DanmakuFontComboBox.SelectedItem = DanmakuFontCatalog.Find(ViewModel.DanmakuFonts, ViewModel.DanmakuFontFamily);
        }
        finally
        {
            _isSyncing = false;
        }
    }

    private void SynchronizeOpacity()
    {
        _isSyncing = true;
        try
        {
            OpacitySlider.Value = ViewModel.DanmakuOpacity;
            OpacityValueText.Text = string.Format(CultureInfo.CurrentCulture, "{0:0}%", Math.Round(ViewModel.DanmakuOpacity * 100));
        }
        finally
        {
            _isSyncing = false;
        }
    }

    private void SynchronizeFontSize()
    {
        _isSyncing = true;
        try
        {
            FontSizeSlider.Value = ViewModel.DanmakuFontSize;
            FontSizeValueText.Text = string.Format(CultureInfo.CurrentCulture, "{0:0.0}x", ViewModel.DanmakuFontSize);
        }
        finally
        {
            _isSyncing = false;
        }
    }

    private void SynchronizeArea()
    {
        _isSyncing = true;
        try
        {
            AreaSlider.Value = ViewModel.DanmakuArea;
            AreaValueText.Text = string.Format(CultureInfo.CurrentCulture, "{0:0}%", Math.Round(ViewModel.DanmakuArea * 100));
        }
        finally
        {
            _isSyncing = false;
        }
    }

    private void SynchronizeSpeed()
    {
        _isSyncing = true;
        try
        {
            SpeedSlider.Value = ViewModel.DanmakuSpeed;
            SpeedValueText.Text = string.Format(CultureInfo.CurrentCulture, "{0:0.0}x", ViewModel.DanmakuSpeed);
        }
        finally
        {
            _isSyncing = false;
        }
    }

    private void SynchronizeOutlineSize()
    {
        _isSyncing = true;
        try
        {
            OutlineSizeSlider.Value = ViewModel.DanmakuOutlineSize;
            OutlineSizeValueText.Text = string.Format(CultureInfo.CurrentCulture, "{0:0.0}", ViewModel.DanmakuOutlineSize);
        }
        finally
        {
            _isSyncing = false;
        }
    }

    private void SynchronizeBlockLevel()
    {
        _isSyncing = true;
        try
        {
            var level = ViewModel.DanmakuBlockLevel;
            BlockLevelSlider.Value = level;
            BlockLevelValueText.Text = level == 0
                ? ResourceToolkit.GetLocalizedString(StringNames.DanmakuSmartBlockOff)
                : $"Lv.{level}";
        }
        finally
        {
            _isSyncing = false;
        }
    }

    private void OnRendererChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isLoaded || _isSyncing) return;

        DanmakuRendererType? renderer = RendererComboBox.SelectedIndex switch
        {
            0 => DanmakuRendererType.Auto,
            1 => DanmakuRendererType.Composition,
            2 => DanmakuRendererType.Win2D,
            3 => DanmakuRendererType.Mpv,
            _ => null,
        };
        if (renderer is { } value && ViewModel.DanmakuRenderer != value)
        {
            ViewModel.DanmakuRenderer = value;
        }
    }

    private async void OnDanmakuFontDropDownOpened(object sender, object e)
    {
        if (ViewModel.LoadDanmakuFontsCommand.IsRunning) return;
        await ViewModel.LoadDanmakuFontsCommand.ExecuteAsync(default);
        if (_isLoaded) SynchronizeFontSelection();
    }

    private void OnDanmakuFontChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isLoaded || _isSyncing) return;
        if (DanmakuFontComboBox.SelectedItem is SystemFont item && !string.Equals(ViewModel.DanmakuFontFamily, item.LocalName, StringComparison.Ordinal))
        {
            ViewModel.DanmakuFontFamily = item.LocalName;
        }
    }

    private void OnOpacityChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (!_isLoaded || _isSyncing) return;
        var value = Math.Round(e.NewValue, 2);
        OpacityValueText.Text = string.Format(CultureInfo.CurrentCulture, "{0:0}%", Math.Round(value * 100));
        if (Math.Abs(ViewModel.DanmakuOpacity - value) >= 0.01)
        {
            ViewModel.DanmakuOpacity = value;
        }
    }

    private void OnFontSizeChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (!_isLoaded || _isSyncing) return;
        var value = Math.Round(e.NewValue, 2);
        FontSizeValueText.Text = string.Format(CultureInfo.CurrentCulture, "{0:0.0}x", value);
        if (Math.Abs(ViewModel.DanmakuFontSize - value) >= 0.01)
        {
            ViewModel.DanmakuFontSize = value;
        }
    }

    private void OnAreaChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (!_isLoaded || _isSyncing) return;
        var value = Math.Round(e.NewValue, 2);
        AreaValueText.Text = string.Format(CultureInfo.CurrentCulture, "{0:0}%", Math.Round(value * 100));
        if (Math.Abs(ViewModel.DanmakuArea - value) >= 0.01)
        {
            ViewModel.DanmakuArea = value;
        }
    }

    private void OnSpeedChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (!_isLoaded || _isSyncing) return;
        var value = Math.Round(e.NewValue, 2);
        SpeedValueText.Text = string.Format(CultureInfo.CurrentCulture, "{0:0.0}x", value);
        if (Math.Abs(ViewModel.DanmakuSpeed - value) >= 0.01)
        {
            ViewModel.DanmakuSpeed = value;
        }
    }

    private void OnOutlineSizeChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (!_isLoaded || _isSyncing) return;
        var value = Math.Round(e.NewValue, 2);
        OutlineSizeValueText.Text = string.Format(CultureInfo.CurrentCulture, "{0:0.0}", value);
        if (Math.Abs(ViewModel.DanmakuOutlineSize - value) >= 0.01)
        {
            ViewModel.DanmakuOutlineSize = value;
        }
    }

    private void OnBlockLevelChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (!_isLoaded || _isSyncing) return;
        var level = Math.Clamp((int)Math.Round(e.NewValue), 0, 10);
        BlockLevelValueText.Text = level == 0
            ? ResourceToolkit.GetLocalizedString(StringNames.DanmakuSmartBlockOff)
            : $"Lv.{level}";
        if (ViewModel.DanmakuBlockLevel != level)
        {
            ViewModel.DanmakuBlockLevel = level;
        }
    }
}
