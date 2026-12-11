// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.Models.Constants;
using BiliCopilot.UI.Toolkits;
using BiliCopilot.UI.ViewModels.Components;
using BiliCopilot.UI.ViewModels.Core;
using BiliCopilot.UI.ViewModels.View;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Richasy.BiliKernel.Bili.Media;
using Richasy.WinUIKernel.Share.Toolkits;
using System.ComponentModel;
using Windows.System;

namespace BiliCopilot.UI.Controls.Danmaku;

/// <summary>
/// 弹幕显示选项.
/// </summary>
public sealed partial class DanmakuDisplayOptions : DanmakuControlBase
{
    private bool _isSynchronizingFont;
    private bool _isSyncingBlocklist;
    private bool _isSynchronizingRenderer;
    private DanmakuRenderViewModel? _rendererViewModel;

    /// <summary><see cref="IsCommandDanmakuSwitchVisible"/> dependency property.</summary>
    public static readonly DependencyProperty IsCommandDanmakuSwitchVisibleProperty =
        DependencyProperty.Register(nameof(IsCommandDanmakuSwitchVisible), typeof(bool), typeof(DanmakuDisplayOptions), new PropertyMetadata(true));

    public DanmakuDisplayOptions()
    {
        Settings = this.Get<SettingsPageViewModel>();
        InitializeComponent();
        Loaded += OnBlocklistLoaded;
        Unloaded += OnBlocklistUnloaded;
    }

    /// <summary>
    /// The shared settings view model that owns the interactive danmaku switch for every player.
    /// </summary>
    private SettingsPageViewModel Settings { get; }

    /// <summary>
    /// Whether the interactive danmaku switch shows. A host turns it off for a media that has no interactive danmaku.
    /// </summary>
    public bool IsCommandDanmakuSwitchVisible
    {
        get => (bool)GetValue(IsCommandDanmakuSwitchVisibleProperty);
        set => SetValue(IsCommandDanmakuSwitchVisibleProperty, value);
    }

    protected override void OnControlLoaded()
    {
        // The settings page may never have been opened: bring the shared value up to date first,
        // so that flipping the switch here is always seen as a change.
        Settings.IsCommandDanmakuEnabled = SettingsToolkit.ReadLocalSetting(Models.Constants.SettingNames.IsCommandDanmakuEnabled, true);
        ObserveRenderer(ViewModel);
        SynchronizeFontSelection();
    }

    protected override void OnControlUnloaded() => ObserveRenderer(null);

    protected override void OnViewModelChanged(DanmakuRenderViewModel? oldValue, DanmakuRenderViewModel? newValue)
    {
        if (IsLoaded) ObserveRenderer(newValue);
    }

    private void ObserveRenderer(DanmakuRenderViewModel? viewModel)
    {
        if (_rendererViewModel is not null) _rendererViewModel.PropertyChanged -= OnRendererPropertyChanged;
        _rendererViewModel = viewModel;
        if (viewModel is null) return;
        viewModel.PropertyChanged += OnRendererPropertyChanged;
        SynchronizeRendererSelection();
    }

    private void OnRendererPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DanmakuRenderViewModel.Renderer)) SynchronizeRendererSelection();
    }

    private void SynchronizeRendererSelection()
    {
        _isSynchronizingRenderer = true;
        try
        {
            RendererComboBox.SelectedIndex = ViewModel.Renderer switch
            {
                DanmakuRendererType.Auto => 0,
                DanmakuRendererType.Composition => 1,
                DanmakuRendererType.Mpv => 3,
                _ => 2,
            };
        }
        finally
        {
            _isSynchronizingRenderer = false;
        }
    }

    private void OnRendererChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isSynchronizingRenderer || _rendererViewModel is not { } viewModel)
        {
            return;
        }

        DanmakuRendererType? renderer = RendererComboBox.SelectedIndex switch
        {
            0 => DanmakuRendererType.Auto,
            1 => DanmakuRendererType.Composition,
            2 => DanmakuRendererType.Win2D,
            3 => DanmakuRendererType.Mpv,
            _ => null,
        };
        if (renderer is { } value && viewModel.Renderer != value)
        {
            viewModel.Renderer = value;
        }
    }

    private async void OnDanmakuFontDropDownOpened(object sender, object e)
    {
        if (ViewModel is not { } viewModel || viewModel.ReloadFontsCommand.IsRunning) return;
        await viewModel.ReloadFontsCommand.ExecuteAsync(default);
        if (IsLoaded && ReferenceEquals(ViewModel, viewModel)) SynchronizeFontSelection();
    }

    private void SynchronizeFontSelection()
    {
        _isSynchronizingFont = true;
        try
        {
            DanmakuFontComboBox.SelectedItem = DanmakuFontCatalog.Find(ViewModel.Fonts, ViewModel.DanmakuFontFamily);
        }
        finally
        {
            _isSynchronizingFont = false;
        }
    }

    private void OnDanmakuFontChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isSynchronizingFont) return;
        var item = DanmakuFontComboBox.SelectedItem as SystemFont;
        if (item != null && ViewModel.DanmakuFontFamily != item.LocalName)
        {
            ViewModel.DanmakuFontFamily = item.LocalName;
        }
    }

    private void OnBlocklistLoaded(object sender, RoutedEventArgs e)
    {
        DanmakuFilterSettings.Store.Changed += OnBlocklistChanged;
        DanmakuFilterSettings.BlockLevelChanged += OnBlockLevelChanged;
        RefreshBlocklist();
        RefreshBlockLevel();
    }

    private void OnBlocklistUnloaded(object sender, RoutedEventArgs e)
    {
        DanmakuFilterSettings.Store.Changed -= OnBlocklistChanged;
        DanmakuFilterSettings.BlockLevelChanged -= OnBlockLevelChanged;
    }

    private void OnBlockLevelChanged(object? sender, EventArgs e)
    {
        if (!DispatcherQueue.HasThreadAccess)
        {
            DispatcherQueue.TryEnqueue(() => OnBlockLevelChanged(sender, e));
            return;
        }

        if (IsLoaded) RefreshBlockLevel();
    }

    private void RefreshBlockLevel()
    {
        var level = DanmakuFilterSettings.BlockLevel;
        BlockLevelSlider.Value = level;
        BlockLevelLabel.Text = level == 0 ? ResourceToolkit.GetLocalizedString(StringNames.DanmakuSmartBlockOff) : $"Lv.{level}";
    }

    private void OnBlockLevelSliderChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (IsLoaded) DanmakuFilterSettings.BlockLevel = (int)e.NewValue;
    }

    private void OnBlocklistChanged(object? sender, EventArgs e)
    {
        if (!DispatcherQueue.HasThreadAccess)
        {
            DispatcherQueue.TryEnqueue(() => OnBlocklistChanged(sender, e));
            return;
        }

        if (IsLoaded) RefreshBlocklist();
    }

    private void OnBlocklistInputChanged(object sender, TextChangedEventArgs e)
        => ShowBlocklistFeedback(null);

    private void OnBlocklistInputKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter) return;
        e.Handled = true;
        AddBlocklistRule();
    }

    private void OnAddBlocklistRule(object sender, RoutedEventArgs e) => AddBlocklistRule();

    private void AddBlocklistRule()
    {
        var result = DanmakuFilterSettings.Store.Add(BlocklistInput.Text, BlocklistRegex.IsChecked == true);
        if (result == DanmakuFilterUpdate.Applied) BlocklistInput.Text = string.Empty;
        ShowBlocklistFeedback(result switch
        {
            DanmakuFilterUpdate.Empty => StringNames.DanmakuBlocklistEmpty,
            DanmakuFilterUpdate.InvalidRegex => StringNames.DanmakuBlocklistInvalidRegex,
            DanmakuFilterUpdate.Duplicate => StringNames.DanmakuBlocklistDuplicate,
            DanmakuFilterUpdate.SaveFailed => StringNames.DanmakuBlocklistSaveFailed,
            _ => null,
        });
    }

    private void OnRemoveBlocklistRule(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: DanmakuFilterEntry entry })
        {
            var result = DanmakuFilterSettings.Store.Remove(entry);
            ShowBlocklistFeedback(result == DanmakuFilterUpdate.SaveFailed ? StringNames.DanmakuBlocklistSaveFailed : null);
        }
    }

    private async void OnSyncBlocklistAsync(object sender, RoutedEventArgs e)
    {
        if (_isSyncingBlocklist) return;
        var account = this.Get<AccountViewModel>();
        if (account.AccountId is not { } accountId)
        {
            CloudSyncStatus.Text = ResourceToolkit.GetLocalizedString(StringNames.DanmakuBlocklistSignIn);
            return;
        }

        var token = account.AccountCancellationToken;
        _isSyncingBlocklist = true;
        RefreshBlocklist();
        StringNames? error = null;
        try
        {
            var rules = await this.Get<IDanmakuService>().GetDanmakuFilterRulesAsync(token);
            if (!token.IsCancellationRequested)
            {
                if (rules is null) error = StringNames.DanmakuBlocklistSyncFailed;
                else if (DanmakuFilterSettings.Store.ReplaceCloud(accountId, rules) == DanmakuFilterUpdate.SaveFailed)
                {
                    error = StringNames.DanmakuBlocklistSaveFailed;
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally
        {
            _isSyncingBlocklist = false;
            if (IsLoaded)
            {
                RefreshBlocklist();
                ShowBlocklistFeedback(token.IsCancellationRequested ? null : error);
            }
        }
    }

    private void RefreshBlocklist()
    {
        var store = DanmakuFilterSettings.Store;
        BlocklistRules.ItemsSource = store.LocalRules;
        CloudSyncButton.IsEnabled = !_isSyncingBlocklist;
        CloudSyncStatus.Text = _isSyncingBlocklist ? ResourceToolkit.GetLocalizedString(StringNames.DanmakuBlocklistSyncing)
            : store.CloudCount is { } count
                ? string.Format(System.Globalization.CultureInfo.CurrentCulture, ResourceToolkit.GetLocalizedString(StringNames.DanmakuBlocklistSyncCount), count)
                : ResourceToolkit.GetLocalizedString(StringNames.DanmakuBlocklistNotSynced);
    }

    private void ShowBlocklistFeedback(StringNames? key)
    {
        if (BlocklistFeedback is null) return; // TextChanged can fire during XAML initialization.
        BlocklistFeedback.Text = key is { } name ? ResourceToolkit.GetLocalizedString(name) : string.Empty;
        BlocklistFeedback.Visibility = key is null ? Visibility.Collapsed : Visibility.Visible;
    }
}
