// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.Models.Constants;
using BiliCopilot.UI.Controls.Core;
using BiliCopilot.UI.Controls.Danmaku;
using BiliCopilot.UI.Diagnostics;
using BiliCopilot.UI.Hosting;
using BiliCopilot.UI.Toolkits;
using BiliCopilot.UI.ViewModels.Core;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Controls.Primitives;
using Richasy.BiliKernel.Models.Appearance;
using Richasy.WinUIKernel.Share.Base;
using Richasy.WinUIKernel.Share.Toolkits;
using Windows.Graphics;
using WinUIEx;

namespace BiliCopilot.UI.Forms;

/// <summary>
/// 主窗口.
/// </summary>
public sealed partial class MainWindow : WindowEx, ITipWindow
{
    private const int WindowMinWidth = 640;
    private const int WindowMinHeight = 480;
    private bool _isFirstActivated = true;
    private readonly RenderingOcclusionState _playerOcclusion;
    private readonly DispatcherQueueTimer _windowStatsTimer;
    private bool _isEfficiencyModeEnabled;
    internal bool IsEmbeddedPlayerRenderingSuspended => _playerOcclusion.IsSuspended;
    internal bool SuppressPlayerBoundsPersistence { get; set; }

    private bool _rootChromeRetired;
    private bool _playerOcclusionClosed;
    private bool _appClosedMarked;
    private bool _handlersUnregistered;
    private bool _windowStatsSaved;
    private bool _isTerminalClosePermitted;
    private InputKeyboardSource? _keyboardSource;
    private UIElement? _embeddedNavigationRoot;
    private PlayerViewModel? _embeddedNavigationOwner;

    internal bool IsCurrentEmbeddedHost(MainPlayerHost host, PlayerViewModel? expectedOwner = null)
    {
        var app = this.Get<AppViewModel>();
        return !_isTerminalClosePermitted && !app.IsClosed && app.EmbeddedPlayer is { } player &&
            !player.IsPlaybackClosing && ReferenceEquals(player.Window, host) &&
            (expectedOwner is null || ReferenceEquals(player, expectedOwner));
    }

    internal bool RequestEmbeddedOwnerClose(MainPlayerHost host, PlayerViewModel expectedOwner)
    {
        if (!IsCurrentEmbeddedHost(host, expectedOwner)) return false;
        // Avoid internal programmatic base Close() path; route explicit close requests directly to App.RequestExitAsync.
        App.TraceExitReason("embedded-owner-close-button");
        _ = App.Current.RequestExitAsync();
        return true;
    }

    internal void UpdatePlayerBoundsSuppression(MainPlayerHost requester, bool suppressed)
    {
        if (this.Get<AppViewModel>().EmbeddedPlayer?.Window is MainPlayerHost current && !ReferenceEquals(current, requester)) return;
        SuppressPlayerBoundsPersistence = suppressed;
    }

    internal FrameworkElement ShowEmbeddedPlayer(PlayerViewModel viewModel)
    {
        var element = RootLayout.ShowEmbeddedPlayer(viewModel);
        ObserveEmbeddedWindowTitle(viewModel);
        return element;
    }
    internal void ApplyPlayerPresentation(PlayerPresentationMode mode) => RootLayout.ApplyPlayerPresentation(mode);
    internal void HideEmbeddedPlayer(PlayerViewModel expectedViewModel)
    {
        RootLayout.HideEmbeddedPlayer(expectedViewModel);
        ReleaseEmbeddedWindowTitle(expectedViewModel);
    }
    internal void ClearEmbeddedPlayer(PlayerViewModel expectedViewModel)
    {
        RootLayout.ClearEmbeddedPlayer(expectedViewModel);
        ReleaseEmbeddedWindowTitle(expectedViewModel);
    }

    /// <summary>
    /// 图片灯箱当前是否处于打开状态.
    /// </summary>
    public bool IsImageLightboxOpen => RootLayout.IsImageLightboxOpen;

    /// <summary>
    /// 在主窗口顶层打开图片灯箱浮层.
    /// </summary>
    public void ShowImageLightbox(BiliImage image, IReadOnlyList<BiliImage>? images = null)
        => RootLayout.ShowImageLightbox(image, images);

    /// <summary>
    /// 关闭主窗口顶层的图片灯箱浮层.
    /// </summary>
    public void CloseImageLightbox()
        => RootLayout.CloseImageLightbox();

    internal void ReportEmbeddedHostFailure(Exception exception)
    {
        var app = this.Get<AppViewModel>();
        if (app.EmbeddedPlayer is { } live && app.IsSharedLivePlayer(live))
        {
            SafeFailureContext.TryWrite(FailureStage.EmbeddedOpen, exception, () => this.Get<ILogger<App>>());
            app.ReportLiveFailure();
            return;
        }
        this.Get<ILogger<App>>().LogError(exception, "Embedded native host layout failed.");
        ErrorTelemetryReporter.ReportPlaybackFailure("EmbeddedHostFailure", "embedded-host-layout", exception);
        if (this.Get<AppViewModel>().EmbeddedPlayer is { } vm) vm.ErrorMessage = exception.Message;
    }

    /// <summary>Scope main-root dialogs/popups that cover native video airspace.</summary>
    public IDisposable SuspendEmbeddedPlayerRendering()
        => _playerOcclusion.Suspend();

    private void OnRenderingOcclusionChanged()
    {
        UpdateEmbeddedPlayerOcclusion();
    }

    private void UpdateEmbeddedPlayerOcclusion()
    {
        if (this.Get<AppViewModel>().EmbeddedPlayer?.Window is MainPlayerHost host)
            host.UpdateRenderingOcclusion();
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="MainWindow"/> class.
    /// </summary>
    public MainWindow()
    {
        _playerOcclusion = new RenderingOcclusionState(OnRenderingOcclusionChanged);
        InitializeComponent();
        this.ExtendIntoTitleBar(titleBar: null);
        _windowStatsTimer = DispatcherQueue.CreateTimer();
        _windowStatsTimer.Interval = TimeSpan.FromMilliseconds(500);
        _windowStatsTimer.IsRepeating = false;
        _windowStatsTimer.Tick += OnWindowStatsTimerTick;
        RootLayout.SetEmbeddedPlayerRenderingSuspensionFactory(SuspendEmbeddedPlayerRendering);
        RootLayout.ActiveTitleBarChanged += OnActiveTitleBarChanged;
        RootLayout.PreviewKeyDown += OnNavigationKeyDown;
        ApplyActiveTitleBar();
        InitializeNativeWindowTitle();
        this.SetIcon("Assets/logo.ico");
        MinWidth = WindowMinWidth;
        MinHeight = WindowMinHeight;
        this.Get<AppViewModel>().Windows.Add(this);
        this.Get<AppViewModel>().PlaybackActivityChanged += OnPlaybackActivityChanged;
        Activated += OnActivated;
        Closed += OnClosed;
        AppWindow.Closing += OnMainClosing;
    }

    private void OnActiveTitleBarChanged(object? sender, PlayerPresentationMode _)
    {
        if (ReferenceEquals(sender, RootLayout)) ApplyActiveTitleBar();
    }

    private void ApplyActiveTitleBar()
    {
        // RootLayout owns caption regions; only restore the normal caption button height here.
        var mode = RootLayout.TitleBarPresentation;
        if (mode is PlayerPresentationMode.FullScreen or PlayerPresentationMode.CompactOverlay) return;

        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
    }

    /// <inheritdoc/>
    public async Task ShowTipAsync(string text, InfoType type = InfoType.Error)
    {
        var player = this.Get<AppViewModel>().EmbeddedPlayer;
        if (player?.Window is MainPlayerHost host && host.TryShowTip(player, text, type)) return;
        using var rendering = SuspendEmbeddedPlayerRendering();
        var popup = new TipPopup() { Text = text };
        TipContainer.Visibility = Visibility.Visible;
        TipContainer.Children.Add(popup);
        try { await popup.ShowAsync(type); }
        finally
        {
            TipContainer.Children.Remove(popup);
            if (TipContainer.Children.Count == 0) TipContainer.Visibility = Visibility.Collapsed;
        }
    }

    private static PointInt32 GetSavedWindowPosition()
    {
        var left = SettingsToolkit.ReadLocalSetting(SettingNames.MainWindowPositionLeft, 0);
        var top = SettingsToolkit.ReadLocalSetting(SettingNames.MainWindowPositionTop, 0);
        return new PointInt32(left, top);
    }

    private void OnActivated(object sender, WindowActivatedEventArgs args)
    {
        if (args.WindowActivationState != WindowActivationState.Deactivated)
        {
            SetEfficiencyMode(false);
            this.Get<AppViewModel>().ActivatedWindow = this;
        }
        else
        {
            UpdateBackgroundPowerMode();
        }

        RootLayout.SetChromeWindowActivation(args.WindowActivationState != WindowActivationState.Deactivated);

        if (!_isFirstActivated)
        {
            return;
        }

        MoveAndResize();
        UpdateTelemetryDisplayMetrics();
        _ = CollectTelemetryHardwareSummaryAsync();
        var localTheme = SettingsToolkit.ReadLocalSetting(SettingNames.AppTheme, ElementTheme.Default);
        this.Get<AppViewModel>().ChangeThemeCommand.Execute(localTheme);
        AppWindow.Changed += OnWindowChanged;
        _isFirstActivated = false;
        _ = DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            if (!_isTerminalClosePermitted)
            {
                var logger = this.Get<ILogger<App>>();
                if (logger.IsEnabled(LogLevel.Information))
                {
                    logger.LogInformation("App version: {Version}", this.Get<IAppToolkit>().GetPackageVersion());
                }
            }
        });
    }

    internal void UnregisterEventHandlers()
    {
        ReleaseNativeWindowTitle();
        _windowStatsTimer.Stop();
        _windowStatsTimer.Tick -= OnWindowStatsTimerTick;
        this.Get<AppViewModel>().PlaybackActivityChanged -= OnPlaybackActivityChanged;
        RootLayout.PreviewKeyDown -= OnNavigationKeyDown;
        if (_keyboardSource is not null)
        {
            _keyboardSource.KeyDown -= OnWindowKeyDown;
            _keyboardSource.KeyUp -= OnWindowKeyUp;
        }
        _keyboardSource = null;
        if (_embeddedNavigationOwner is { } player) DetachEmbeddedNavigationInput(player);
        SetEfficiencyMode(false);
        Activated -= OnActivated;
        Closed -= OnClosed;
        AppWindow.Changed -= OnWindowChanged;
        AppWindow.Closing -= OnMainClosing;
    }

    private void OnMainClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_isTerminalClosePermitted)
        {
            return;
        }

        // Cancel caption close button / Alt+F4 to keep the main window & dispatcher VISIBLE during cleanup.
        args.Cancel = true;
        App.TraceExitReason("main-window-close-request");
        _ = App.Current.RequestExitAsync();
    }

    private void OnClosed(object sender, WindowEventArgs e)
    {
        App.Current.StopProcessCpuDiagnosticsForWindowClose();
        if (_isTerminalClosePermitted)
        {
            PerformFinalTeardown();
            return;
        }

        // An already-destroyed HWND cannot be restored; finish the owned exit path.
        this.Get<ILogger<App>>().LogWarning("MainWindow.Closed triggered without terminal exit permission; requesting app exit.");
        App.TraceExitReason("main-window-already-closed");
        _ = App.Current.RequestExitAsync();
    }

    /// <summary>
    /// Retire window resources and close after App has drained playback.
    /// </summary>
    internal void FinalizeAndClose()
    {
        PerformFinalTeardown();
        if (!_windowStatsSaved || !_rootChromeRetired || !_playerOcclusionClosed
            || !_appClosedMarked || !_handlersUnregistered)
            throw new InvalidOperationException("Main window final teardown is incomplete.");
        _isTerminalClosePermitted = true;
        App.TraceExitReason("main-window-finalization");
        Close();
    }

    private void PerformFinalTeardown()
    {
        _windowStatsTimer.Stop();
        // A save failure must reach the terminal owner before any irreversible retirement begins.
        if (!_windowStatsSaved)
        {
            SaveCurrentWindowStats();
            _windowStatsSaved = true;
        }

        if (!_rootChromeRetired)
        {
            try
            {
                RootLayout.ActiveTitleBarChanged -= OnActiveTitleBarChanged;
                RootLayout.RetireRootChrome();
                _rootChromeRetired = true;
            }
            catch
            {
                SafeFailureContext.TryWriteFacts(() => this.Get<ILogger<App>>(), logger =>
                    logger.LogWarning("Root chrome retirement failed during final teardown."));
            }
        }

        if (!_playerOcclusionClosed)
        {
            try
            {
                _playerOcclusion.Close();
                _playerOcclusionClosed = true;
            }
            catch
            {
                SafeFailureContext.TryWriteFacts(() => this.Get<ILogger<App>>(), logger =>
                    logger.LogWarning("Player occlusion close failed during final teardown."));
            }
        }

        if (!_appClosedMarked)
        {
            try
            {
                var appVM = this.Get<AppViewModel>();
                appVM.IsClosed = true;
                appVM.Windows.Remove(this);
                _appClosedMarked = true;
            }
            catch
            {
                SafeFailureContext.TryWriteFacts(() => this.Get<ILogger<App>>(), logger =>
                    logger.LogWarning("AppViewModel close marking failed during final teardown."));
            }
        }

        // Keep the native Closing guard installed while any earlier required step remains failed.
        if (!_handlersUnregistered && _rootChromeRetired && _playerOcclusionClosed && _appClosedMarked)
        {
            try
            {
                UnregisterEventHandlers();
                _handlersUnregistered = true;
            }
            catch
            {
                SafeFailureContext.TryWriteFacts(() => this.Get<ILogger<App>>(), logger =>
                    logger.LogWarning("Event handlers unregister failed during final teardown."));
            }
        }
    }

    private void OnWindowKeyDown(InputKeyboardSource sender, KeyEventArgs args)
    {
        if (_isTerminalClosePermitted || args.Handled)
        {
            return;
        }

        _ = RootLayout.TryHandleImageLightboxIslandKeyDown(args);
    }

    private void OnWindowKeyUp(InputKeyboardSource sender, KeyEventArgs args)
    {
        if (RootLayout.IsImageLightboxOpen)
        {
            return;
        }

        if (args.VirtualKey == Windows.System.VirtualKey.F && AppToolkit.IsOnlyCtrlPressed())
        {
            RootLayout.TryFocusSearchBox();
        }
    }

    private RectInt32 GetRenderRect(DisplayArea area)
    {
        var workArea = area.WorkArea;
        var scaleFactor = HwndExtensions.GetDpiForWindow(this.GetWindowHandle()) / 96d;
        var previousWidth = SettingsToolkit.ReadLocalSetting(SettingNames.MainWindowWidth, 1280d);
        var previousHeight = SettingsToolkit.ReadLocalSetting(SettingNames.MainWindowHeight, 760d);
        var width = Convert.ToInt32(previousWidth * scaleFactor);
        var height = Convert.ToInt32(previousHeight * scaleFactor);

        // 如果宽高比为 16 : 9，则计算出窗口实际宽度。
        double maxPageWidth;
        if (area.OuterBounds.Width * 9 == area.OuterBounds.Height * 16)
        {
            var maxWindowWidth = area.OuterBounds.Width / scaleFactor;
            maxPageWidth = maxWindowWidth - 74;
        }
        else
        {
            // 取当前高度的 16 : 9 比例宽度。
            var maxWindowWidth = area.OuterBounds.Height * 16 / 9 / scaleFactor;
            maxPageWidth = maxWindowWidth - 74;
        }

        App.Current.Resources["MaxPageWidth"] = maxPageWidth;

        // Ensure the window is not larger than the work area.
        if (height > workArea.Height - 20)
        {
            height = workArea.Height - 20;
        }

        var lastPoint = GetSavedWindowPosition();
        var isZeroPoint = lastPoint.X == 0 && lastPoint.Y == 0;
        var isValidPosition = lastPoint.X >= workArea.X && lastPoint.Y >= workArea.Y && lastPoint.X + width <= workArea.X + workArea.Width && lastPoint.Y + height <= workArea.Y + workArea.Height;
        var left = isZeroPoint || !isValidPosition
            ? workArea.X + (workArea.Width - width) / 2d
            : lastPoint.X;
        var top = isZeroPoint || !isValidPosition
            ? workArea.Y + (workArea.Height - height) / 2d
            : lastPoint.Y;
        return new RectInt32(Convert.ToInt32(left), Convert.ToInt32(top), width, height);
    }

    private void MoveAndResize()
    {
        var lastPoint = GetSavedWindowPosition();
        var displayArea = DisplayArea.GetFromPoint(lastPoint, DisplayAreaFallback.Primary)
            ?? DisplayArea.Primary;
        var rect = GetRenderRect(displayArea);
        AppWindow.MoveAndResize(rect);
        var isMaximized = SettingsToolkit.ReadLocalSetting(SettingNames.IsMainWindowMaximized, false);
        if (isMaximized)
        {
            (AppWindow.Presenter as OverlappedPresenter)?.Maximize();
        }
    }

    private void SaveCurrentWindowStats()
    {
        if (!CanSaveWindowStats()) return;
        var left = AppWindow.Position.X;
        var top = AppWindow.Position.Y;
        var isMaximized = PInvoke.IsZoomed(new HWND(this.GetWindowHandle()));
        SettingsToolkit.WriteLocalSetting(SettingNames.IsMainWindowMaximized, (bool)isMaximized);

        if (!isMaximized)
        {
            SettingsToolkit.WriteLocalSetting(SettingNames.MainWindowPositionLeft, left);
            SettingsToolkit.WriteLocalSetting(SettingNames.MainWindowPositionTop, top);

            if (Height >= WindowMinHeight && Width >= WindowMinWidth)
            {
                SettingsToolkit.WriteLocalSetting(SettingNames.MainWindowHeight, Height);
                SettingsToolkit.WriteLocalSetting(SettingNames.MainWindowWidth, Width);
            }
        }
    }

    private void OnWindowChanged(AppWindow sender, AppWindowChangedEventArgs args)
    {
        UpdateBackgroundPowerMode();
        if (args.DidSizeChange || args.DidPositionChange)
        {
            UpdateTelemetryDisplayMetrics();
            _windowStatsTimer.Stop();
            if (!_windowStatsSaved && CanSaveWindowStats()) _windowStatsTimer.Start();
        }
    }

    internal void UpdateTelemetryDisplayMetrics()
    {
        try
        {
            var hwnd = this.GetWindowHandle();
            if (hwnd == 0) return;
            var dpi = HwndExtensions.GetDpiForWindow(hwnd);
            var dpiPercent = dpi > 0 ? (int)Math.Round(dpi / 96d * 100d) : 100;
            var refreshHz = DisplayRefreshRateHelper.GetRefreshRate(hwnd);
            var displayArea = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary) ?? DisplayArea.Primary;
            var bounds = displayArea?.OuterBounds ?? default;
            ErrorTelemetryContext.RecordDisplayMetrics(dpiPercent, refreshHz, bounds.Width, bounds.Height);
        }
        catch
        {
            // Display metrics collection is strictly best-effort.
        }
    }

    private static async Task CollectTelemetryHardwareSummaryAsync()
    {
        try
        {
            var adapter = await DxgiRenderAdapterQuery.GetDefaultAdapterEntryAsync().ConfigureAwait(false);
            if (adapter is { } entry)
            {
                var dedicatedMb = (int)Math.Min(int.MaxValue, entry.DedicatedVideoMemory / (1024UL * 1024UL));
                ErrorTelemetryContext.RecordHardwareSummary(entry.Description, dedicatedMb);
            }
        }
        catch
        {
            // Hardware summary collection is strictly best-effort.
        }
    }

    private void OnPlaybackActivityChanged(object? sender, EventArgs args)
        => UpdateBackgroundPowerMode();

    private void UpdateBackgroundPowerMode()
    {
        var isBackground = !AppWindow.IsVisible
            || AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized };
        SetEfficiencyMode(isBackground && !this.Get<AppViewModel>().HasActivePlayback);
    }

    private void SetEfficiencyMode(bool enabled)
    {
        if (_isEfficiencyModeEnabled == enabled) return;
        if (PowerThrottlingToolkit.TrySetEfficiencyMode(enabled, this.Get<ILogger<App>>()))
            _isEfficiencyModeEnabled = enabled;
    }

    private bool CanSaveWindowStats()
        => !SuppressPlayerBoundsPersistence && AppWindow.Presenter.Kind == AppWindowPresenterKind.Overlapped &&
            RootLayout.TitleBarPresentation is not (PlayerPresentationMode.FullScreen or PlayerPresentationMode.CompactOverlay);

    private void OnWindowStatsTimerTick(DispatcherQueueTimer sender, object args)
    {
        sender.Stop();
        if (!_windowStatsSaved) SaveCurrentWindowStats();
    }

    private void OnPointerPressed(object sender, PointerRoutedEventArgs e)
        => HandleNavigationPointer((UIElement)sender, e);

    private void HandleNavigationPointer(UIElement root, PointerRoutedEventArgs e)
    {
        if (e.Handled || _isTerminalClosePermitted) return;
        var point = e.GetCurrentPoint(root);
        if (point.Properties.IsXButton1Pressed || point.Properties.IsXButton2Pressed)
        {
            e.Handled = true;
            if (RootLayout.IsImageLightboxOpen)
            {
                if (point.Properties.IsXButton1Pressed)
                {
                    RootLayout.CloseImageLightbox();
                }

                return;
            }

            var app = this.Get<AppViewModel>();
            var navigation = RootLayout.ViewModel;
            if (navigation.CanGoBack || navigation.CanGoForward || !navigation.LastNavigationTask.IsCompleted
                || app.HasEmbeddedWork || app.HasLiveWork
                || RootLayout.HasNavigationPaneToDismiss
                || root.XamlRoot is { } xamlRoot && VisualTreeHelper.GetOpenPopupsForXamlRoot(xamlRoot).Count > 0)
            {
                if (point.Properties.IsXButton1Pressed) navigation.Back();
                else navigation.Forward();
            }
        }
    }

    // The shared player is a separate island; its events never bubble through RootLayout.
    internal void AttachEmbeddedNavigationInput(PlayerViewModel player)
    {
        if (player.Window is not MainPlayerHost host || !IsCurrentEmbeddedHost(host, player)
            || host.XamlRoot?.Content is not UIElement root) return;
        if (ReferenceEquals(_embeddedNavigationOwner, player) && ReferenceEquals(_embeddedNavigationRoot, root)) return;
        if (_embeddedNavigationOwner is { } previous) DetachEmbeddedNavigationInput(previous);
        _embeddedNavigationOwner = player;
        _embeddedNavigationRoot = root;
        root.PreviewKeyDown += OnEmbeddedNavigationKeyDown;
        root.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(OnEmbeddedNavigationPointerPressed), true);
    }

    internal void DetachEmbeddedNavigationInput(PlayerViewModel expectedPlayer)
    {
        if (!ReferenceEquals(_embeddedNavigationOwner, expectedPlayer)) return;
        if (_embeddedNavigationRoot is { } root)
        {
            root.PreviewKeyDown -= OnEmbeddedNavigationKeyDown;
            root.RemoveHandler(UIElement.PointerPressedEvent, new PointerEventHandler(OnEmbeddedNavigationPointerPressed));
        }
        _embeddedNavigationOwner = null;
        _embeddedNavigationRoot = null;
    }

    private bool IsEmbeddedNavigationCurrent(object sender)
        => ReferenceEquals(sender, _embeddedNavigationRoot) && _embeddedNavigationOwner is { Window: MainPlayerHost host } player
            && IsCurrentEmbeddedHost(host, player);

    private void OnEmbeddedNavigationPointerPressed(object sender, PointerRoutedEventArgs args)
    {
        if (IsEmbeddedNavigationCurrent(sender)) HandleNavigationPointer((UIElement)sender, args);
    }

    private void OnEmbeddedNavigationKeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (IsEmbeddedNavigationCurrent(sender)) HandleNavigationKey((UIElement)sender, args);
    }

    private void OnNavigationKeyDown(object sender, KeyRoutedEventArgs args)
        => HandleNavigationKey(RootLayout, args);

    private void HandleNavigationKey(UIElement root, KeyRoutedEventArgs args)
    {
        if (args.Handled || _isTerminalClosePermitted) return;
        if (RootLayout.TryHandleImageLightboxKeyDown(args)) return;
        var key = args.Key;
        var back = key == Windows.System.VirtualKey.Left && AppToolkit.IsOnlyAltPressed()
            || key == Windows.System.VirtualKey.GoBack && AppToolkit.NotModifierKeyPressed();
        var forward = key == Windows.System.VirtualKey.Right && AppToolkit.IsOnlyAltPressed()
            || key == Windows.System.VirtualKey.GoForward && AppToolkit.NotModifierKeyPressed();
        if (!back && !forward && AppToolkit.NotModifierKeyPressed()
            && key is Windows.System.VirtualKey.Back or Windows.System.VirtualKey.Escape)
        {
            // Editing and popup dismissal keep their existing local key behavior.
            if (IsNavigationEditing(args.OriginalSource, root)) return;
            back = true;
        }
        if (!back && !forward) return;
        args.Handled = true;
        if (args.KeyStatus.WasKeyDown) return;
        if (back) RootLayout.ViewModel.Back();
        else RootLayout.ViewModel.Forward();
    }

    private static bool IsNavigationEditing(object source, UIElement root)
    {
        for (var current = source as DependencyObject; current is not null; current = VisualTreeHelper.GetParent(current))
        {
            if (current is TextBox or PasswordBox or RichEditBox or ContentDialog) return true;
            if (ReferenceEquals(current, root)) break;
        }
        return false;
    }

    /// <summary>All Back entries dismiss transient UI before touching presentation or history.</summary>
    internal bool TryDismissNavigationTransient()
    {
        var player = this.Get<AppViewModel>().EmbeddedPlayer;
        var playerRoot = player?.Window?.XamlRoot?.Content as UIElement;
        var roots = new[] { RootLayout.XamlRoot, playerRoot?.XamlRoot }.OfType<XamlRoot>().Distinct().ToArray();
        var popups = roots.SelectMany(VisualTreeHelper.GetOpenPopupsForXamlRoot).ToArray();
        foreach (var popup in popups.Reverse())
        {
            if (WalkVisualTree(popup.Child).OfType<ContentDialog>().FirstOrDefault() is { } dialog)
            {
                dialog.Hide(); // Complete ShowAsync through its real owner, not by hiding its Popup.
                return true;
            }
        }

        if (RootLayout.IsImageLightboxOpen)
        {
            RootLayout.CloseImageLightbox();
            return true;
        }

        if (WalkVisualTree(playerRoot).OfType<PlayerOverlay>().FirstOrDefault()?.TryDismissNavigationTransient() == true)
            return true;
        if (RootLayout.TryDismissNavigationPane()) return true;
        if (player?.IsSubtitleSettingsVisible == true)
        {
            player.IsSubtitleSettingsVisible = false;
            return true;
        }

        if (popups.Length == 0) return false;
        // Main-root attached/context/button flyouts are closed through FlyoutBase.Hide.
        foreach (var node in roots.SelectMany(root => WalkVisualTree(root.Content)))
        {
            var flyout = node switch
            {
                Button { Flyout.IsOpen: true } button => button.Flyout,
                UIElement { ContextFlyout.IsOpen: true } element => element.ContextFlyout,
                FrameworkElement element => FlyoutBase.GetAttachedFlyout(element),
                _ => null,
            };
            if (flyout?.IsOpen == true)
            {
                flyout.Hide();
                return true;
            }
            if (node is ComboBox { IsDropDownOpen: true } comboBox)
            {
                comboBox.IsDropDownOpen = false;
                return true;
            }
        }

        // Remaining popup controls use their existing IsOpen dismissal surface.
        popups[^1].IsOpen = false;
        return true;
    }

    private static IEnumerable<DependencyObject> WalkVisualTree(DependencyObject? root)
    {
        if (root is null) yield break;
        var pending = new Stack<DependencyObject>();
        pending.Push(root);
        while (pending.TryPop(out var node))
        {
            yield return node;
            for (var index = VisualTreeHelper.GetChildrenCount(node) - 1; index >= 0; index--)
                pending.Push(VisualTreeHelper.GetChild(node, index));
        }
    }

    private void OnRootLayoutLoaded(object sender, RoutedEventArgs e)
    {
        var keyboardSource = InputKeyboardSource.GetForIsland(RootLayout.XamlRoot?.ContentIsland);
        if (ReferenceEquals(_keyboardSource, keyboardSource)) return;
        if (_keyboardSource is not null)
        {
            _keyboardSource.KeyDown -= OnWindowKeyDown;
            _keyboardSource.KeyUp -= OnWindowKeyUp;
        }
        _keyboardSource = keyboardSource;
        _keyboardSource.KeyDown += OnWindowKeyDown;
        _keyboardSource.KeyUp += OnWindowKeyUp;
    }

    private bool IsCursorInWindow()
    {
        var isSuccess = PInvoke.GetCursorPos(out var point);
        if (!isSuccess)
        {
            return false;
        }

        if (AppWindow is null || !AppWindow.IsVisible)
        {
            return false;
        }

        var handle = this.GetWindowHandle();
        isSuccess = PInvoke.GetClientRect(new(handle), out var clientRect);
        if (!isSuccess)
        {
            return false;
        }

        var lt = new System.Drawing.Point(clientRect.X, clientRect.Y);
        isSuccess = PInvoke.ClientToScreen(new(handle), ref lt);
        if (!isSuccess)
        {
            return false;
        }

        var rb = new System.Drawing.Point(clientRect.X + clientRect.Width, clientRect.Y + clientRect.Height);
        isSuccess = PInvoke.ClientToScreen(new(handle), ref rb);
        if (!isSuccess)
        {
            return false;
        }

        return point.X >= lt.X && point.X <= rb.X && point.Y >= lt.Y && point.Y <= rb.Y;
    }

    private bool IsForegroundWindow()
    {
        var handle = PInvoke.GetForegroundWindow();
        return handle.Equals(new(this.GetWindowHandle()));
    }
}
