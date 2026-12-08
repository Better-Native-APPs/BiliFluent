// Copyright (c) Bili Copilot. All rights reserved.

using Richasy.MpvKernel;
using BiliCopilot.UI.Diagnostics;
using BiliCopilot.UI.Models.Constants;
using BiliCopilot.UI.Toolkits;
using Microsoft.UI.Xaml.Media;
using Windows.Storage;
using Windows.System;

namespace BiliCopilot.UI.Controls.Settings;

/// <summary>
/// 日志设置控件.
/// </summary>
public sealed partial class LoggerSettingControl : SettingsPageControlBase
{
    /// <summary>
    /// Initializes a new instance of the <see cref="LoggerSettingControl"/> class.
    /// </summary>
    public LoggerSettingControl() => InitializeComponent();

    private static string LoggerFolder => AppLogLevelController.GetEffectiveLogDirectory();

    private async void OnOpenLoggerFolderButtonClick(object sender, RoutedEventArgs e)
    {
        var folder = await StorageFolder.GetFolderFromPathAsync(LoggerFolder).AsTask();
        _ = await Launcher.LaunchFolderAsync(folder).AsTask();
    }

    protected override void OnControlLoaded()
    {
        AppLogLevelComboBox.SelectedIndex = (int)ViewModel.AppLogLevel;
        var index = ViewModel.LogLevel switch
        {
            MpvLogLevel.V => 3,
            MpvLogLevel.Info => 2,
            MpvLogLevel.Warn => 1,
            MpvLogLevel.Error => 0,
            _ => 0
        };
        LevelComboBox.SelectedIndex = index;
    }

    private void OnAppLogLevelChanged(object sender, SelectionChangedEventArgs e)
    {
        if (AppLogLevelComboBox.SelectedIndex is >= 0 and <= 3 && IsLoaded)
            ViewModel.AppLogLevel = (AppLogLevel)AppLogLevelComboBox.SelectedIndex;
    }

    private void OnLevelChanged(object sender, SelectionChangedEventArgs e)
    {
        var index = LevelComboBox.SelectedIndex;
        if (index >= 0 && IsLoaded)
        {
            ViewModel.LogLevel = index switch
            {
                3 => MpvLogLevel.V,
                2 => MpvLogLevel.Info,
                1 => MpvLogLevel.Warn,
                _ => MpvLogLevel.Error
            };
        }
    }

    private async void OnPreviewTelemetrySampleClick(object sender, RoutedEventArgs e)
    {
        if (XamlRoot is null)
        {
            return;
        }

        var sampleJson = ErrorTelemetryReporter.GetSamplePayloadJson();
        var content = new ScrollViewer
        {
            MaxHeight = 360,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = new TextBlock
            {
                Text = sampleJson,
                FontFamily = new FontFamily("Cascadia Mono, Consolas, Courier New"),
                FontSize = 12,
                IsTextSelectionEnabled = true,
                TextWrapping = TextWrapping.NoWrap,
            },
        };

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = ResourceToolkit.GetLocalizedString(StringNames.ErrorTelemetryPreviewTitle),
            Content = content,
            CloseButtonText = ResourceToolkit.GetLocalizedString(StringNames.Close),
            DefaultButton = ContentDialogButton.Close,
        };
        _ = await dialog.ShowAsync();
    }
}
