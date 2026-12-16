// Copyright (c) Bili Copilot. All rights reserved.

using Microsoft.Graphics.Canvas;
using Microsoft.UI;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Richasy.WinUI.Share.Effects;
using Richasy.WinUIKernel.Share.Base;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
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

    private const int MaxRenderWidth = 640;
    private const int MaxRenderHeight = 1024;
    private const int MaxDecodedEdge = 1024;
    private static readonly Color ClearColor = Colors.Transparent;

    private readonly Image _image = new() { Stretch = Stretch.UniformToFill, IsHitTestVisible = false };
    private readonly Grid _content = new();
    private readonly Border _border = new() { Background = new SolidColorBrush(Colors.Transparent) };

    private Shimmer? _shimmer;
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
        AutomationProperties.SetAccessibilityView(this, AccessibilityView.Raw);
        AutomationProperties.SetAccessibilityView(_image, AccessibilityView.Raw);
        AutomationProperties.SetAccessibilityView(_content, AccessibilityView.Raw);
        AutomationProperties.SetAccessibilityView(_border, AccessibilityView.Raw);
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
                AutomationProperties.SetAccessibilityView(_shimmer, AccessibilityView.Raw);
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

        var decodeWidth = double.IsFinite(DecodeWidth) ? (int)Math.Clamp(Math.Round(DecodeWidth), 1, MaxRenderWidth) : 320;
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
            RenderedCover cover;
            if (source.Scheme is "http" or "https")
            {
                cachedBytes = await NativeCoverImageCache.GetAsync(source, token);
                if (token.IsCancellationRequested || !IsLoaded)
                {
                    return;
                }

                using var memoryStream = new MemoryStream(cachedBytes, writable: false);
                using var randomAccessStream = memoryStream.AsRandomAccessStream();
                cover = await RenderCoverAsync(randomAccessStream, decodeWidth, offset, appendOffsetHeight, token);
            }
            else
            {
                var reference = RandomAccessStreamReference.CreateFromUri(source);
                using var stream = await reference.OpenReadAsync().AsTask(token);
                cover = await RenderCoverAsync(stream, decodeWidth, offset, appendOffsetHeight, token);
            }

            if (token.IsCancellationRequested || !IsLoaded)
            {
                return;
            }

            var bitmap = CreateCoverBitmap(cover);
            ClearDisplayedImage();
            DecodeHeight = cover.Height;
            _image.Source = bitmap;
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

            ClearDisplayedImage();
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

    private static async Task<RenderedCover> RenderCoverAsync(
        IRandomAccessStream stream,
        int decodeWidth,
        double offset,
        bool appendOffsetHeight,
        CancellationToken token)
    {
        var decoder = await BitmapDecoder.CreateAsync(stream).AsTask(token).ConfigureAwait(false);
        var sourceWidth = decoder.PixelWidth;
        var sourceHeight = decoder.PixelHeight;
        if (sourceWidth == 0 || sourceHeight == 0)
        {
            throw new InvalidDataException("Invalid cover dimensions.");
        }

        var transform = new BitmapTransform();
        var scale = (double)MaxDecodedEdge / Math.Max(sourceWidth, sourceHeight);
        if (scale < 1d)
        {
            transform.ScaledWidth = (uint)Math.Max(1d, Math.Round(sourceWidth * scale));
            transform.ScaledHeight = (uint)Math.Max(1d, Math.Round(sourceHeight * scale));
        }

        using var decoded = await decoder.GetSoftwareBitmapAsync(
            BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, transform,
            ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage).AsTask(token).ConfigureAwait(false);

        return await Task.Run(() => DrawCoverBitmap(decoded, sourceWidth, sourceHeight, decodeWidth, offset, appendOffsetHeight), token)
            .ConfigureAwait(false);
    }

    private static RenderedCover DrawCoverBitmap(
        SoftwareBitmap decoded,
        double sourceWidth,
        double sourceHeight,
        int decodeWidth,
        double offset,
        bool appendOffsetHeight)
    {
        // Bound the output by shrinking both dimensions before computing the mirror height.
        var nominalHeight = ComputeTargetHeight(sourceWidth, sourceHeight, decodeWidth, offset, appendOffsetHeight);
        var targetWidth = Math.Max(1, (int)Math.Floor(decodeWidth * Math.Min(1d, MaxRenderHeight / nominalHeight)));
        var targetHeight = (int)Math.Min(MaxRenderHeight,
            ComputeTargetHeight(sourceWidth, sourceHeight, targetWidth, offset, appendOffsetHeight));
        var destinationRect = new Rect(0, 0, targetWidth, targetHeight);

        var device = CanvasDevice.GetSharedDevice();
        using var canvasBitmap = CanvasBitmap.CreateFromSoftwareBitmap(device, decoded);
        using var renderTarget = new CanvasRenderTarget(device, targetWidth, targetHeight, 96);
        var sourceRect = new Rect(0, 0, canvasBitmap.Size.Width, canvasBitmap.Size.Height);
        using var blur = offset > 0d
            ? new BlurCanvasEffect
            {
                Source = canvasBitmap,
                BlurAmount = renderTarget.ConvertDipsToPixels(28, CanvasDpiRounding.Round),
                CrossfadeVerticalOffset = renderTarget.ConvertDipsToPixels((float)(targetHeight - (targetHeight * offset)), CanvasDpiRounding.Round),
                CrossfadeVerticalLength = renderTarget.ConvertDipsToPixels(68, CanvasDpiRounding.Round),
                SourceRectangle = sourceRect,
                DestinationRectangle = destinationRect,
            }
            : null;

        using (var drawing = renderTarget.CreateDrawingSession())
        {
            drawing.Clear(ClearColor);
            if (blur is not null)
            {
                drawing.DrawImage(blur, destinationRect, destinationRect);
            }
            else
            {
                drawing.DrawImage(canvasBitmap, destinationRect, sourceRect);
            }
        }

        // CanvasImageSource is not closable; keep only WinUI's bitmap after rendering.
        return new RenderedCover(targetWidth, targetHeight, renderTarget.GetPixelBytes());
    }

    private sealed record RenderedCover(int Width, int Height, byte[] Pixels);

    private static WriteableBitmap CreateCoverBitmap(RenderedCover cover)
    {
        var bitmap = new WriteableBitmap(cover.Width, cover.Height);
        using var pixels = bitmap.PixelBuffer.AsStream();
        pixels.Write(cover.Pixels);
        bitmap.Invalidate();
        return bitmap;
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
