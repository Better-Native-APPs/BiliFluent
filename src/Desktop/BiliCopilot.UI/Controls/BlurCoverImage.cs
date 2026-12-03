// Copyright (c) Bili Copilot. All rights reserved.

using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Richasy.WinUI.Share.Effects;
using Richasy.WinUIKernel.Share.Base;
using Windows.UI;

namespace BiliCopilot.UI.Controls;

public sealed partial class BlurCoverImage : UserControl
{
    public static readonly DependencyProperty SourceProperty =
        DependencyProperty.Register(nameof(Source), typeof(Uri), typeof(BlurCoverImage), new PropertyMetadata(null, OnImagePropertyChanged));

    public static readonly DependencyProperty DecodeWidthProperty =
        DependencyProperty.Register(nameof(DecodeWidth), typeof(double), typeof(BlurCoverImage), new PropertyMetadata(320d, OnImagePropertyChanged));

    public static readonly DependencyProperty DecodeHeightProperty =
        DependencyProperty.Register(nameof(DecodeHeight), typeof(double), typeof(BlurCoverImage), new PropertyMetadata(420d));

    public static readonly DependencyProperty OffsetProperty =
        DependencyProperty.Register(nameof(Offset), typeof(double), typeof(BlurCoverImage), new PropertyMetadata(0.31d, OnOffsetPropertyChanged));

    public static readonly DependencyProperty IsShimmerEnabledProperty =
        DependencyProperty.Register(nameof(IsShimmerEnabled), typeof(bool), typeof(BlurCoverImage), new PropertyMetadata(true, OnLoadingPropertyChanged));

    public static readonly DependencyProperty IsImageLoadingProperty =
        DependencyProperty.Register(nameof(IsImageLoading), typeof(bool), typeof(BlurCoverImage), new PropertyMetadata(false, OnLoadingPropertyChanged));

    private static readonly BlurCanvasEffect SharedBlurEffect = new();
    private static readonly Color ClearColor = Colors.Transparent;

    private readonly Image _image = new() { Stretch = Stretch.UniformToFill, IsHitTestVisible = false };
    private readonly Grid _content = new();
    private readonly Border _border = new() { Background = new SolidColorBrush(Colors.Transparent) };

    private Shimmer? _shimmer;
    private CanvasImageSource? _canvasImageSource;
    private CancellationTokenSource? _loadCancellation;
    private Uri? _loadedSource;
    private int _loadedDecodeWidth;
    private double _loadedOffset = double.NaN;
    private bool _loadedAppendOffsetHeight;

    /// <summary>
    /// Initializes a new instance of the <see cref="BlurCoverImage"/> class.
    /// </summary>
    public BlurCoverImage()
    {
        IsTabStop = false;
        _content.Children.Add(_image);
        _border.Child = _content;
        Content = _border;
        RegisterPropertyChangedCallback(CornerRadiusProperty, (_, _) => SyncCornerRadius());
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        _image.ImageOpened += OnImageOpened;
        _image.ImageFailed += OnImageFailed;
    }

    public Uri? Source
    {
        get => (Uri?)GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    public double DecodeWidth
    {
        get => (double)GetValue(DecodeWidthProperty);
        set => SetValue(DecodeWidthProperty, value);
    }

    public double DecodeHeight
    {
        get => (double)GetValue(DecodeHeightProperty);
        set => SetValue(DecodeHeightProperty, value);
    }

    /// <summary>
    /// 模糊效果偏移量.
    /// </summary>
    public double Offset
    {
        get => (double)GetValue(OffsetProperty);
        set => SetValue(OffsetProperty, value);
    }

    public bool ShouldAppendOffsetHeight { get; set; } = true;

    public bool IsShimmerEnabled
    {
        get => (bool)GetValue(IsShimmerEnabledProperty);
        set => SetValue(IsShimmerEnabledProperty, value);
    }

    public bool IsImageLoading
    {
        get => (bool)GetValue(IsImageLoadingProperty);
        private set => SetValue(IsImageLoadingProperty, value);
    }

    internal static double ComputeTargetHeight(
        double sourceWidth,
        double sourceHeight,
        double decodeWidth,
        double offset,
        bool shouldAppendOffsetHeight)
    {
        if (sourceWidth <= 0d || sourceHeight <= 0d || decodeWidth <= 0d)
        {
            return Math.Max(1d, Math.Round(decodeWidth > 0d ? decodeWidth : 1d));
        }

        var aspectRatio = sourceWidth / sourceHeight;
        var actualHeight = decodeWidth / aspectRatio;
        var clampedOffset = Math.Clamp(offset, 0d, 1d);
        if (clampedOffset > 0d && shouldAppendOffsetHeight)
        {
            actualHeight += actualHeight * clampedOffset;
        }

        return Math.Max(1d, Math.Round(actualHeight));
    }

    private static void OnImagePropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (Equals(e.OldValue, e.NewValue))
        {
            return;
        }

        var control = (BlurCoverImage)d;
        control.CancelLoading();
        control.ClearDisplayedImage();
        control.StartLoading();
    }

    private static void OnOffsetPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (Equals(e.OldValue, e.NewValue))
        {
            return;
        }

        var control = (BlurCoverImage)d;
        if (control.IsLoaded && control.Source is not null)
        {
            control._loadedOffset = double.NaN;
            control.StartLoading();
        }
    }

    private static void OnLoadingPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var control = (BlurCoverImage)d;
        control.UpdateShimmerState();
    }

    private void SyncCornerRadius()
    {
        _border.CornerRadius = CornerRadius;
        if (_shimmer is not null)
        {
            _shimmer.CornerRadius = CornerRadius;
        }
    }

    private void UpdateShimmerState()
    {
        if (IsLoaded && IsImageLoading && IsShimmerEnabled)
        {
            if (_shimmer is null)
            {
                _shimmer = new Shimmer
                {
                    IsHitTestVisible = false,
                    CornerRadius = CornerRadius,
                    IsActive = true,
                    Visibility = Visibility.Visible,
                };
                _content.Children.Add(_shimmer);
            }
            else
            {
                _shimmer.CornerRadius = CornerRadius;
                _shimmer.Visibility = Visibility.Visible;
                _shimmer.IsActive = true;
            }
        }
        else if (_shimmer is not null)
        {
            _shimmer.IsActive = false;
            _shimmer.Visibility = Visibility.Collapsed;
        }
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        SyncCornerRadius();
        StartLoading();
        UpdateShimmerState();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        CancelLoading();
        ClearDisplayedImage();
        UpdateShimmerState();
    }

    private void OnImageOpened(object sender, RoutedEventArgs e)
    {
        IsImageLoading = false;
    }

    private void OnImageFailed(object sender, ExceptionRoutedEventArgs e)
    {
        IsImageLoading = false;
    }

    private void StartLoading()
    {
        if (!IsLoaded || Source is not { } source)
        {
            return;
        }

        var decodeWidth = Math.Max(1, (int)Math.Round(DecodeWidth));
        var offset = Math.Clamp(Offset, 0d, 1d);
        var appendOffsetHeight = ShouldAppendOffsetHeight;
        if (_image.Source is not null
            && source == _loadedSource
            && decodeWidth == _loadedDecodeWidth
            && Math.Abs(offset - _loadedOffset) < 0.0001d
            && appendOffsetHeight == _loadedAppendOffsetHeight)
        {
            return;
        }

        CancelLoading();
        IsImageLoading = true;
        var cancellation = new CancellationTokenSource();
        _loadCancellation = cancellation;
        _ = LoadImageAsync(source, decodeWidth, offset, appendOffsetHeight, cancellation);
    }

    private async Task LoadImageAsync(
        Uri source,
        int decodeWidth,
        double offset,
        bool appendOffsetHeight,
        CancellationTokenSource cancellation)
    {
        var token = cancellation.Token;
        byte[]? cachedBytes = null;
        try
        {
            var device = CanvasDevice.GetSharedDevice();
            CanvasBitmap canvasBitmap;
            if (source.Scheme is "http" or "https")
            {
                cachedBytes = await NativeCoverImageCache.GetAsync(source, token);
                if (token.IsCancellationRequested || !IsLoaded)
                {
                    return;
                }

                using var memoryStream = new MemoryStream(cachedBytes, writable: false);
                using var randomAccessStream = memoryStream.AsRandomAccessStream();
                canvasBitmap = await CanvasBitmap.LoadAsync(device, randomAccessStream).AsTask(token);
            }
            else
            {
                canvasBitmap = await CanvasBitmap.LoadAsync(device, source).AsTask(token);
            }

            using (canvasBitmap)
            {
                if (token.IsCancellationRequested || !IsLoaded)
                {
                    return;
                }

                DrawCoverBitmap(device, canvasBitmap, decodeWidth, offset, appendOffsetHeight);
            }

            _loadedSource = source;
            _loadedDecodeWidth = decodeWidth;
            _loadedOffset = offset;
            _loadedAppendOffsetHeight = appendOffsetHeight;
            IsImageLoading = false;
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception)
        {
            if (token.IsCancellationRequested || !IsLoaded)
            {
                return;
            }

            await TryFallbackBitmapAsync(source, cachedBytes, decodeWidth, token);
        }
        finally
        {
            if (ReferenceEquals(_loadCancellation, cancellation))
            {
                _loadCancellation = null;
                cancellation.Dispose();
            }
        }
    }

    private void DrawCoverBitmap(
        CanvasDevice device,
        CanvasBitmap canvasBitmap,
        int decodeWidth,
        double offset,
        bool appendOffsetHeight)
    {
        var sourceWidth = canvasBitmap.Size.Width;
        var sourceHeight = canvasBitmap.Size.Height;
        if (sourceWidth <= 0d || sourceHeight <= 0d)
        {
            return;
        }

        var targetHeight = ComputeTargetHeight(sourceWidth, sourceHeight, decodeWidth, offset, appendOffsetHeight);
        if (_canvasImageSource is null
            || Math.Abs(DecodeHeight - targetHeight) > 1d
            || _loadedDecodeWidth != decodeWidth)
        {
            DecodeHeight = targetHeight;
            _canvasImageSource = new CanvasImageSource(
                resourceCreator: device,
                width: decodeWidth,
                height: (float)targetHeight,
                dpi: 96,
                CanvasAlphaMode.Premultiplied);
        }

        var destinationRect = new Rect(0, 0, decodeWidth, targetHeight);
        var sourceRect = new Rect(0, 0, sourceWidth, sourceHeight);

        using var ds = _canvasImageSource.CreateDrawingSession(ClearColor);
        if (offset > 0d)
        {
            var crossfadeOffset = _canvasImageSource.ConvertDipsToPixels(
                (float)(targetHeight - (targetHeight * offset)),
                CanvasDpiRounding.Round);
            var crossfadeLength = _canvasImageSource.ConvertDipsToPixels(68, CanvasDpiRounding.Round);

            SharedBlurEffect.Source = canvasBitmap;
            SharedBlurEffect.BlurAmount = _canvasImageSource.ConvertDipsToPixels(28, CanvasDpiRounding.Round);
            SharedBlurEffect.CrossfadeVerticalOffset = crossfadeOffset;
            SharedBlurEffect.CrossfadeVerticalLength = crossfadeLength;
            SharedBlurEffect.SourceRectangle = sourceRect;
            SharedBlurEffect.DestinationRectangle = destinationRect;
            ds.DrawImage(SharedBlurEffect, destinationRect, destinationRect);
            SharedBlurEffect.Source = null!;
        }
        else
        {
            ds.DrawImage(canvasBitmap, destinationRect, sourceRect);
        }

        _image.Source = _canvasImageSource;
    }

    private async Task TryFallbackBitmapAsync(Uri source, byte[]? cachedBytes, int decodeWidth, CancellationToken token)
    {
        try
        {
            var bitmap = new BitmapImage { DecodePixelWidth = decodeWidth, AutoPlay = false };
            if (cachedBytes is not null)
            {
                using var memoryStream = new MemoryStream(cachedBytes, writable: false);
                using var stream = memoryStream.AsRandomAccessStream();
                await bitmap.SetSourceAsync(stream).AsTask(token);
                if (token.IsCancellationRequested || !IsLoaded)
                {
                    return;
                }

                _image.Source = bitmap;
                _loadedSource = source;
                _loadedDecodeWidth = decodeWidth;
                _loadedOffset = Math.Clamp(Offset, 0d, 1d);
                _loadedAppendOffsetHeight = ShouldAppendOffsetHeight;
                IsImageLoading = false;
            }
            else if (source.Scheme is not ("http" or "https"))
            {
                bitmap.UriSource = source;
                _image.Source = bitmap;
            }
            else
            {
                IsImageLoading = false;
            }
        }
        catch (Exception)
        {
            if (!token.IsCancellationRequested && IsLoaded)
            {
                IsImageLoading = false;
            }
        }
    }

    private void ClearDisplayedImage()
    {
        _image.Source = null;
        _canvasImageSource = null;
        _loadedSource = null;
        _loadedDecodeWidth = 0;
        _loadedOffset = double.NaN;
        _loadedAppendOffsetHeight = false;
    }

    private void CancelLoading()
    {
        var cancellation = _loadCancellation;
        _loadCancellation = null;
        cancellation?.Cancel();
        cancellation?.Dispose();
        IsImageLoading = false;
    }
}
