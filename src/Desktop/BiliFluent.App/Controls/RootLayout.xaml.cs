// Copyright (c) Bili Copilot. All rights reserved.

using System.ComponentModel;
using BiliCopilot.UI.Controls.Dialogs;
using BiliCopilot.UI.Diagnostics;
using BiliCopilot.UI.Forms;
using BiliCopilot.UI.Hosting;
using BiliCopilot.UI.Live.Application;
using BiliCopilot.UI.Pages.Overlay;
using BiliCopilot.UI.ViewModels.Core;
using BiliCopilot.UI.ViewModels.View;
using Microsoft.Extensions.Logging;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Richasy.BiliKernel.Models.Appearance;
using Richasy.WinUIKernel.Share.Base;
using Richasy.WinUIKernel.Share.ViewModels;

namespace BiliCopilot.UI.Controls;

/// <summary>
/// 根布局，用于包裹整个应用程序的布局.
/// </summary>
public sealed partial class RootLayout : RootLayoutBase
{
    /// <summary>与 App.xaml 的 <c>WindowNarrowMinWidth</c> 对齐的兜底值.</summary>
    private const double FallbackNarrowMinWidth = 850d;

    private const string NarrowMinWidthResourceKey = "WindowNarrowMinWidth";

    private readonly AppViewModel _appViewModel;
    private readonly double _narrowMinWidth;
    private readonly string _primaryTitle;
    private readonly DispatcherQueue _dispatcher;
    private readonly RootChromeRegionAuthority _chromeRegions;
    private double _lastChromeScale = 1d;
    private NonClientRegionSink? _chromeSink;
    private XamlRoot? _chromeXamlRoot;
    private bool _chromeCompact;
    private double _chromeCompactThreshold;
    private bool _chromeWindowActive = true;
    private PlayerViewModel? _embeddedViewModel;
    private Rect? _playerLayerBounds;
    private PropertyChangedEventHandler? _navigationChanged;
    private NavigationViewModel? _navigationOwner;
    private long _scopeEpoch;
    private bool _stateLoaded;
    private bool _navigationInitialized;
    private bool _isNarrow;
    private object? _notificationScope;
    private object? _notificationInitializationIdentity;
    private NavigationViewModel? _initialNavigationOwner;
    private bool _notificationNavigationSucceeded;
    private bool _notificationClosed;
    private static int _telemetryConsentPrompted;

    internal PageActivationScope NavigationActivationScope => MainFrame.ActivationScope;

    internal PlayerViewModel? ActiveEmbeddedPlayer
        => EmbeddedPlayerHost.Visibility == Visibility.Visible ? _embeddedViewModel : null;

    internal ArticleReaderPageViewModel? ActiveArticleReader
        => NavigationContentHost.Visibility == Visibility.Visible
            && OverlayFrame.GetCurrentContent() is ArticleReaderPage article
            && ((IPageActivationHost)OverlayFrame).IsPageActive(article) ? article.ViewModel : null;

    /// <summary>
    /// Initializes a new instance of the <see cref="RootLayout"/> class.
    /// </summary>
    public RootLayout()
    {
        InitializeComponent();
        _appViewModel = this.Get<AppViewModel>();
        _primaryTitle = ChromeTitle.Text ?? string.Empty;
        _narrowMinWidth = TryGetNarrowMinWidth();
        _dispatcher = DispatcherQueue;
        _chromeRegions = new RootChromeRegionAuthority(
            publish => _dispatcher.TryEnqueue(DispatcherQueuePriority.Low, () => publish()),
            MeasureChromeRegions,
            ResolveChromeSink);
        ActualThemeChanged += OnChromeThemeChanged;
        LayoutGrid.SizeChanged += OnLayoutGridSizeChanged;
        MainGrid.LayoutUpdated += OnPlayerLayerLayoutUpdated;
        Loaded += OnRootLoaded;
        Unloaded += OnRootUnloaded;
        NavigationContentHost.RegisterPropertyChangedCallback(VisibilityProperty, OnNavigationContentVisibilityChanged);
    }

    /// <summary>
    /// 获取当前实际应用的标题栏呈现模式（无嵌入式会话时归为 <see cref="PlayerPresentationMode.Normal"/>）.
    /// </summary>
    public PlayerPresentationMode TitleBarPresentation { get; private set; }

    /// <summary>
    /// 在标题栏内容/可见性/布局状态应用完成后发布当前呈现模式.
    /// </summary>
    public event EventHandler<PlayerPresentationMode>? ActiveTitleBarChanged;

    /// <summary>
    /// 主窗口激活状态：失去焦点时标题与返回按钮变淡（与原共享标题栏一致），不写入任何原生区域.
    /// </summary>
    /// <param name="isActive">窗口是否处于激活状态.</param>
    internal void SetChromeWindowActivation(bool isActive)
    {
        _chromeWindowActive = isActive;
        VisualStateManager.GoToState(this, isActive ? nameof(ChromeWindowActive) : nameof(ChromeWindowInactive), false);
    }

    /// <summary>
    /// 主窗口关闭：主标题栏区域的唯一写入者退役，之后任何排队回调都不再写入（包括清除）.
    /// </summary>
    internal void RetireRootChrome()
    {
        ImageLightbox.Close();
        _notificationClosed = true;
        RetireNotificationScope();
        _chromeRegions.Retire();
    }

    public bool IsImageLightboxOpen => ImageLightbox.IsOpen;

    public void ShowImageLightbox(BiliImage image, IReadOnlyList<BiliImage>? images = null)
        => ImageLightbox.Show(image, images);

    public void CloseImageLightbox()
        => ImageLightbox.Close();

    internal bool TryHandleImageLightboxKeyDown(KeyRoutedEventArgs args)
        => ImageLightbox.TryHandleKeyDown(args);

    internal bool TryHandleImageLightboxIslandKeyDown(KeyEventArgs args)
        => ImageLightbox.TryHandleIslandKeyDown(args);

    public void TryFocusSearchBox()
        => SearchBox.Focus(FocusState.Programmatic);

    /// <summary>
    /// 绑定嵌入式播放器视图，并返回供宿主定位原生子窗口的视频占位元素.
    /// </summary>
    /// <param name="viewModel">当前 New 播放器视图模型.</param>
    /// <returns>视频占位元素（<c>VideoSlot</c>）.</returns>
    public FrameworkElement ShowEmbeddedPlayer(PlayerViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);

        // Attach also resumes an explicitly released/temporarily unloaded view for the same VM.
        _embeddedViewModel = viewModel;
        var slot = EmbeddedPlayerHost.Attach(viewModel);

        EmbeddedPlayerHost.Visibility = Visibility.Visible;
        NavigationContentHost.Visibility = Visibility.Collapsed;
        ErrorTelemetryContext.RecordPage(viewModel.IsLiveMedia ? "LivePlayerPage" : "VideoPlayerPage");
        ApplyPlayerPresentation(viewModel.Presentation);
        return slot;
    }

    /// <summary>Forward the main window's existing rendering-occlusion lease factory.</summary>
    internal void SetEmbeddedPlayerRenderingSuspensionFactory(Func<IDisposable> suspendRendering)
    {
        EmbeddedPlayerHost.SetRenderingSuspensionFactory(suspendRendering);
        ImageLightbox.SetRenderingSuspensionFactory(suspendRendering);
    }

    /// <summary>
    /// 应用播放器呈现模式：仅调整播放层内部布局、外壳与唯一标题栏的外观，不接触会话或原生宿主.
    /// </summary>
    /// <param name="mode">目标呈现模式.</param>
    public void ApplyPlayerPresentation(PlayerPresentationMode mode)
    {
        if (_embeddedViewModel is null)
        {
            // 无活动嵌入式会话时保持常规外壳状态（例如宿主释放晚于清理）.
            ApplyPresentation(PlayerPresentationMode.Normal);
            return;
        }

        // Keep the full-window layer in place until the restored native client rectangle is final.
        if (mode != PlayerPresentationMode.FullScreen && TitleBarPresentation == PlayerPresentationMode.FullScreen
            && _embeddedViewModel.Window is MainPlayerHost { IsPresenterChanging: true }) return;
        EmbeddedPlayerHost.SetPresentationMode(mode);
        ApplyPresentation(mode);
    }

    /// <summary>Restore navigation immediately on close without releasing the still-owned playback view.</summary>
    internal void HideEmbeddedPlayer(PlayerViewModel expectedViewModel)
    {
        if (!ReferenceEquals(_embeddedViewModel, expectedViewModel)) return;
        EmbeddedPlayerHost.Visibility = Visibility.Collapsed;
        NavigationContentHost.Visibility = Visibility.Visible;
        ApplyPresentation(PlayerPresentationMode.Normal);
    }

    /// <summary>
    /// 身份护栏：仅当传入视图模型仍是当前嵌入式会话时移除播放层并恢复原导航内容，不执行额外后退.
    /// </summary>
    /// <param name="expectedViewModel">调用方期望被清理的视图模型.</param>
    public void ClearEmbeddedPlayer(PlayerViewModel expectedViewModel)
    {
        if (!ReferenceEquals(_embeddedViewModel, expectedViewModel))
        {
            return;
        }

        _embeddedViewModel = null;
        EmbeddedPlayerHost.Release();
        EmbeddedPlayerHost.Visibility = Visibility.Collapsed;
        NavigationContentHost.Visibility = Visibility.Visible;
        ApplyPresentation(PlayerPresentationMode.Normal);
    }

    private Task CloseEmbeddedLiveForNavigationAsync()
    {
        // App.CloseEmbeddedPlayerAsync has already captured and published the current live VM
        // (or pre-host opening). Never recapture a successor here.
        return this.Get<LiveApplicationBridge>().WaitForNavigationLiveCloseAsync();
    }

    /// <inheritdoc/>
    protected override void OnControlLoaded()
    {
        if (_navigationInitialized) return;
        _navigationInitialized = true;
        ViewModel.Initialize(NavView, MainFrame, OverlayFrame, CloseEmbeddedLiveForNavigationAsync);

        var selectedItem = ViewModel.MenuItems.FirstOrDefault(p => p.IsSelected);
        var navigation = ViewModel;
        _initialNavigationOwner = navigation;
        var initialization = _notificationInitializationIdentity = new object();
        _notificationNavigationSucceeded = false;
        EnsureNotificationScope();
        // Even with every menu item hidden, observe the existing real navigation barrier.
        _ = CompleteInitialNavigationAsync(navigation, selectedItem, initialization);
    }

    private object EnsureNotificationScope()
    {
        if (_notificationScope is { } current) return current;
        var owner = _notificationScope = new object();
        var navigation = ViewModel;
        App.Current.BeginNotificationRoot(owner, () => !_notificationClosed && IsLoaded
            && ReferenceEquals(_notificationScope, owner) && ReferenceEquals(ViewModel, navigation)
            && XamlRoot is { } root && _appViewModel.Windows.OfType<BiliCopilot.UI.Forms.MainWindow>()
                .Any(window => ReferenceEquals(window.Content?.XamlRoot, root)));
        return owner;
    }

    private async Task CompleteInitialNavigationAsync(NavigationViewModel navigation,
        AppNavigationItemViewModel? selectedItem, object initialization)
    {
        try
        {
            Action? selectAndNavigate = null;
            if (selectedItem is not null)
            {
                selectAndNavigate = () =>
                {
                    NavView.SelectedItem = selectedItem;
                    selectedItem.NavigateCommand.Execute(navigation.StartupPopularSection);
                };
            }
            await navigation.NavigateInitialAsync(selectAndNavigate);
        }
        catch (Exception)
        {
            // The task is observed here even if the selected command failed before queuing.
            // Existing navigation observation retains close errors; never manufacture readiness.
            this.Get<ILogger<App>>().LogWarning("通知初始导航未完成。");
            if (ReferenceEquals(_notificationInitializationIdentity, initialization)
                && ReferenceEquals(ViewModel, navigation)) RetireNotificationScope();
            return;
        }
        if (_notificationClosed || !ReferenceEquals(_notificationInitializationIdentity, initialization)
            || !ReferenceEquals(_initialNavigationOwner, navigation)) return;
        // Record this producer independently of the live load/view binding. Publication checks it below.
        // No per-load owner was captured by this worker, so success can survive temporary unload.
        _notificationNavigationSucceeded = true;
        PublishNotificationNavigation();
        ScheduleTelemetryConsentPrompt();
    }

    private void PublishNotificationNavigation()
    {
        if (_notificationClosed || !IsLoaded || !_notificationNavigationSucceeded
            || !ReferenceEquals(ViewModel, _initialNavigationOwner) || _notificationScope is not { } owner) return;
        App.Current.CompleteNotificationNavigation(owner); // Only the current load's lease can publish.
    }

    private void RetireNotificationScope()
    {
        if (_notificationScope is not { } owner) return;
        _notificationScope = null;
        App.Current.RetireNotificationRoot(owner);
    }

    // The shared base owns the one-time navigation setup only. These subscriptions
    // must survive repeated Root loads, independently of its one-shot hooks.
    private void OnRootLoaded(object sender, RoutedEventArgs e)
    {
        if (!_notificationClosed)
        {
            EnsureNotificationScope();
            PublishNotificationNavigation();
        }
        if (_stateLoaded) return;
        _stateLoaded = true;
        MainFrame.ActivationScope.ActivationChanged += OnPageActivationChanged;
        var scope = ++_scopeEpoch;
        _navigationOwner = ViewModel;
        var navigation = _navigationOwner;
        _navigationChanged = (source, args) =>
        {
            if (ReferenceEquals(source, navigation) && args.PropertyName is nameof(NavigationViewModel.IsOverlayOpen)
                or nameof(NavigationViewModel.IsTopNavBarShown) or nameof(NavigationViewModel.CanGoBack))
                QueueScopeUpdate(scope, () =>
                {
                    if (ReferenceEquals(navigation, ViewModel)) ApplyTitleBarChrome();
                });
        };
        navigation.PropertyChanged += _navigationChanged;
        AttachChromeXamlRoot();
        UpdatePlayerLayerLayout();
        var shellWidth = LayoutGrid.Width > 0 ? LayoutGrid.Width : LayoutGrid.ActualWidth;
        _isNarrow = shellWidth > 0 && shellWidth < _narrowMinWidth;
        VisualStateManager.GoToState(this, _isNarrow ? nameof(NarrowState) : nameof(WideState), false);
        SetChromeWindowActivation(_chromeWindowActive);
        ApplyTitleBarChrome();
        UpdatePageAutomationIdentities();
        UpdateChromeRegionOwnership();
        ScheduleTelemetryConsentPrompt();
    }

    private void ScheduleTelemetryConsentPrompt()
    {
        if (_notificationClosed || !IsLoaded || !_appViewModel.IsMainContentReady
            || !ErrorTelemetryReporter.NeedsFirstRunConsent())
        {
            return;
        }

        if (Interlocked.CompareExchange(ref _telemetryConsentPrompted, 1, 0) != 0)
        {
            return;
        }

        if (!_dispatcher.TryEnqueue(DispatcherQueuePriority.Low, () => _ = ShowTelemetryConsentDialogAsync()))
        {
            Interlocked.Exchange(ref _telemetryConsentPrompted, 0);
        }
    }

    private async Task ShowTelemetryConsentDialogAsync()
    {
        var shown = false;
        try
        {
            for (var attempt = 0; attempt < 20; attempt++)
            {
                if (_notificationClosed || !IsLoaded || !_appViewModel.IsMainContentReady)
                {
                    return;
                }

                if (XamlRoot is { } root && !HasOpenContentDialog(root))
                {
                    if (!ErrorTelemetryReporter.NeedsFirstRunConsent())
                    {
                        shown = true;
                        return;
                    }

                    shown = true;
                    using var rendering = _appViewModel.Windows.OfType<MainWindow>().FirstOrDefault()?.SuspendEmbeddedPlayerRendering();
                    var dialog = new TelemetryConsentDialog
                    {
                        XamlRoot = root,
                        RequestedTheme = ActualTheme,
                    };

                    var result = await dialog.ShowAsync();
                    if (result == ContentDialogResult.Primary)
                    {
                        var enabled = dialog.IsTelemetryEnabled;
                        ErrorTelemetryReporter.RecordConsentChoice(enabled);
                        this.Get<SettingsPageViewModel>().SyncErrorTelemetrySetting(enabled);
                    }

                    return;
                }

                await Task.Delay(300);
            }
        }
        catch (Exception ex)
        {
            this.Get<ILogger<RootLayout>>().LogWarning(ex, "首次匿名错误报告确认弹窗展示失败。");
        }
        finally
        {
            if (!shown)
            {
                Interlocked.Exchange(ref _telemetryConsentPrompted, 0);
            }
        }
    }

    private static bool HasOpenContentDialog(XamlRoot xamlRoot)
    {
        foreach (var popup in VisualTreeHelper.GetOpenPopupsForXamlRoot(xamlRoot))
        {
            if (ContainsContentDialog(popup.Child))
            {
                return true;
            }
        }

        return false;
    }

    private static bool ContainsContentDialog(DependencyObject? root)
    {
        if (root is null)
        {
            return false;
        }

        var stack = new Stack<DependencyObject>();
        stack.Push(root);
        while (stack.TryPop(out var node))
        {
            if (node is ContentDialog)
            {
                return true;
            }

            for (var i = VisualTreeHelper.GetChildrenCount(node) - 1; i >= 0; i--)
            {
                stack.Push(VisualTreeHelper.GetChild(node, i));
            }
        }

        return false;
    }

    private void OnRootUnloaded(object sender, RoutedEventArgs e)
    {
        RetireNotificationScope();
        if (!_stateLoaded) return;
        _stateLoaded = false;
        MainFrame.ActivationScope.ActivationChanged -= OnPageActivationChanged;
        UpdatePageAutomationIdentities();
        _scopeEpoch++;
        // A temporary unload stops publishing (queued callbacks become stale) without touching the native rects;
        // the next load re-measures and replaces them.
        _chromeRegions.Deactivate(clearNative: false);
        DetachChromeXamlRoot();
        if (_navigationOwner is not null) _navigationOwner.PropertyChanged -= _navigationChanged;
        _navigationOwner = null;
        _navigationChanged = null;
    }

    private bool IsCurrentScope(long scope) => _stateLoaded && IsLoaded && scope == _scopeEpoch;

    private void OnPageActivationChanged(object? sender, EventArgs e)
        => UpdatePageAutomationIdentities();

    private void OnNavigationContentVisibilityChanged(DependencyObject sender, DependencyProperty property)
        => UpdatePageAutomationIdentities();

    private void UpdatePageAutomationIdentities()
    {
        UpdatePageAutomationIdentity(MainFrame, MainFrame.GetCurrentContent() as UIElement);
        UpdatePageAutomationIdentity(OverlayFrame, OverlayFrame.GetCurrentContent() as UIElement);
    }

    private void UpdatePageAutomationIdentity(FrameworkElement container, UIElement? page)
    {
        var isActive = page is not null && _stateLoaded && IsLoaded
            && NavigationContentHost.Visibility == Visibility.Visible
            && ((IPageActivationHost)container).IsPageActive(page);
        var identity = PageAutomationIdentity.Create(page?.GetType().Name,
            page is null ? null : AutomationProperties.GetName(page), isActive);
        AutomationProperties.SetName(container, identity.Name);
        AutomationProperties.SetItemStatus(container, identity.ItemStatus);
    }

    private void QueueScopeUpdate(long scope, Action update)
        => _dispatcher.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            if (IsCurrentScope(scope)) update();
        });

    /// <summary>
    /// 全屏与小窗：播放层覆盖整个客户区，保留其下外壳的布局与纯视觉标题区.
    /// 旧的全窗口（FullWindow）已不再面向用户，按常规呈现处理；枚举值保留给旧数据归一化.
    /// </summary>
    private static bool IsPlayerChromeMode(PlayerPresentationMode mode)
        => mode is PlayerPresentationMode.CompactOverlay or PlayerPresentationMode.FullScreen;

    private static PlayerPresentationMode NormalizeTitleBarMode(PlayerPresentationMode mode)
        => IsPlayerChromeMode(mode) ? mode : PlayerPresentationMode.Normal;

    private static double TryGetNarrowMinWidth()
    {
        if (Application.Current is { } app
            && app.Resources.TryGetValue(NarrowMinWidthResourceKey, out var value)
            && value is double width
            && width > 0)
        {
            return width;
        }

        return FallbackNarrowMinWidth;
    }

    /// <summary>
    /// 应用呈现：只改变播放层的覆盖范围与原生标题栏区域所有权，外壳布局保持不变.
    /// </summary>
    private void ApplyPresentation(PlayerPresentationMode mode)
    {
        var titleBarMode = NormalizeTitleBarMode(mode);
        var modeChanged = TitleBarPresentation != titleBarMode;
        TitleBarPresentation = titleBarMode;
        UpdateChromeRegionOwnership(modeChanged);
        UpdatePlayerLayerLayout(applyMode: true);
        if (titleBarMode == PlayerPresentationMode.Normal) ApplyTitleBarChrome();
        ActiveTitleBarChanged?.Invoke(this, titleBarMode);
    }

    private void OnPlayerLayerLayoutUpdated(object? sender, object args)
    {
        if (EmbeddedPresentationLayer.Visibility == Visibility.Visible) UpdatePlayerLayerLayout();
    }

    private void UpdatePlayerLayerLayout(bool applyMode = false)
        => TryChrome(nameof(UpdatePlayerLayerLayout), () => ApplyPlayerLayerGeometry(applyMode));

    /// <summary>Apply only the visual layer geometry, retaining valid measurements across presenter transitions.</summary>
    /// <param name="applyMode">Whether this is the presentation's final layout commit.</param>
    private void ApplyPlayerLayerGeometry(bool applyMode)
    {
        var visibility = EmbeddedPlayerHost.Visibility == Visibility.Visible
            ? Visibility.Visible : Visibility.Collapsed;
        if (EmbeddedPresentationLayer.Visibility != visibility) EmbeddedPresentationLayer.Visibility = visibility;
        // Normal video/Live panels inherit the window backdrop; only an active full-window layer paints black.
        if (visibility == Visibility.Visible && IsPlayerChromeMode(TitleBarPresentation))
            EmbeddedPresentationLayer.Background ??= new SolidColorBrush(Colors.Black);
        else if (EmbeddedPresentationLayer.Background is not null)
            EmbeddedPresentationLayer.Background = null;
        if (XamlRoot is not { } root) return;

        var size = root.Size;
        var width = GetValidChromeLength(size.Width, WindowLayout.Width, "XamlRoot.Size.Width");
        var height = GetValidChromeLength(size.Height, WindowLayout.Height, "XamlRoot.Size.Height");
        if (width <= 0 || height <= 0) return;
        if (WindowLayout.Width != width) WindowLayout.Width = width;
        if (WindowLayout.Height != height) WindowLayout.Height = height;
        var kind = ResolveChromeWindow()?.Presenter.Kind;
        // Keep the shell's previous measure/arrange size while playback covers it. Native FullScreen/compact
        // can be published before the logical mode; that presenter guard also prevents an intermediate page resize.
        if (TitleBarPresentation == PlayerPresentationMode.Normal && kind == AppWindowPresenterKind.Overlapped)
        {
            if (LayoutGrid.Width != width) LayoutGrid.Width = width;
            if (LayoutGrid.Height != height) LayoutGrid.Height = height;
        }
        if (visibility != Visibility.Visible) return;
        if (!applyMode && TitleBarPresentation == PlayerPresentationMode.FullScreen && kind != AppWindowPresenterKind.FullScreen)
            return; // The old full-window rectangle stays covered until the presentation's final commit.

        Rect bounds;
        if (IsPlayerChromeMode(TitleBarPresentation)) bounds = new Rect(0, 0, width, height);
        else
        {
            var playerWidth = GetValidChromeLength(MainGrid.ActualWidth, _playerLayerBounds?.Width ?? 0, "MainGrid.ActualWidth");
            var playerHeight = GetValidChromeLength(MainGrid.ActualHeight, _playerLayerBounds?.Height ?? 0, "MainGrid.ActualHeight");
            if (playerWidth <= 0 || playerHeight <= 0) return;
            var origin = MainGrid.TransformToVisual(WindowLayout).TransformPoint(new Windows.Foundation.Point(0, 0));
            var left = GetValidChromeLength(origin.X, _playerLayerBounds?.X ?? 0, "MainGrid.Origin.X");
            var top = GetValidChromeLength(origin.Y, _playerLayerBounds?.Y ?? 0, "MainGrid.Origin.Y");
            bounds = new Rect(left, top, playerWidth, playerHeight);
        }
        if (_playerLayerBounds?.Equals(bounds) == true) return;
        Canvas.SetLeft(EmbeddedPresentationLayer, bounds.X);
        Canvas.SetTop(EmbeddedPresentationLayer, bounds.Y);
        EmbeddedPresentationLayer.Width = bounds.Width;
        EmbeddedPresentationLayer.Height = bounds.Height;
        // Cache only an applied rectangle so transient assignment failures can be retried.
        _playerLayerBounds = bounds;
    }

    /// <summary>
    /// 唯一持久主标题栏只保留 Store 主外观（图标/标题/顶部导航/搜索/账户）；
    /// 全屏/小窗时该行仍保留在播放层下方，由 <see cref="RootChromeRegionAuthority"/> 收回其原生区域.
    /// </summary>
    private void ApplyTitleBarChrome()
        => TryChrome(nameof(ApplyTitleBarChrome), () =>
        {
            HeaderHost.Visibility = ViewModel.IsTopNavBarShown ? Visibility.Visible : Visibility.Collapsed;
            SearchBox.Visibility = Visibility.Visible;
            FooterHost.Visibility = Visibility.Visible;
            UpdateChromeBackButtonVisibility();
            ApplyChromeTitle();
            _chromeRegions.Request();
        });

    private void UpdateChromeBackButtonVisibility()
    {
        var canGoBack = ViewModel.CanGoBack || HasNavigationPaneToDismiss;
        ChromeBackButton.Visibility = canGoBack ? Visibility.Visible : Visibility.Collapsed;
        ChromeBackButton.IsEnabled = canGoBack;
        _chromeRegions.Request();
    }

    internal bool HasNavigationPaneToDismiss => _stateLoaded && IsLoaded
        && TitleBarPresentation == PlayerPresentationMode.Normal && NavView.IsPaneOpen
        && NavView.DisplayMode is NavigationViewDisplayMode.Compact or NavigationViewDisplayMode.Minimal;

    internal bool TryDismissNavigationPane()
    {
        if (!HasNavigationPaneToDismiss) return false;
        NavView.IsPaneOpen = false; // The temporary overlay pane never adds or consumes a history visit.
        UpdateChromeBackButtonVisibility();
        return true;
    }

    private void OnNavigationPanePresentationChanged(NavigationView sender, object args)
    {
        if (!_stateLoaded || !IsLoaded) return;
        UpdateChromeBackButtonVisibility();
    }

    /// <summary>
    /// Root chrome owns only the main window's Normal regions; the compact island owns its own input window.
    /// </summary>
    /// <param name="modeChanged">Whether to retire the previous presentation's chrome regions first.</param>
    private void UpdateChromeRegionOwnership(bool modeChanged = false)
        => TryChrome(nameof(UpdateChromeRegionOwnership), () =>
        {
            if (modeChanged) _chromeRegions.Deactivate();
            if (_stateLoaded && IsLoaded && TitleBarPresentation == PlayerPresentationMode.Normal)
            {
                _chromeRegions.Activate();
                UpdateChromeInsets();
                ApplyCaptionButtonColors();
            }
            else if (_stateLoaded)
            {
                _chromeRegions.Deactivate();
            }
        });

    private void ApplyChromeTitle()
        => TryChrome(nameof(ApplyChromeTitle), () =>
        {
            // Narrow windows drop the title text (as before); a squeezed search box also borrows its space.
            ChromeTitle.Visibility = !_isNarrow && !_chromeCompact && !string.IsNullOrEmpty(_primaryTitle)
                ? Visibility.Visible : Visibility.Collapsed;
            ChromeSearchArea.HorizontalAlignment = _chromeCompact ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
            ChromeSearchArea.Margin = _chromeCompact ? new Thickness(16, 0, 16, 0) : new Thickness(0);
        });

    private void OnLayoutGridSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!_stateLoaded) return;
        var narrow = e.NewSize.Width < _narrowMinWidth;
        if (narrow == _isNarrow)
        {
            return;
        }

        _isNarrow = narrow;
        // Use the frozen shell width, not fullscreen's temporary Window width, for its responsive chrome.
        VisualStateManager.GoToState(this, narrow ? nameof(NarrowState) : nameof(WideState), false);
        ApplyChromeTitle();
        _chromeRegions.Request();
    }

    private void OnChromeSizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateChromeInsets();
        UpdateChromeDisplayMode();
        _chromeRegions.Request();
    }

    private void OnChromePartSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (ReferenceEquals(sender, ChromeSearchArea)) UpdateChromeDisplayMode();
        _chromeRegions.Request();
    }

    private void UpdateChromeDisplayMode()
    {
        if (!_stateLoaded || MainTitleBar.Visibility != Visibility.Visible || MainTitleBar.ActualWidth <= 0) return;
        var required = SearchBox.MinWidth + SearchBox.Margin.Left + SearchBox.Margin.Right;
        var (compact, threshold) = RootChromeCompactState.Next(_chromeCompact, _chromeCompactThreshold,
            MainTitleBar.ActualWidth, ChromeSearchColumn.ActualWidth, required);
        _chromeCompactThreshold = threshold;
        if (compact == _chromeCompact) return;
        _chromeCompact = compact;
        ApplyChromeTitle();
    }

    private void OnChromeThemeChanged(FrameworkElement sender, object args) => ApplyCaptionButtonColors();

    private void AttachChromeXamlRoot()
    {
        if (ReferenceEquals(_chromeXamlRoot, XamlRoot)) return;
        DetachChromeXamlRoot();
        _chromeXamlRoot = XamlRoot;
        if (_chromeXamlRoot is not null) _chromeXamlRoot.Changed += OnChromeXamlRootChanged;
    }

    private void DetachChromeXamlRoot()
    {
        if (_chromeXamlRoot is not null) _chromeXamlRoot.Changed -= OnChromeXamlRootChanged;
        _chromeXamlRoot = null;
    }

    private void OnChromeXamlRootChanged(XamlRoot sender, XamlRootChangedEventArgs args)
    {
        if (!ReferenceEquals(sender, _chromeXamlRoot)) return;
        UpdatePlayerLayerLayout();
        // DPI moves change both the caption-button insets and every physical rect.
        UpdateChromeInsets();
        _appViewModel.Windows.OfType<MainWindow>().FirstOrDefault()?.UpdateTelemetryDisplayMetrics();
        _chromeRegions.Request();
    }

    private AppWindow? ResolveChromeWindow()
        => XamlRoot?.ContentIslandEnvironment is { } environment ? AppWindow.GetFromWindowId(environment.AppWindowId) : null;

    private IRootChromeRegionSink? ResolveChromeSink()
    {
        if (XamlRoot?.ContentIslandEnvironment is not { } environment) return null;
        var id = environment.AppWindowId;
        if (_chromeSink is null || _chromeSink.WindowId.Value != id.Value) _chromeSink = new NonClientRegionSink(id);
        return _chromeSink;
    }

    /// <summary>Keep content clear of the system caption buttons (same inset rule as the replaced bar).</summary>
    private void UpdateChromeInsets()
        => TryChrome(nameof(UpdateChromeInsets), () =>
        {
            if (!_chromeRegions.IsActive || XamlRoot is not { } root || ResolveChromeWindow() is not { } window) return;
            var scale = GetValidChromeScale(root.RasterizationScale);
            var left = GetValidChromeLength(window.TitleBar.LeftInset, ChromeLeftInsetColumn.Width.Value, "TitleBar.LeftInset", scale);
            var right = GetValidChromeLength(window.TitleBar.RightInset, ChromeRightInsetColumn.Width.Value, "TitleBar.RightInset", scale);
            if (ChromeLeftInsetColumn.Width.Value != left) ChromeLeftInsetColumn.Width = new GridLength(left);
            if (ChromeRightInsetColumn.Width.Value != right) ChromeRightInsetColumn.Width = new GridLength(right);
        });

    /// <summary>Caption-button colors follow the theme while the root chrome owns the title row.</summary>
    private void ApplyCaptionButtonColors()
        => TryChrome(nameof(ApplyCaptionButtonColors), UpdateCaptionButtonColors);

    /// <summary>Apply only cosmetic native caption-button colors.</summary>
    private void UpdateCaptionButtonColors()
    {
        if (!_chromeRegions.IsActive || ResolveChromeWindow() is not { } window) return;
        var bar = window.TitleBar;
        bar.ButtonBackgroundColor = Colors.Transparent;
        bar.ButtonInactiveBackgroundColor = Colors.Transparent;
        switch (ActualTheme)
        {
            case ElementTheme.Light:
                bar.ButtonHoverBackgroundColor = Colors.LightGray;
                bar.ButtonForegroundColor = Colors.Black;
                bar.ButtonHoverForegroundColor = Colors.Black;
                bar.ButtonPressedForegroundColor = Colors.Black;
                bar.ButtonInactiveForegroundColor = Colors.Gray;
                break;
            case ElementTheme.Dark:
                bar.ButtonHoverBackgroundColor = Colors.Black;
                bar.ButtonForegroundColor = Colors.White;
                bar.ButtonHoverForegroundColor = Colors.White;
                bar.ButtonPressedForegroundColor = Colors.White;
                bar.ButtonInactiveForegroundColor = Colors.LightGray;
                break;
            default:
                bar.ButtonHoverBackgroundColor = null;
                bar.ButtonForegroundColor = null;
                bar.ButtonHoverForegroundColor = null;
                bar.ButtonPressedForegroundColor = null;
                bar.ButtonInactiveForegroundColor = null;
                break;
        }
    }

    /// <summary>
    /// Caption = the whole visible bar; passthrough = every interactive part (back, top navigation, search,
    /// footer). Coordinates are relative to the window content root, i.e. the client area.
    /// </summary>
    private RootChromeRegions? MeasureChromeRegions()
    {
        RootChromeRegions? regions = null;
        TryChrome(nameof(MeasureChromeRegions), () => regions = MeasureChromeGeometry());
        return regions;
    }

    /// <summary>Measure native chrome regions using the same validated DPI scale as the inset columns.</summary>
    private RootChromeRegions? MeasureChromeGeometry()
    {
        if (!_stateLoaded || !IsLoaded || XamlRoot is not { } root) return null;
        var scale = GetValidChromeScale(root.RasterizationScale);

        if (MainTitleBar.Visibility != Visibility.Visible) return null;
        if (PhysicalBounds(MainTitleBar, scale) is not { } caption) return null;
        var passthrough = new List<RootChromeRect>(4);
        foreach (var part in new FrameworkElement[] { ChromeBackButton, HeaderHost, SearchBox, FooterHost })
        {
            if (PhysicalBounds(part, scale) is { } rect) passthrough.Add(rect);
        }

        return new RootChromeRegions([caption], passthrough.ToArray());
    }

    private static RootChromeRect? PhysicalBounds(FrameworkElement element, double scale)
    {
        if (element.Visibility != Visibility.Visible || element.ActualWidth <= 0 || element.ActualHeight <= 0) return null;
        var origin = element.TransformToVisual(null).TransformPoint(new Windows.Foundation.Point(0, 0));
        return RootChromeGeometry.ToPhysical(origin.X, origin.Y, element.ActualWidth, element.ActualHeight, scale);
    }

    /// <summary>Retain the last finite positive DPI scale while window metrics are transitioning.</summary>
    /// <param name="scale">The raw XAML rasterization scale.</param>
    /// <returns>The current valid scale, or the last valid scale (initially one).</returns>
    private double GetValidChromeScale(double scale)
    {
        if (double.IsFinite(scale) && scale > 0)
        {
            _lastChromeScale = scale;
        }
        else
        {
            var logger = this.Get<ILogger<RootLayout>>();
            if (logger.IsEnabled(LogLevel.Debug))
            {
                logger.LogDebug(
                    "忽略无效的根布局缩放：RawScale={RawScale}, FallbackScale={FallbackScale}, Presentation={Presentation}",
                    scale, _lastChromeScale, TitleBarPresentation);
            }
        }

        return _lastChromeScale;
    }

    /// <summary>Validate a metric-derived length before assigning XAML geometry.</summary>
    /// <param name="value">The raw window or element metric.</param>
    /// <param name="previousValue">The last applied length, if valid.</param>
    /// <param name="metric">The metric name used for the debug diagnostic.</param>
    /// <param name="scale">A validated scale for converting physical insets to DIPs.</param>
    /// <returns>A finite nonnegative length, falling back to the previous value or zero.</returns>
    private double GetValidChromeLength(double value, double previousValue, string metric, double scale = 1d)
    {
        var length = value / scale;
        if (double.IsFinite(length) && length >= 0) return length;

        var fallback = double.IsFinite(previousValue) && previousValue >= 0 ? previousValue : 0;
        var logger = this.Get<ILogger<RootLayout>>();
        if (logger.IsEnabled(LogLevel.Debug))
        {
            logger.LogDebug(
                "忽略无效的根布局尺寸 {Metric}：RawValue={RawValue}, Scale={Scale}, Length={Length}, Fallback={Fallback}, Presentation={Presentation}",
                metric, value, scale, length, fallback, TitleBarPresentation);
        }

        return fallback;
    }

    /// <summary>Keep cosmetic chrome failures from interrupting player close or presentation changes.</summary>
    /// <param name="operation">The cosmetic operation to run.</param>
    /// <param name="action">The visual assignment or measurement.</param>
    private void TryChrome(string operation, Action action)
    {
        try
        {
            action();
        }
        catch (Exception exception)
        {
            var logger = this.Get<ILogger<RootLayout>>();
            if (logger.IsEnabled(LogLevel.Warning))
            {
                logger.LogWarning(exception,
                    "根布局外观更新失败 {Operation}，继续后续流程。Presentation={Presentation}", operation, TitleBarPresentation);
            }
        }
    }

    private void OnNavViewLoaded(object sender, RoutedEventArgs e)
    {
        // The pane is normally built by now; look once more after layout in case it is not.
        if (!RemoveNavMenuTopInset())
            DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => _ = RemoveNavMenuTopInset());
    }

    /// <summary>
    /// The Store navigation template insets the menu list by a fixed 12px above the first item, with no resource
    /// key to change it. Clear that inset so the list starts at the top of the pane, as it did before the Store
    /// style. Nothing changes when the template part is not found.
    /// </summary>
    /// <returns>Whether the menu list was found.</returns>
    private bool RemoveNavMenuTopInset()
    {
        var pending = new Stack<DependencyObject>();
        pending.Push(NavView);
        while (pending.TryPop(out var node))
        {
            if (node is ScrollViewer { Name: "MenuItemsScrollViewer" })
            {
                if (VisualTreeHelper.GetParent(node) is ItemsRepeaterScrollHost { Margin: { Top: > 0 } margin } host)
                    host.Margin = new Thickness(margin.Left, 0, margin.Right, margin.Bottom);
                return true;
            }

            // The content area holds the pages; the menu list is never inside it.
            if (ReferenceEquals(node, MainGrid)) continue;
            for (var index = VisualTreeHelper.GetChildrenCount(node) - 1; index >= 0; index--)
                pending.Push(VisualTreeHelper.GetChild(node, index));
        }

        return false;
    }

    private void OnNavViewItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        _ = this;
        var item = args.InvokedItemContainer as NavigationViewItem;
        var context = item?.Tag as AppNavigationItemViewModel;
        context?.NavigateCommand.Execute(default);
    }

    private void OnBackRequested(object sender, RoutedEventArgs e)
    {
        if (!_stateLoaded || !IsLoaded) return;
        ViewModel.Back();
    }

    private void OnUpdateActionButtonClick(TeachingTip sender, object args)
        => _appViewModel.ShowUpdateCommand.Execute(default);

    private void OnUpdateCloseButtonClick(TeachingTip sender, object args)
        => _appViewModel.HideUpdateCommand.Execute(default);

    private void OnFavoriteButtonClick(object sender, EventArgs e)
        => ViewModel.NavigateToOver(typeof(FavoritesPage), default);

    private void OnViewLaterButtonClick(object sender, EventArgs e)
        => ViewModel.NavigateToOver(typeof(ViewLaterPage), default);

    private void OnHistoryButtonClick(object sender, EventArgs e)
        => ViewModel.NavigateToOver(typeof(HistoryPage), default);
}

/// <summary>
/// 根布局基类.
/// </summary>
public abstract class RootLayoutBase : LayoutUserControlBase<NavigationViewModel>
{
    /// <summary>
    /// Initializes a new instance of the <see cref="RootLayoutBase"/> class.
    /// </summary>
    protected RootLayoutBase() => ViewModel = this.Get<NavigationViewModel>();
}
