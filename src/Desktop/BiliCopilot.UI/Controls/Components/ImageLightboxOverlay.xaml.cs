// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.Forms;
using BiliCopilot.UI.Models.Constants;
using BiliCopilot.UI.Toolkits;
using BiliCopilot.UI.ViewModels.Core;
using Microsoft.Extensions.Logging;
using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Controls.Primitives;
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

namespace BiliCopilot.UI.Controls.Components;

/// <summary>
/// 窗口内图片灯箱浮层，提供 Windows 照片风格的平滑滚轮缩放、拖拽平移与多图切换.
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

    private static readonly SolidColorBrush TransparentBrush = new(Colors.Transparent);

    private readonly List<BiliImage> _images = [];
    private readonly List<Button> _thumbnailButtons = [];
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
    private Windows.Foundation.Point _pointerDownPoint;
    private double _dragStartTranslateX;
    private double _dragStartTranslateY;

    /// <summary>
    /// Initializes a new instance of the <see cref="ImageLightboxOverlay"/> class.
    /// </summary>
    public ImageLightboxOverlay()
    {
        InitializeComponent();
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
    /// 为缩略图弹出右键上下文菜单（查看原图 / 在新窗口中打开）.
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

        IsOpen = true;
        Visibility = Visibility.Visible;
        BuildThumbnails();
        SelectImage(selectedIndex);

        if (!wasOpen)
        {
            _ = DispatcherQueue.TryEnqueue(() =>
            {
                if (IsOpen)
                {
                    CloseButton.Focus(FocusState.Programmatic);
                }
            });
        }
    }

    /// <summary>
    /// 关闭图片灯箱并释放原生播放器渲染暂停租约.
    /// </summary>
    public void Close()
    {
        if (!IsOpen)
        {
            ReleaseRenderingSuspension();
            return;
        }

        IsOpen = false;
        _loadGeneration++;
        CancelPointerInteraction();
        PreviewImage.Source = null;
        LoadingRing.IsActive = false;
        LoadingRing.Visibility = Visibility.Collapsed;
        ErrorPanel.Visibility = Visibility.Collapsed;
        ThumbnailStrip.Children.Clear();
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
    /// 在灯箱打开时统一处理快捷键（关闭、切换、缩放、重置、旋转、复制与保存）.
    /// </summary>
    internal bool TryHandleKeyDown(KeyRoutedEventArgs args)
    {
        if (!IsOpen)
        {
            return false;
        }

        var key = args.Key;
        var noModifiers = AppToolkit.NotModifierKeyPressed();
        var onlyCtrl = AppToolkit.IsOnlyCtrlPressed();

        if (noModifiers && key is VirtualKey.Escape or VirtualKey.Back or VirtualKey.GoBack)
        {
            args.Handled = true;
            if (!args.KeyStatus.WasKeyDown)
            {
                Close();
            }

            return true;
        }

        if (noModifiers && key == VirtualKey.Left)
        {
            args.Handled = true;
            ShowPreviousImage();
            return true;
        }

        if (noModifiers && key == VirtualKey.Right)
        {
            args.Handled = true;
            ShowNextImage();
            return true;
        }

        if ((noModifiers || onlyCtrl) && (key == VirtualKey.Add || (int)key == 187))
        {
            args.Handled = true;
            ZoomByFactor(ButtonZoomStep);
            return true;
        }

        if ((noModifiers || onlyCtrl) && (key == VirtualKey.Subtract || (int)key == 189))
        {
            args.Handled = true;
            ZoomByFactor(1.0d / ButtonZoomStep);
            return true;
        }

        if ((noModifiers || onlyCtrl) && key is VirtualKey.Number0 or VirtualKey.NumberPad0)
        {
            args.Handled = true;
            if (!args.KeyStatus.WasKeyDown)
            {
                ResetTransform();
            }

            return true;
        }

        if (noModifiers && key == VirtualKey.R)
        {
            args.Handled = true;
            if (!args.KeyStatus.WasKeyDown)
            {
                RotateClockwise();
            }

            return true;
        }

        if (onlyCtrl && key == VirtualKey.C)
        {
            args.Handled = true;
            if (!args.KeyStatus.WasKeyDown)
            {
                CopyCurrentImage();
            }

            return true;
        }

        if (onlyCtrl && key == VirtualKey.S)
        {
            args.Handled = true;
            if (!args.KeyStatus.WasKeyDown)
            {
                _ = SaveCurrentImageAsync();
            }

            return true;
        }

        return false;
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
        => ReleaseRenderingSuspension();

    private void ReleaseRenderingSuspension()
    {
        var lease = _renderingSuspensionLease;
        _renderingSuspensionLease = null;
        lease?.Dispose();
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
        ThumbnailStrip.Children.Clear();
        _thumbnailButtons.Clear();

        var isMulti = _images.Count > 1;
        PreviousButton.Visibility = isMulti ? Visibility.Visible : Visibility.Collapsed;
        NextButton.Visibility = isMulti ? Visibility.Visible : Visibility.Collapsed;
        BottomBar.Visibility = isMulti ? Visibility.Visible : Visibility.Collapsed;

        if (!isMulti)
        {
            return;
        }

        for (var i = 0; i < _images.Count; i++)
        {
            var index = i;
            var thumbImage = new BasicCoverImage
            {
                Width = 46,
                Height = 46,
                CornerRadius = new CornerRadius(6),
                DecodeWidth = 160,
                IsHitTestVisible = false,
                Source = GetThumbnailUri(_images[i]),
            };

            var button = new Button
            {
                Width = 52,
                Height = 52,
                Padding = new Thickness(0),
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(2),
                BorderBrush = TransparentBrush,
                Background = TransparentBrush,
                Content = thumbImage,
                Opacity = 0.6d,
                Tag = index,
            };

            button.Click += OnThumbnailButtonClick;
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
                button.Opacity = isSelected ? 1.0d : 0.58d;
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

        var isMulti = _images.Count > 1;
        var horizontalPadding = isMulti ? 152d : 72d;
        var verticalPadding = isMulti ? 200d : 148d;
        var maxVisualWidth = Math.Max(160d, viewportWidth - horizontalPadding);
        var maxVisualHeight = Math.Max(160d, viewportHeight - verticalPadding);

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
    }

    private void OnZoomOutButtonClick(object sender, RoutedEventArgs e)
        => ZoomByFactor(1.0d / ButtonZoomStep);

    private void OnZoomInButtonClick(object sender, RoutedEventArgs e)
        => ZoomByFactor(ButtonZoomStep);

    private void OnResetZoomButtonClick(object sender, RoutedEventArgs e)
        => ResetTransform();

    private void OnRotateButtonClick(object sender, RoutedEventArgs e)
        => RotateClockwise();

    private void OnCopyButtonClick(object sender, RoutedEventArgs e)
        => CopyCurrentImage();

    private void OnSaveButtonClick(object sender, RoutedEventArgs e)
        => _ = SaveCurrentImageAsync();

    private void OnOpenNewWindowButtonClick(object sender, RoutedEventArgs e)
        => OpenInNewWindow();

    private void OnCloseButtonClick(object sender, RoutedEventArgs e)
        => Close();

    private void OnPreviousButtonClick(object sender, RoutedEventArgs e)
        => ShowPreviousImage();

    private void OnNextButtonClick(object sender, RoutedEventArgs e)
        => ShowNextImage();

    private void OnRetryButtonClick(object sender, RoutedEventArgs e)
        => LoadCurrentImage();

    private void OnThumbnailButtonClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: int index })
        {
            SelectImage(index);
        }
    }
}
