// Copyright (c) Bili Copilot. All rights reserved.

using Microsoft.Graphics.Canvas.Effects;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Richasy.WinUIKernel.Share.Base;
using System.Numerics;
using System.Runtime.CompilerServices;
using Windows.UI;

namespace BiliCopilot.UI.Controls;

public sealed partial class BlurCoverImage : UserControl
{
    public static readonly DependencyProperty SourceProperty =
        DependencyProperty.Register(nameof(Source), typeof(Uri), typeof(BlurCoverImage), new PropertyMetadata(null, OnImagePropertyChanged));

    public static readonly DependencyProperty DecodeWidthProperty =
        DependencyProperty.Register(nameof(DecodeWidth), typeof(double), typeof(BlurCoverImage), new PropertyMetadata(320d, OnImagePropertyChanged));

    public static readonly DependencyProperty DecodeHeightProperty =
        DependencyProperty.Register(nameof(DecodeHeight), typeof(double), typeof(BlurCoverImage), new PropertyMetadata(420d, OnImagePropertyChanged));

    public static readonly DependencyProperty OffsetProperty =
        DependencyProperty.Register(nameof(Offset), typeof(double), typeof(BlurCoverImage), new PropertyMetadata(0.31d, OnOffsetPropertyChanged));

    public static readonly DependencyProperty IsShimmerEnabledProperty =
        DependencyProperty.Register(nameof(IsShimmerEnabled), typeof(bool), typeof(BlurCoverImage), new PropertyMetadata(true, OnLoadingPropertyChanged));

    public static readonly DependencyProperty IsImageLoadingProperty =
        DependencyProperty.Register(nameof(IsImageLoading), typeof(bool), typeof(BlurCoverImage), new PropertyMetadata(false, OnLoadingPropertyChanged));

    private const float BlurRadius = 18f;
    private const float MaskSurfaceWidth = 4f;
    private const float MaskSurfaceHeight = 256f;
    private const string BlurSourceParameterName = "Source";

    private static readonly ConditionalWeakTable<Compositor, CompositionEffectFactory> SharedBlurFactories = new();

    private readonly Image _image = new() { Stretch = Stretch.UniformToFill, IsHitTestVisible = false };
    private readonly Border _blurHost = new() { IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    private readonly Border _scrimOverlay = new() { IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    private readonly Shimmer _shimmer = new() { IsHitTestVisible = false, IsActive = false, Visibility = Visibility.Collapsed };
    private readonly Border _border = new() { Background = new SolidColorBrush(Colors.Transparent) };

    private CancellationTokenSource? _loadCancellation;
    private Uri? _loadedSource;
    private int _loadedDecodeWidth;
    private int _loadedDecodeHeight;
    private bool _hasBlurSurface;

    private LoadedImageSurface? _blurSurface;
    private CompositionSurfaceBrush? _surfaceBrush;
    private CompositionEffectBrush? _blurBrush;
    private CompositionLinearGradientBrush? _maskGradient;
    private SpriteVisual? _maskVisual;
    private CompositionVisualSurface? _maskVisualSurface;
    private CompositionSurfaceBrush? _maskSurfaceBrush;
    private CompositionMaskBrush? _maskBrush;
    private SpriteVisual? _blurVisual;

    /// <summary>
    /// Initializes a new instance of the <see cref="BlurCoverImage"/> class.
    /// </summary>
    public BlurCoverImage()
    {
        IsTabStop = false;
        var content = new Grid();
        content.Children.Add(_image);
        content.Children.Add(_blurHost);
        content.Children.Add(_scrimOverlay);
        content.Children.Add(_shimmer);
        _border.Child = content;
        Content = _border;
        UpdateScrimBrush(Offset);
        RegisterPropertyChangedCallback(CornerRadiusProperty, (_, _) => SyncCornerRadius());
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        _blurHost.SizeChanged += OnBlurHostSizeChanged;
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
        var control = (BlurCoverImage)d;
        var offset = Math.Clamp((double)e.NewValue, 0d, 1d);
        control.UpdateScrimBrush(offset);
        control.UpdateMaskGradientStops(offset);

        if (offset <= 0d)
        {
            control.HideBlurLayers();
            control.DisposeBlurSurface();
            return;
        }

        if (control._image.Source is not null && !control.IsImageLoading)
        {
            if (control._hasBlurSurface)
            {
                control.ShowBlurLayers();
            }
            else if (control.IsLoaded && control.Source is not null)
            {
                control._loadedSource = null;
                control.StartLoading();
            }
        }
    }

    private static void OnLoadingPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var control = (BlurCoverImage)d;
        control.UpdateShimmerState();
    }

    private static (float StartY, float EndY) ComputeFadeBounds(double offset)
    {
        var clampedOffset = Math.Clamp(offset, 0d, 1d);
        var fadeSpan = Math.Clamp(clampedOffset * 0.5d, 0.08d, 0.16d);
        var startY = Math.Clamp(1d - clampedOffset - 0.04d, 0d, 1d);
        var endY = Math.Clamp(startY + fadeSpan, startY, 1d);
        return ((float)startY, (float)endY);
    }

    private static Size GetBlurDecodeSize(int decodeWidth, int decodeHeight)
    {
        var blurWidth = Math.Clamp(decodeWidth / 2, 120, 220);
        var blurHeight = Math.Clamp(decodeHeight / 2, 160, 300);
        return new Size(blurWidth, blurHeight);
    }

    private static async Task<LoadedImageSurface?> LoadBlurSurfaceAsync(byte[] bytes, Size desiredMaxSize, CancellationToken token)
    {
        using var memoryStream = new MemoryStream(bytes, writable: false);
        using var randomAccessStream = memoryStream.AsRandomAccessStream();
        var surface = LoadedImageSurface.StartLoadFromStream(randomAccessStream, desiredMaxSize);
        return await WaitForSurfaceLoadAsync(surface, token);
    }

    private static async Task<LoadedImageSurface?> LoadBlurSurfaceFromUriAsync(Uri source, Size desiredMaxSize, CancellationToken token)
    {
        var surface = LoadedImageSurface.StartLoadFromUri(source, desiredMaxSize);
        return await WaitForSurfaceLoadAsync(surface, token);
    }

    private static async Task<LoadedImageSurface?> WaitForSurfaceLoadAsync(LoadedImageSurface surface, CancellationToken token)
    {
        var completion = new TaskCompletionSource<LoadedImageSourceLoadStatus>(TaskCreationOptions.RunContinuationsAsynchronously);

        void OnLoadCompleted(LoadedImageSurface sender, LoadedImageSourceLoadCompletedEventArgs args)
            => completion.TrySetResult(args.Status);

        surface.LoadCompleted += OnLoadCompleted;
        try
        {
            using var registration = token.Register(
                static state => ((TaskCompletionSource<LoadedImageSourceLoadStatus>)state!).TrySetCanceled(),
                completion);
            var status = await completion.Task;
            if (status == LoadedImageSourceLoadStatus.Success && !token.IsCancellationRequested)
            {
                return surface;
            }

            surface.Dispose();
            return null;
        }
        catch (OperationCanceledException)
        {
            surface.Dispose();
            throw;
        }
        finally
        {
            surface.LoadCompleted -= OnLoadCompleted;
        }
    }

    private void SyncCornerRadius()
    {
        _border.CornerRadius = CornerRadius;
        _shimmer.CornerRadius = CornerRadius;
    }

    private void UpdateShimmerState()
    {
        var showShimmer = IsImageLoading && IsShimmerEnabled;
        _shimmer.IsActive = showShimmer;
        _shimmer.Visibility = showShimmer ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        SyncCornerRadius();
        StartLoading();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        CancelLoading();
        ClearDisplayedImage();
        DisposeBlurVisual();
    }

    private void OnBlurHostSizeChanged(object sender, SizeChangedEventArgs e)
        => UpdateBlurVisualSize(e.NewSize.Width, e.NewSize.Height);

    private void OnImageOpened(object sender, RoutedEventArgs e)
    {
        _loadedSource = Source;
        _loadedDecodeWidth = Math.Max(1, (int)Math.Round(DecodeWidth));
        _loadedDecodeHeight = Math.Max(1, (int)Math.Round(DecodeHeight));
        IsImageLoading = false;
        if (Offset > 0d)
        {
            ShowBlurLayers();
        }
    }

    private void OnImageFailed(object sender, ExceptionRoutedEventArgs e)
    {
        HideBlurLayers();
        IsImageLoading = false;
    }

    private void StartLoading()
    {
        if (!IsLoaded || Source is not { } source)
        {
            return;
        }

        var decodeWidth = Math.Max(1, (int)Math.Round(DecodeWidth));
        var decodeHeight = Math.Max(1, (int)Math.Round(DecodeHeight));
        var needsBlur = Offset > 0d;
        if (_image.Source is not null
            && source == _loadedSource
            && decodeWidth == _loadedDecodeWidth
            && decodeHeight == _loadedDecodeHeight
            && (!needsBlur || _hasBlurSurface))
        {
            return;
        }

        CancelLoading();
        IsImageLoading = true;
        var cancellation = new CancellationTokenSource();
        _loadCancellation = cancellation;
        _ = LoadImageAsync(source, decodeWidth, decodeHeight, needsBlur, cancellation);
    }

    private async Task LoadImageAsync(Uri source, int decodeWidth, int decodeHeight, bool needsBlur, CancellationTokenSource cancellation)
    {
        var token = cancellation.Token;
        LoadedImageSurface? loadedBlurSurface = null;
        try
        {
            var bitmap = new BitmapImage { DecodePixelWidth = decodeWidth, AutoPlay = false };
            var blurDecodeSize = GetBlurDecodeSize(decodeWidth, decodeHeight);

            if (source.Scheme is not ("http" or "https"))
            {
                if (needsBlur)
                {
                    try
                    {
                        loadedBlurSurface = await LoadBlurSurfaceFromUriAsync(source, blurDecodeSize, token);
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (Exception)
                    {
                        loadedBlurSurface = null;
                    }
                }

                if (token.IsCancellationRequested || !IsLoaded)
                {
                    loadedBlurSurface?.Dispose();
                    return;
                }

                ApplyBlurSurface(loadedBlurSurface);
                loadedBlurSurface = null;
                bitmap.UriSource = source;
                _image.Source = bitmap;
                return;
            }

            var bytes = await NativeCoverImageCache.GetAsync(source, token);
            using var stream = new MemoryStream(bytes, writable: false).AsRandomAccessStream();
            await bitmap.SetSourceAsync(stream).AsTask(token);
            if (token.IsCancellationRequested || !IsLoaded)
            {
                return;
            }

            if (needsBlur)
            {
                try
                {
                    loadedBlurSurface = await LoadBlurSurfaceAsync(bytes, blurDecodeSize, token);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception)
                {
                    loadedBlurSurface = null;
                }
            }

            if (token.IsCancellationRequested || !IsLoaded)
            {
                loadedBlurSurface?.Dispose();
                return;
            }

            ApplyBlurSurface(loadedBlurSurface);
            loadedBlurSurface = null;
            _image.Source = bitmap;
            _loadedSource = source;
            _loadedDecodeWidth = decodeWidth;
            _loadedDecodeHeight = decodeHeight;
            IsImageLoading = false;
            if (Offset > 0d)
            {
                ShowBlurLayers();
            }
        }
        catch (OperationCanceledException)
        {
            loadedBlurSurface?.Dispose();
        }
        catch (Exception)
        {
            loadedBlurSurface?.Dispose();
            if (!token.IsCancellationRequested && IsLoaded)
            {
                HideBlurLayers();
                IsImageLoading = false;
            }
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

    private void ApplyBlurSurface(LoadedImageSurface? surface)
    {
        DisposeBlurSurface();
        if (surface is null || Offset <= 0d || !EnsureBlurVisual())
        {
            surface?.Dispose();
            return;
        }

        _blurSurface = surface;
        _surfaceBrush!.Surface = surface;
        _hasBlurSurface = true;
    }

    private bool EnsureBlurVisual()
    {
        if (_blurVisual is not null)
        {
            return true;
        }

        if (!IsLoaded)
        {
            return false;
        }

        try
        {
            var compositor = ElementCompositionPreview.GetElementVisual(_blurHost).Compositor;
            var factory = SharedBlurFactories.GetValue(compositor, static c =>
            {
                using var blurEffect = new GaussianBlurEffect
                {
                    Name = "Blur",
                    BlurAmount = BlurRadius,
                    BorderMode = EffectBorderMode.Hard,
                    Optimization = EffectOptimization.Speed,
                    Source = new CompositionEffectSourceParameter(BlurSourceParameterName),
                };
                return c.CreateEffectFactory(blurEffect);
            });

            _surfaceBrush = compositor.CreateSurfaceBrush();
            _surfaceBrush.Stretch = CompositionStretch.UniformToFill;
            _surfaceBrush.HorizontalAlignmentRatio = 0.5f;
            _surfaceBrush.VerticalAlignmentRatio = 0.5f;
            _surfaceBrush.BitmapInterpolationMode = CompositionBitmapInterpolationMode.Linear;

            _blurBrush = factory.CreateBrush();
            _blurBrush.SetSourceParameter(BlurSourceParameterName, _surfaceBrush);

            _maskGradient = compositor.CreateLinearGradientBrush();
            _maskGradient.MappingMode = CompositionMappingMode.Relative;
            _maskGradient.ExtendMode = CompositionGradientExtendMode.Clamp;
            _maskGradient.StartPoint = new Vector2(0f, 0f);
            _maskGradient.EndPoint = new Vector2(0f, 1f);
            UpdateMaskGradientStops(Offset);

            _maskVisual = compositor.CreateSpriteVisual();
            _maskVisual.Size = new Vector2(MaskSurfaceWidth, MaskSurfaceHeight);
            _maskVisual.Brush = _maskGradient;

            _maskVisualSurface = compositor.CreateVisualSurface();
            _maskVisualSurface.SourceVisual = _maskVisual;
            _maskVisualSurface.SourceSize = new Vector2(MaskSurfaceWidth, MaskSurfaceHeight);

            _maskSurfaceBrush = compositor.CreateSurfaceBrush(_maskVisualSurface);
            _maskSurfaceBrush.Stretch = CompositionStretch.Fill;

            _maskBrush = compositor.CreateMaskBrush();
            _maskBrush.Source = _blurBrush;
            _maskBrush.Mask = _maskSurfaceBrush;

            _blurVisual = compositor.CreateSpriteVisual();
            _blurVisual.Brush = _maskBrush;
            UpdateBlurVisualSize(
                _blurHost.ActualWidth > 0 ? _blurHost.ActualWidth : ActualWidth,
                _blurHost.ActualHeight > 0 ? _blurHost.ActualHeight : ActualHeight);

            ElementCompositionPreview.SetElementChildVisual(_blurHost, _blurVisual);
            return true;
        }
        catch (Exception)
        {
            DisposeBlurVisual();
            return false;
        }
    }

    private void UpdateMaskGradientStops(double offset)
    {
        if (_maskGradient is null)
        {
            return;
        }

        var compositor = _maskGradient.Compositor;
        _maskGradient.ColorStops.Clear();
        if (offset <= 0d)
        {
            _maskGradient.ColorStops.Add(compositor.CreateColorGradientStop(0f, Color.FromArgb(0, 255, 255, 255)));
            _maskGradient.ColorStops.Add(compositor.CreateColorGradientStop(1f, Color.FromArgb(0, 255, 255, 255)));
            return;
        }

        var (startY, endY) = ComputeFadeBounds(offset);
        var span = endY - startY;
        _maskGradient.ColorStops.Add(compositor.CreateColorGradientStop(startY, Color.FromArgb(0, 255, 255, 255)));
        _maskGradient.ColorStops.Add(compositor.CreateColorGradientStop(startY + (span * 0.25f), Color.FromArgb(98, 255, 255, 255)));
        _maskGradient.ColorStops.Add(compositor.CreateColorGradientStop(startY + (span * 0.50f), Color.FromArgb(180, 255, 255, 255)));
        _maskGradient.ColorStops.Add(compositor.CreateColorGradientStop(startY + (span * 0.75f), Color.FromArgb(236, 255, 255, 255)));
        _maskGradient.ColorStops.Add(compositor.CreateColorGradientStop(endY, Color.FromArgb(255, 255, 255, 255)));
    }

    private void UpdateScrimBrush(double offset)
    {
        if (offset <= 0d)
        {
            _scrimOverlay.Background = null;
            return;
        }

        var (startY, endY) = ComputeFadeBounds(offset);
        var midY = startY + ((endY - startY) * 0.55f);
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0, 1),
        };
        brush.GradientStops.Add(new GradientStop { Offset = startY, Color = Color.FromArgb(0x00, 0, 0, 0) });
        brush.GradientStops.Add(new GradientStop { Offset = midY, Color = Color.FromArgb(0x1C, 0, 0, 0) });
        brush.GradientStops.Add(new GradientStop { Offset = 1.0, Color = Color.FromArgb(0x4A, 0, 0, 0) });
        _scrimOverlay.Background = brush;
    }

    private void UpdateBlurVisualSize(double width, double height)
    {
        if (_blurVisual is not null && width > 0 && height > 0)
        {
            _blurVisual.Size = new Vector2((float)width, (float)height);
        }
    }

    private void ShowBlurLayers()
    {
        if (Offset <= 0d)
        {
            HideBlurLayers();
            return;
        }

        _blurHost.Visibility = _hasBlurSurface ? Visibility.Visible : Visibility.Collapsed;
        if (_hasBlurSurface)
        {
            UpdateBlurVisualSize(
                _blurHost.ActualWidth > 0 ? _blurHost.ActualWidth : ActualWidth,
                _blurHost.ActualHeight > 0 ? _blurHost.ActualHeight : ActualHeight);
        }

        _scrimOverlay.Visibility = Visibility.Visible;
    }

    private void HideBlurLayers()
    {
        _blurHost.Visibility = Visibility.Collapsed;
        _scrimOverlay.Visibility = Visibility.Collapsed;
    }

    private void ClearDisplayedImage()
    {
        _image.Source = null;
        _loadedSource = null;
        _loadedDecodeWidth = 0;
        _loadedDecodeHeight = 0;
        HideBlurLayers();
        DisposeBlurSurface();
    }

    private void DisposeBlurSurface()
    {
        _hasBlurSurface = false;
        if (_surfaceBrush is not null)
        {
            _surfaceBrush.Surface = null;
        }

        _blurSurface?.Dispose();
        _blurSurface = null;
    }

    private void DisposeBlurVisual()
    {
        DisposeBlurSurface();
        ElementCompositionPreview.SetElementChildVisual(_blurHost, null);

        _blurVisual?.Dispose();
        _blurVisual = null;

        _maskBrush?.Dispose();
        _maskBrush = null;

        _maskSurfaceBrush?.Dispose();
        _maskSurfaceBrush = null;

        _maskVisualSurface?.Dispose();
        _maskVisualSurface = null;

        _maskVisual?.Dispose();
        _maskVisual = null;

        _maskGradient?.Dispose();
        _maskGradient = null;

        _blurBrush?.Dispose();
        _blurBrush = null;

        _surfaceBrush?.Dispose();
        _surfaceBrush = null;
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