// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.Forms;
using BiliCopilot.UI.Models.Constants;
using BiliCopilot.UI.Toolkits;
using BiliCopilot.UI.ViewModels.Core;
using Microsoft.Extensions.Logging;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using BiliCopilot.UI.Controls.Player;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Richasy.BiliKernel.Models.Appearance;
using Richasy.WinUIKernel.Share.Base;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;
using Windows.System;
using WinRT.Interop;
using WinUIEx;
using DispatcherQueueTimer = Microsoft.UI.Dispatching.DispatcherQueueTimer;

namespace BiliCopilot.UI.Controls.Components;

/// <summary>
/// 窗口内图片灯箱浮层，采用 Windows 11 Fluent 居中底部浮动工具栏、自动隐藏与平滑滚轮缩放.
/// </summary>
public sealed partial class ImageLightboxOverlay : UserControl
{
    private const double MinZoomFactor = 0.25d;
    private const double MaxZoomFactor = 8.0d;
    private const double WheelZoomStep = 1.15d;
    private const double ButtonZoomStep = 1.25d;
    private const double DoubleTapZoomFactor = 2.0d;
    private const double DragThresholdPixels = 4.0d;
    private const double BackdropClickThresholdPixels = 6.0d;
    private const double PointerMoveWakeThresholdPixels = 1.5d;
    private static readonly TimeSpan ChromeAutoHideDelay = TimeSpan.FromMilliseconds(2500);
    private static readonly TimeSpan ChromeFadeDuration = TimeSpan.FromMilliseconds(200);

    private static readonly SolidColorBrush TransparentBrush = new(Colors.Transparent);

    private readonly List<BiliImage> _images = [];
    private readonly List<Button> _thumbnailButtons = [];
    private readonly HashSet<object> _hoveredChromeElements = [];
    private readonly Dictionary<DependencyObject, AccessibilityView> _chromeAutomationViews = [];
    private readonly DispatcherQueueTimer _chromeHideTimer;
    private readonly PointerEventHandler _observedPointerMovedHandler;
    private Func<IDisposable>? _suspendRenderingFactory;
    private IDisposable? _renderingSuspensionLease;
    private Control? _previousFocus;
    private int _currentIndex = -1;
    private int _loadGeneration;
    private double _zoomFactor = 1.0d;
    private double _rotationDegrees;
    private bool _pointerDown;
    private uint _pointerId;
    private bool _pointerDownOnImage;
    private bool _isDragging;
    private bool _isSaving;
    private bool _hasLastObservedPointerPosition;
    private Windows.Foundation.Point _lastObservedPointerPosition;
    private Windows.Foundation.Point _pointerDownPoint;
    private double _dragStartTranslateX;
    private double _dragStartTranslateY;

    /// <summary>
    /// Initializes a new instance of the <see cref="ImageLightboxOverlay"/> class.
    /// </summary>
    public ImageLightboxOverlay()
    {
        InitializeComponent();

        CommandDockShadow.Receivers.Add(ViewportGrid);
        ThumbnailBarShadow.Receivers.Add(ViewportGrid);
        PreviousButtonShadow.Receivers.Add(ViewportGrid);
        NextButtonShadow.Receivers.Add(ViewportGrid);
        ErrorPanelShadow.Receivers.Add(ViewportGrid);

        BottomChromeHost.OpacityTransition = new ScalarTransition { Duration = ChromeFadeDuration };
        PreviousButton.OpacityTransition = new ScalarTransition { Duration = ChromeFadeDuration };
        NextButton.OpacityTransition = new ScalarTransition { Duration = ChromeFadeDuration };

        _chromeHideTimer = DispatcherQueue.CreateTimer();
        _chromeHideTimer.Interval = ChromeAutoHideDelay;
        _chromeHideTimer.IsRepeating = false;
        _chromeHideTimer.Tick += OnChromeHideTimerTick;

        _observedPointerMovedHandler = new PointerEventHandler(OnOverlayObservedPointerMoved);
        OverlayRoot.AddHandler(PointerMovedEvent, _observedPointerMovedHandler, true);
        Unloaded += OnUnloaded;
    }

    /// <summary>
    /// 当前是否处于打开状态.
    /// </summary>
    public bool IsOpen { get; private set; }

    /// <summary>
    /// 优先在当前所属主窗口的灯箱浮层中打开图片，若不在主窗口内则回退到独立图片窗口.
    /// </summary>
    public static void OpenImage(FrameworkElement source, BiliImage image, IReadOnlyList<BiliImage>? images = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(image);

        var host = source.Get<AppViewModel>().Windows
            .OfType<MainWindow>()
            .FirstOrDefault(w => source.XamlRoot is not null && ReferenceEquals(w.Content?.XamlRoot, source.XamlRoot));
        if (host is not null)
        {
            host.ShowImageLightbox(image, images);
            return;
        }

        OpenImageInNewWindow(image, images);
    }

    /// <summary>
    /// 在独立图片浏览窗口中打开图片.
    /// </summary>
    public static void OpenImageInNewWindow(BiliImage image, IReadOnlyList<BiliImage>? images = null)
    {
        ArgumentNullException.ThrowIfNull(image);
        new GalleryWindow(image, images?.ToList()).Activate();
    }

    /// <summary>
    /// 为缩略图弹出 WinUI 3 Fluent 右键上下文菜单（查看原图 / 在新窗口中打开）.
    /// </summary>
    public static void ShowImageContextFlyout(
        FrameworkElement target,
        ContextRequestedEventArgs args,
        BiliImage image,
        IReadOnlyList<BiliImage>? images = null)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(image);

        args.Handled = true;
        var flyout = new MenuFlyout { ShouldConstrainToRootBounds = false };

        var viewItem = new MenuFlyoutItem
        {
            Text = ResourceToolkit.GetLocalizedString(StringNames.LightboxViewImage),
            Icon = new FluentIcons.WinUI.SymbolIcon { Symbol = FluentIcons.Common.Symbol.ZoomIn },
        };
        viewItem.Click += (_, _) => OpenImage(target, image, images);

        var openNewWindowItem = new MenuFlyoutItem
        {
            Text = ResourceToolkit.GetLocalizedString(StringNames.OpenInNewWindow),
            Icon = new FluentIcons.WinUI.SymbolIcon { Symbol = FluentIcons.Common.Symbol.WindowNew },
        };
        openNewWindowItem.Click += (_, _) => OpenImageInNewWindow(image, images);

        flyout.Items.Add(viewItem);
        flyout.Items.Add(openNewWindowItem);

        var options = new FlyoutShowOptions();
        if (args.TryGetPosition(target, out var point))
        {
            options.Position = point;
        }

        flyout.ShowAt(target, options);
    }

    private BiliImage? CurrentImage
        => _currentIndex >= 0 && _currentIndex < _images.Count ? _images[_currentIndex] : null;

    /// <summary>
    /// 注入嵌入式播放器渲染暂停工厂，打开灯箱时自动遮挡原生视频层.
    /// </summary>
    internal void SetRenderingSuspensionFactory(Func<IDisposable> suspendRendering)
        => _suspendRenderingFactory = suspendRendering;

    /// <summary>
    /// 打开图片灯箱并定位到指定图片.
    /// </summary>
    public void Show(BiliImage image, IReadOnlyList<BiliImage>? images = null)
    {
        ArgumentNullException.ThrowIfNull(image);

        var wasOpen = IsOpen;
        if (!wasOpen)
        {
            _previousFocus = XamlRoot is { } root ? FocusManager.GetFocusedElement(root) as Control : null;
            _renderingSuspensionLease ??= _suspendRenderingFactory?.Invoke();
        }

        _images.Clear();
        if (images is { Count: > 0 })
        {
            foreach (var item in images)
            {
                if (item is not null)
                {
                    _images.Add(item);
                }
            }
        }

        var selectedIndex = FindImageIndex(image);
        if (selectedIndex < 0)
        {
            _images.Insert(0, image);
            selectedIndex = 0;
        }

        _hoveredChromeElements.Clear();
        _hasLastObservedPointerPosition = false;
        IsOpen = true;
        Visibility = Visibility.Visible;
        BuildThumbnails();
        SelectImage(selectedIndex);
        ShowChromeAndRestartTimer();

        Focus(FocusState.Programmatic);
        _ = DispatcherQueue.TryEnqueue(() =>
        {
            if (IsOpen)
            {
                Focus(FocusState.Programmatic);
            }
        });
    }

    /// <summary>
    /// 关闭图片灯箱并释放原生播放器渲染暂停租约.
    /// </summary>
    public void Close()
    {
        if (!IsOpen)
        {
            _chromeHideTimer.Stop();
            ReleaseRenderingSuspension();
            return;
        }

        IsOpen = false;
        _loadGeneration++;
        _chromeHideTimer.Stop();
        _hoveredChromeElements.Clear();
        _hasLastObservedPointerPosition = false;
        CancelPointerInteraction();
        PreviewImage.Source = null;
        LoadingRing.IsActive = false;
        LoadingRing.Visibility = Visibility.Collapsed;
        ErrorPanel.Visibility = Visibility.Collapsed;
        SetChromeAutomation(BottomChromeHost, true);
        SetChromeAutomation(PreviousButton, true);
        SetChromeAutomation(NextButton, true);
        ThumbnailStrip.Children.Clear();
        _chromeAutomationViews.Clear();
        _thumbnailButtons.Clear();
        _images.Clear();
        _currentIndex = -1;
        Visibility = Visibility.Collapsed;
        ReleaseRenderingSuspension();

        var restoreTarget = _previousFocus;
        _previousFocus = null;
        if (restoreTarget is { IsLoaded: true })
        {
            restoreTarget.Focus(FocusState.Programmatic);
        }
    }

    /// <summary>
    /// 在灯箱打开时统一处理 XAML 路由键盘事件.
    /// </summary>
    internal bool TryHandleKeyDown(KeyRoutedEventArgs args)
    {
        if (!IsOpen || args.Handled)
        {
            return false;
        }

        if (TryHandleKey(args.Key, args.KeyStatus.WasKeyDown))
        {
            args.Handled = true;
            return true;
        }

        return false;
    }

    /// <summary>
    /// 在灯箱打开时通过岛级 <see cref="InputKeyboardSource"/> 拦截按键，确保任何焦点状态下 Esc 与方向键均可靠生效.
    /// </summary>
    internal bool TryHandleIslandKeyDown(KeyEventArgs args)
    {
        if (!IsOpen || args.Handled)
        {
            return false;
        }

        if (TryHandleKey(args.VirtualKey, args.KeyStatus.WasKeyDown))
        {
            args.Handled = true;
            return true;
        }

        return false;
    }

    private bool TryHandleKey(VirtualKey key, bool wasKeyDown)
    {
        ShowChromeAndRestartTimer();
        var noModifiers = AppToolkit.NotModifierKeyPressed();
        var onlyCtrl = AppToolkit.IsOnlyCtrlPressed();

        if (key == VirtualKey.Escape && !AppToolkit.IsCtrlPressed() && !AppToolkit.IsAltPressed())
        {
            if (!wasKeyDown)
            {
                Close();
            }

            return true;
        }

        if (noModifiers && key is VirtualKey.Back or VirtualKey.GoBack)
        {
            if (!wasKeyDown)
            {
                Close();
            }

            return true;
        }

        if (noModifiers && key == VirtualKey.Left)
        {
            ShowPreviousImage();
            ShowChromeAndRestartTimer();
            return true;
        }

        if (noModifiers && key == VirtualKey.Right)
        {
            ShowNextImage();
            ShowChromeAndRestartTimer();
            return true;
        }

        if ((noModifiers || onlyCtrl) && (key == VirtualKey.Add || (int)key == 187))
        {
            ZoomByFactor(ButtonZoomStep);
            ShowChromeAndRestartTimer();
            return true;
        }

        if ((noModifiers || onlyCtrl) && (key == VirtualKey.Subtract || (int)key == 189))
        {
            ZoomByFactor(1.0d / ButtonZoomStep);
            ShowChromeAndRestartTimer();
            return true;
        }

        if ((noModifiers || onlyCtrl) && key is VirtualKey.Number0 or VirtualKey.NumberPad0)
        {
            if (!wasKeyDown)
            {
                ResetTransform();
                ShowChromeAndRestartTimer();
            }

            return true;
        }

        if (noModifiers && key == VirtualKey.R)
        {
            if (!wasKeyDown)
            {
                RotateClockwise();
                ShowChromeAndRestartTimer();
            }

            return true;
        }

        if (onlyCtrl && key == VirtualKey.C)
        {
            if (!wasKeyDown)
            {
                CopyCurrentImage();
            }

            return true;
        }

        if (onlyCtrl && key == VirtualKey.S)
        {
            if (!wasKeyDown)
            {
                _ = SaveCurrentImageAsync();
            }

            return true;
        }

        return false;
    }

    private void OnEscapeAcceleratorInvoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (!IsOpen)
        {
            return;
        }

        args.Handled = true;
        Close();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _chromeHideTimer.Stop();
        _hoveredChromeElements.Clear();
        ReleaseRenderingSuspension();
    }

    private void ReleaseRenderingSuspension()
    {
        var lease = _renderingSuspensionLease;
        _renderingSuspensionLease = null;
        lease?.Dispose();
    }

    private void SetChromeVisible(bool visible)
    {
        var opacity = visible ? 1.0d : 0.0d;
        BottomChromeHost.Opacity = opacity;
        BottomChromeHost.IsHitTestVisible = visible;
        SetChromeAutomation(BottomChromeHost, visible);

        var isMulti = _images.Count > 1;
        PreviousButton.Opacity = isMulti ? opacity : 0.0d;
        PreviousButton.IsHitTestVisible = isMulti && visible;
        SetChromeAutomation(PreviousButton, isMulti && visible);
        NextButton.Opacity = isMulti ? opacity : 0.0d;
        NextButton.IsHitTestVisible = isMulti && visible;
        SetChromeAutomation(NextButton, isMulti && visible);
    }

    private void SetChromeAutomation(DependencyObject element, bool visible)
    {
        if (visible)
        {
            if (_chromeAutomationViews.Remove(element, out var previous))
                AutomationProperties.SetAccessibilityView(element, previous);
        }
        else
        {
            _chromeAutomationViews.TryAdd(element, AutomationProperties.GetAccessibilityView(element));
            AutomationProperties.SetAccessibilityView(element, AccessibilityView.Raw);
        }
        // Raw on the host alone does not exclude its children from the control view.
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
            SetChromeAutomation(VisualTreeHelper.GetChild(element, i), visible);
        if (ReferenceEquals(element, BottomChromeHost) || ReferenceEquals(element, PreviousButton) || ReferenceEquals(element, NextButton))
            AutomationProperties.SetAccessibilityView(element, visible ? AccessibilityView.Control : AccessibilityView.Raw);
    }

    private void ShowChromeAndRestartTimer()
    {
        if (!IsOpen)
        {
            return;
        }

        SetChromeVisible(true);
        RestartChromeHideTimer();
    }

    private void RestartChromeHideTimer()
    {
        _chromeHideTimer.Stop();
        if (IsOpen && _hoveredChromeElements.Count == 0 && !_isSaving)
        {
            _chromeHideTimer.Start();
        }
    }

    private void OnChromeHideTimerTick(DispatcherQueueTimer sender, object args)
    {
        sender.Stop();
        if (!IsOpen || _hoveredChromeElements.Count > 0 || _isSaving || IsChromeFocused())
        {
            return;
        }

        SetChromeVisible(false);
    }

    private bool IsChromeFocused()
    {
        for (var element = XamlRoot is { } root ? FocusManager.GetFocusedElement(root) as DependencyObject : null;
            element is not null; element = VisualTreeHelper.GetParent(element))
            if (ReferenceEquals(element, BottomChromeHost) || ReferenceEquals(element, PreviousButton) || ReferenceEquals(element, NextButton))
                return true;
        return false;
    }

    private void OnOverlayObservedPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!IsOpen)
        {
            return;
        }

        var pos = e.GetCurrentPoint(OverlayRoot).Position;
        if (_hasLastObservedPointerPosition
            && Math.Abs(pos.X - _lastObservedPointerPosition.X) < PointerMoveWakeThresholdPixels
            && Math.Abs(pos.Y - _lastObservedPointerPosition.Y) < PointerMoveWakeThresholdPixels)
        {
            return;
        }

        _lastObservedPointerPosition = pos;
        _hasLastObservedPointerPosition = true;

        if (!_isDragging)
        {
            ShowChromeAndRestartTimer();
        }
    }

    private void OnChromePointerEntered(object sender, PointerRoutedEventArgs e)
    {
        if (!IsOpen)
        {
            return;
        }

        _hoveredChromeElements.Add(sender);
        _chromeHideTimer.Stop();
        SetChromeVisible(true);
    }

    private void OnChromePointerExited(object sender, PointerRoutedEventArgs e)
    {
        _hoveredChromeElements.Remove(sender);
        if (IsOpen && _hoveredChromeElements.Count == 0)
        {
            RestartChromeHideTimer();
        }
    }

    private int FindImageIndex(BiliImage target)
    {
        for (var i = 0; i < _images.Count; i++)
        {
            if (ReferenceEquals(_images[i], target))
            {
                return i;
            }
        }

        var targetUri = GetBestUri(target)?.AbsoluteUri;
        if (string.IsNullOrEmpty(targetUri))
        {
            return -1;
        }

        for (var i = 0; i < _images.Count; i++)
        {
            var candidateUri = GetBestUri(_images[i])?.AbsoluteUri;
            if (string.Equals(candidateUri, targetUri, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }

    private static Uri? GetBestUri(BiliImage? image)
        => image?.SourceUri ?? image?.Uri;

    private static Uri? GetThumbnailUri(BiliImage? image)
        => image?.Uri ?? image?.SourceUri;

    private void BuildThumbnails()
    {
        SetChromeAutomation(BottomChromeHost, true);
        ThumbnailStrip.Children.Clear();
        _thumbnailButtons.Clear();

        var isMulti = _images.Count > 1;
        var multiVisibility = isMulti ? Visibility.Visible : Visibility.Collapsed;
        PreviousButton.Visibility = multiVisibility;
        NextButton.Visibility = multiVisibility;
        ThumbnailBar.Visibility = multiVisibility;
        IndexContainer.Visibility = multiVisibility;
        IndexSeparator.Visibility = multiVisibility;

        if (!isMulti)
        {
            return;
        }

        var controlRadius = Application.Current.Resources.TryGetValue("ControlCornerRadius", out var radiusObj)
            && radiusObj is CornerRadius cr
            ? cr
            : new CornerRadius(4);

        for (var i = 0; i < _images.Count; i++)
        {
            var index = i;
            var thumbImage = new BasicCoverImage
            {
                Width = 44,
                Height = 44,
                CornerRadius = controlRadius,
                DecodeWidth = 160,
                IsHitTestVisible = false,
                Source = GetThumbnailUri(_images[i]),
            };

            var button = new Button
            {
                Width = 50,
                Height = 50,
                Padding = new Thickness(1),
                CornerRadius = new CornerRadius(controlRadius.TopLeft + 2),
                BorderThickness = new Thickness(2),
                BorderBrush = TransparentBrush,
                Background = TransparentBrush,
                Content = thumbImage,
                Opacity = 0.65d,
                Tag = index,
            };

            button.Click += OnThumbnailButtonClick;
            AutomationProperties.SetName(button, PlayerActionAutomationFormatter.Thumbnail(index, _images.Count));
            AutomationProperties.SetAutomationId(button, $"LightboxThumb_{index}");
            AutomationProperties.SetItemStatus(button, PlayerActionAutomationFormatter.ActionStatus(false, null));
            _thumbnailButtons.Add(button);
            ThumbnailStrip.Children.Add(button);
        }
    }

    private void SelectImage(int index)
    {
        if (index < 0 || index >= _images.Count)
        {
            return;
        }

        _currentIndex = index;
        _rotationDegrees = 0d;
        _zoomFactor = 1.0d;
        ImageTransform.Rotation = 0d;
        ImageTransform.ScaleX = 1.0d;
        ImageTransform.ScaleY = 1.0d;
        ImageTransform.TranslateX = 0d;
        ImageTransform.TranslateY = 0d;
        CancelPointerInteraction();
        UpdateFitBounds();
        UpdateChromeState();
        LoadCurrentImage();
    }

    private void LoadCurrentImage()
    {
        var generation = ++_loadGeneration;
        var uri = GetBestUri(CurrentImage);
        PreviewImage.Source = null;
        PreviewImage.Opacity = 0d;
        ErrorPanel.Visibility = Visibility.Collapsed;

        if (uri is null)
        {
            LoadingRing.IsActive = false;
            LoadingRing.Visibility = Visibility.Collapsed;
            ErrorPanel.Visibility = Visibility.Visible;
            return;
        }

        LoadingRing.Visibility = Visibility.Visible;
        LoadingRing.IsActive = true;

        var bitmap = new BitmapImage
        {
            AutoPlay = true,
            UriSource = uri,
        };
        PreviewImage.Tag = generation;
        PreviewImage.Source = bitmap;
    }

    private void OnPreviewImageOpened(object sender, RoutedEventArgs e)
    {
        if (!IsOpen || PreviewImage.Tag is not int generation || generation != _loadGeneration)
        {
            return;
        }

        LoadingRing.IsActive = false;
        LoadingRing.Visibility = Visibility.Collapsed;
        ErrorPanel.Visibility = Visibility.Collapsed;
        PreviewImage.Opacity = 1d;
        UpdateFitBounds();
        ClampTranslation();
        UpdateChromeState();
    }

    private void OnPreviewImageFailed(object sender, ExceptionRoutedEventArgs e)
    {
        if (!IsOpen || PreviewImage.Tag is not int generation || generation != _loadGeneration)
        {
            return;
        }

        LoadingRing.IsActive = false;
        LoadingRing.Visibility = Visibility.Collapsed;
        PreviewImage.Opacity = 0d;
        ErrorPanel.Visibility = Visibility.Visible;
    }

    private void UpdateChromeState()
    {
        ZoomPercentButton.Content = $"{Math.Round(_zoomFactor * 100d):0}%";
        ZoomOutButton.IsEnabled = _zoomFactor > MinZoomFactor + 0.001d;
        ZoomInButton.IsEnabled = _zoomFactor < MaxZoomFactor - 0.001d;

        var isMulti = _images.Count > 1;
        if (isMulti)
        {
            PreviousButton.IsEnabled = _currentIndex > 0;
            NextButton.IsEnabled = _currentIndex < _images.Count - 1;
            IndexTextBlock.Text = $"{_currentIndex + 1} / {_images.Count}";

            var accentBrush = Application.Current.Resources.TryGetValue("AccentFillColorDefaultBrush", out var value)
                ? value as Brush
                : null;
            for (var i = 0; i < _thumbnailButtons.Count; i++)
            {
                var isSelected = i == _currentIndex;
                var button = _thumbnailButtons[i];
                AutomationProperties.SetItemStatus(button, PlayerActionAutomationFormatter.ActionStatus(isSelected, null));
                button.Opacity = isSelected ? 1.0d : 0.65d;
                button.BorderBrush = isSelected && accentBrush is not null ? accentBrush : TransparentBrush;
                if (isSelected)
                {
                    button.StartBringIntoView();
                }
            }
        }
    }

    private bool IsQuarterTurn()
        => Math.Abs(_rotationDegrees % 180d) > 45d;

    private void UpdateFitBounds()
    {
        var viewportWidth = ViewportGrid.ActualWidth;
        var viewportHeight = ViewportGrid.ActualHeight;
        if (viewportWidth <= 0 || viewportHeight <= 0)
        {
            return;
        }

        // Bottom floating chrome auto-hides, so the image can use almost the full viewport.
        var maxVisualWidth = Math.Max(160d, viewportWidth - 48d);
        var maxVisualHeight = Math.Max(160d, viewportHeight - 48d);

        if (IsQuarterTurn())
        {
            PreviewImage.MaxWidth = maxVisualHeight;
            PreviewImage.MaxHeight = maxVisualWidth;
        }
        else
        {
            PreviewImage.MaxWidth = maxVisualWidth;
            PreviewImage.MaxHeight = maxVisualHeight;
        }
    }

    private (double Width, double Height) GetScaledImageSize()
    {
        var baseWidth = IsQuarterTurn() ? PreviewImage.ActualHeight : PreviewImage.ActualWidth;
        var baseHeight = IsQuarterTurn() ? PreviewImage.ActualWidth : PreviewImage.ActualHeight;
        return (baseWidth * _zoomFactor, baseHeight * _zoomFactor);
    }

    private bool CanPan()
    {
        var (scaledWidth, scaledHeight) = GetScaledImageSize();
        return scaledWidth > ViewportGrid.ActualWidth + 1d || scaledHeight > ViewportGrid.ActualHeight + 1d;
    }

    private bool IsPointOverImage(Windows.Foundation.Point viewportPoint)
    {
        if (PreviewImage.ActualWidth <= 0 || PreviewImage.ActualHeight <= 0 || PreviewImage.Opacity <= 0)
        {
            return false;
        }

        var (scaledWidth, scaledHeight) = GetScaledImageSize();
        var centerX = (ViewportGrid.ActualWidth / 2.0d) + ImageTransform.TranslateX;
        var centerY = (ViewportGrid.ActualHeight / 2.0d) + ImageTransform.TranslateY;
        return Math.Abs(viewportPoint.X - centerX) <= scaledWidth / 2.0d
            && Math.Abs(viewportPoint.Y - centerY) <= scaledHeight / 2.0d;
    }

    private void ClampTranslation()
    {
        var viewportWidth = ViewportGrid.ActualWidth;
        var viewportHeight = ViewportGrid.ActualHeight;
        if (viewportWidth <= 0 || viewportHeight <= 0)
        {
            return;
        }

        var (scaledWidth, scaledHeight) = GetScaledImageSize();
        if (scaledWidth <= viewportWidth)
        {
            ImageTransform.TranslateX = 0d;
        }
        else
        {
            var maxTx = (scaledWidth - viewportWidth) / 2.0d;
            ImageTransform.TranslateX = Math.Clamp(ImageTransform.TranslateX, -maxTx, maxTx);
        }

        if (scaledHeight <= viewportHeight)
        {
            ImageTransform.TranslateY = 0d;
        }
        else
        {
            var maxTy = (scaledHeight - viewportHeight) / 2.0d;
            ImageTransform.TranslateY = Math.Clamp(ImageTransform.TranslateY, -maxTy, maxTy);
        }
    }

    private void SetZoom(double targetZoom, Windows.Foundation.Point? anchorViewportPoint = null)
    {
        var clampedZoom = Math.Clamp(targetZoom, MinZoomFactor, MaxZoomFactor);
        if (Math.Abs(clampedZoom - _zoomFactor) < 0.0001d)
        {
            UpdateChromeState();
            return;
        }

        var ratio = clampedZoom / _zoomFactor;
        if (anchorViewportPoint is { } anchor && ViewportGrid.ActualWidth > 0 && ViewportGrid.ActualHeight > 0)
        {
            var cx = anchor.X - (ViewportGrid.ActualWidth / 2.0d);
            var cy = anchor.Y - (ViewportGrid.ActualHeight / 2.0d);
            ImageTransform.TranslateX = cx - ((cx - ImageTransform.TranslateX) * ratio);
            ImageTransform.TranslateY = cy - ((cy - ImageTransform.TranslateY) * ratio);
        }
        else
        {
            ImageTransform.TranslateX *= ratio;
            ImageTransform.TranslateY *= ratio;
        }

        _zoomFactor = clampedZoom;
        ImageTransform.ScaleX = _zoomFactor;
        ImageTransform.ScaleY = _zoomFactor;
        ClampTranslation();
        UpdateChromeState();
    }

    private void ZoomByFactor(double multiplier, Windows.Foundation.Point? anchorViewportPoint = null)
        => SetZoom(_zoomFactor * multiplier, anchorViewportPoint);

    private void ResetTransform()
    {
        _zoomFactor = 1.0d;
        ImageTransform.ScaleX = 1.0d;
        ImageTransform.ScaleY = 1.0d;
        ImageTransform.TranslateX = 0d;
        ImageTransform.TranslateY = 0d;
        UpdateChromeState();
    }

    private void RotateClockwise()
    {
        _rotationDegrees = (_rotationDegrees + 90d) % 360d;
        ImageTransform.Rotation = _rotationDegrees;
        UpdateFitBounds();
        ClampTranslation();
    }

    private void ShowPreviousImage()
    {
        if (_currentIndex > 0)
        {
            SelectImage(_currentIndex - 1);
        }
    }

    private void ShowNextImage()
    {
        if (_currentIndex >= 0 && _currentIndex < _images.Count - 1)
        {
            SelectImage(_currentIndex + 1);
        }
    }

    private void CopyCurrentImage()
    {
        var uri = GetBestUri(CurrentImage);
        if (uri is null)
        {
            return;
        }

        try
        {
            var dataPackage = new DataPackage();
            dataPackage.SetWebLink(uri);
            dataPackage.SetBitmap(RandomAccessStreamReference.CreateFromUri(uri));
            Clipboard.SetContent(dataPackage);
            this.Get<AppViewModel>().ShowTipCommand.Execute((ResourceToolkit.GetLocalizedString(StringNames.Copied), InfoType.Success));
        }
        catch (Exception ex)
        {
            this.Get<ILogger<App>>().LogWarning(ex, "复制图片到剪贴板失败。");
        }
    }

    private async Task SaveCurrentImageAsync()
    {
        if (_isSaving)
        {
            return;
        }

        var uri = GetBestUri(CurrentImage);
        if (uri is null)
        {
            return;
        }

        _isSaving = true;
        _chromeHideTimer.Stop();
        SaveButton.IsEnabled = false;
        try
        {
            var fileName = Path.GetFileName(uri.AbsolutePath);
            if (string.IsNullOrWhiteSpace(fileName))
            {
                fileName = "image.jpg";
            }

            var extension = Path.GetExtension(fileName);
            if (string.IsNullOrWhiteSpace(extension))
            {
                extension = ".jpg";
                fileName += extension;
            }

            var savePicker = new FileSavePicker
            {
                SuggestedStartLocation = PickerLocationId.PicturesLibrary,
                SuggestedFileName = fileName,
            };
            savePicker.FileTypeChoices.Add($"{extension.TrimStart('.').ToUpperInvariant()}", [extension]);

            var app = this.Get<AppViewModel>();
            var ownerWindow = app.Windows.OfType<MainWindow>()
                .FirstOrDefault(w => XamlRoot is not null && ReferenceEquals(w.Content?.XamlRoot, XamlRoot))
                ?? app.ActivatedWindow;
            if (ownerWindow is null)
            {
                return;
            }

            InitializeWithWindow.Initialize(savePicker, ownerWindow.GetWindowHandle());
            var file = await savePicker.PickSaveFileAsync();
            if (file is null)
            {
                return;
            }

            using var client = new HttpClient();
            using var response = await client.GetAsync(uri);
            response.EnsureSuccessStatusCode();
            using var stream = await file.OpenStreamForWriteAsync();
            await response.Content.CopyToAsync(stream);
            app.ShowTipCommand.Execute((ResourceToolkit.GetLocalizedString(StringNames.Saved), InfoType.Success));
        }
        catch (Exception)
        {
            this.Get<AppViewModel>().ShowTipCommand.Execute((ResourceToolkit.GetLocalizedString(StringNames.LightboxSaveFailed), InfoType.Error));
        }
        finally
        {
            _isSaving = false;
            SaveButton.IsEnabled = true;
            if (IsOpen)
            {
                RestartChromeHideTimer();
            }
        }
    }

    private void OpenInNewWindow()
    {
        var current = CurrentImage;
        if (current is null)
        {
            return;
        }

        var list = _images.ToList();
        Close();
        new GalleryWindow(current, list).Activate();
    }

    private void CancelPointerInteraction()
    {
        _pointerDown = false;
        _isDragging = false;
        _pointerDownOnImage = false;
        ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.Arrow);
    }

    private void OnViewportSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!IsOpen)
        {
            return;
        }

        UpdateFitBounds();
        ClampTranslation();
    }

    private void OnViewportPointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        if (!IsOpen)
        {
            return;
        }

        e.Handled = true;
        var point = e.GetCurrentPoint(ViewportGrid);
        var delta = point.Properties.MouseWheelDelta;
        if (delta == 0)
        {
            return;
        }

        var notches = delta / 120.0d;
        var multiplier = Math.Pow(WheelZoomStep, notches);
        ZoomByFactor(multiplier, point.Position);
        ShowChromeAndRestartTimer();
    }

    private void OnViewportPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (!IsOpen)
        {
            return;
        }

        var point = e.GetCurrentPoint(ViewportGrid);
        if (!point.Properties.IsLeftButtonPressed)
        {
            return;
        }

        _pointerDown = true;
        _pointerId = e.Pointer.PointerId;
        _pointerDownPoint = point.Position;
        _pointerDownOnImage = IsPointOverImage(point.Position);
        _dragStartTranslateX = ImageTransform.TranslateX;
        _dragStartTranslateY = ImageTransform.TranslateY;
        _isDragging = false;

        if (_pointerDownOnImage && CanPan())
        {
            ViewportGrid.CapturePointer(e.Pointer);
            ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.SizeAll);
            e.Handled = true;
        }
    }

    private void OnViewportPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!IsOpen || !_pointerDown || e.Pointer.PointerId != _pointerId)
        {
            return;
        }

        var pos = e.GetCurrentPoint(ViewportGrid).Position;
        var dx = pos.X - _pointerDownPoint.X;
        var dy = pos.Y - _pointerDownPoint.Y;

        if (!_isDragging && (Math.Abs(dx) > DragThresholdPixels || Math.Abs(dy) > DragThresholdPixels))
        {
            if (_pointerDownOnImage && CanPan())
            {
                _isDragging = true;
                ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.SizeAll);
            }
        }

        if (_isDragging)
        {
            ImageTransform.TranslateX = _dragStartTranslateX + dx;
            ImageTransform.TranslateY = _dragStartTranslateY + dy;
            ClampTranslation();
            e.Handled = true;
        }
    }

    private void OnViewportPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!IsOpen || !_pointerDown || e.Pointer.PointerId != _pointerId)
        {
            return;
        }

        var pos = e.GetCurrentPoint(ViewportGrid).Position;
        var wasDragging = _isDragging;
        var startedOnImage = _pointerDownOnImage;
        var downPoint = _pointerDownPoint;

        ViewportGrid.ReleasePointerCapture(e.Pointer);
        CancelPointerInteraction();

        if (!wasDragging
            && !startedOnImage
            && !IsPointOverImage(pos)
            && Math.Abs(pos.X - downPoint.X) <= BackdropClickThresholdPixels
            && Math.Abs(pos.Y - downPoint.Y) <= BackdropClickThresholdPixels)
        {
            e.Handled = true;
            Close();
            return;
        }

        if (wasDragging)
        {
            RestartChromeHideTimer();
        }
    }

    private void OnViewportPointerCaptureLost(object sender, PointerRoutedEventArgs e)
        => CancelPointerInteraction();

    private void OnViewportDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (!IsOpen)
        {
            return;
        }

        var pos = e.GetPosition(ViewportGrid);
        if (!IsPointOverImage(pos))
        {
            return;
        }

        e.Handled = true;
        if (Math.Abs(_zoomFactor - 1.0d) > 0.05d)
        {
            ResetTransform();
        }
        else
        {
            SetZoom(DoubleTapZoomFactor, pos);
        }

        ShowChromeAndRestartTimer();
    }

    private void OnZoomOutButtonClick(object sender, RoutedEventArgs e)
    {
        ZoomByFactor(1.0d / ButtonZoomStep);
        ShowChromeAndRestartTimer();
    }

    private void OnZoomInButtonClick(object sender, RoutedEventArgs e)
    {
        ZoomByFactor(ButtonZoomStep);
        ShowChromeAndRestartTimer();
    }

    private void OnResetZoomButtonClick(object sender, RoutedEventArgs e)
    {
        ResetTransform();
        ShowChromeAndRestartTimer();
    }

    private void OnRotateButtonClick(object sender, RoutedEventArgs e)
    {
        RotateClockwise();
        ShowChromeAndRestartTimer();
    }

    private void OnCopyButtonClick(object sender, RoutedEventArgs e)
        => CopyCurrentImage();

    private void OnSaveButtonClick(object sender, RoutedEventArgs e)
        => _ = SaveCurrentImageAsync();

    private void OnOpenNewWindowButtonClick(object sender, RoutedEventArgs e)
        => OpenInNewWindow();

    private void OnCloseButtonClick(object sender, RoutedEventArgs e)
        => Close();

    private void OnPreviousButtonClick(object sender, RoutedEventArgs e)
    {
        ShowPreviousImage();
        ShowChromeAndRestartTimer();
    }

    private void OnNextButtonClick(object sender, RoutedEventArgs e)
    {
        ShowNextImage();
        ShowChromeAndRestartTimer();
    }

    private void OnRetryButtonClick(object sender, RoutedEventArgs e)
        => LoadCurrentImage();

    private void OnThumbnailButtonClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: int index })
        {
            SelectImage(index);
            ShowChromeAndRestartTimer();
        }
    }
}
