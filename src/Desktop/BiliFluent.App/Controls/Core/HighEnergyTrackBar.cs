// Copyright (c) BiliFluent. All rights reserved.

using BiliCopilot.UI.ViewModels.Core;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Richasy.BiliKernel.Models.Media;
using Richasy.MpvKernel.Player;
using System.ComponentModel;

namespace BiliCopilot.UI.Controls.Core;

/// <summary>A non-interactive seek activity wave for a slider or a passive progress bar.</summary>
public sealed partial class HighEnergyTrackBar : Canvas
{
    private const double SliderWaveHeight = 14;
    private const double BottomWaveHeight = 12;
    private const double SliderThumbInset = 9;
    private const double PixelTolerance = 0.5;
    private Slider? _slider;
    private Slider? _previewSlider;
    private ProgressBar? _progressBar;
    private PlayerViewModel? _owner;
    private MpvPlayer? _player;
    private VideoHighEnergyCurve? _curve;
    private IReadOnlyList<HighEnergyCurveBuilder.Point> _points = [];
    private double _duration;
    private double _geometryWidth = -1;
    private bool _layoutQueued;

    /// <summary>Initializes the decorative paths and their shared progress clip.</summary>
    public HighEnergyTrackBar()
    {
        InitializeComponent();
        Loaded += (_, _) => RefreshLayout();
        SizeChanged += (_, _) => LayoutWave();
        RegisterPropertyChangedCallback(VisibilityProperty, (_, _) => RefreshLayout());
    }

    private Slider? ActiveSlider => _owner?.IsPreviewProgressChanging == true ? _previewSlider ?? _slider : _slider;
    private RangeBase? ActiveRange => (RangeBase?)_progressBar ?? ActiveSlider;
    private double WaveHeight => _progressBar is null ? SliderWaveHeight : BottomWaveHeight;

    internal void AttachSliders(Slider slider, Slider? previewSlider = null)
    {
        // These sliders and their wave share the same transport lifetime.
        _slider = slider;
        _previewSlider = previewSlider;
        AttachRange(slider);
        if (previewSlider is not null) AttachRange(previewSlider);
    }

    internal void AttachProgressBar(ProgressBar progressBar)
    {
        _progressBar = progressBar;
        AttachRange(progressBar);
    }

    private void AttachRange(RangeBase range)
    {
        range.Loaded += (_, _) =>
        {
            range.ApplyTemplate();
            RefreshLayout();
        };
        range.SizeChanged += (_, _) => LayoutWave();
        range.ValueChanged += (sender, _) =>
        {
            if (ReferenceEquals(sender, ActiveRange)) UpdateClip();
        };
        range.RegisterPropertyChangedCallback(RangeBase.MaximumProperty, (_, _) => UpdateClip(force: true));
        range.RegisterPropertyChangedCallback(VisibilityProperty, (_, _) => RefreshLayout());
    }

    internal void SetOwner(PlayerViewModel? owner)
    {
        if (ReferenceEquals(_owner, owner)) return;
        if (_owner is not null) _owner.PropertyChanged -= OnOwnerPropertyChanged;
        _owner = owner;
        if (owner is not null) owner.PropertyChanged += OnOwnerPropertyChanged;
        SubscribePlayer(owner?.Player);
        RefreshCurve();
    }

    private void SubscribePlayer(MpvPlayer? player)
    {
        if (ReferenceEquals(_player, player)) return;
        if (_player is not null) _player.PropertyChanged -= OnPlayerPropertyChanged;
        _player = player;
        if (player is not null) player.PropertyChanged += OnPlayerPropertyChanged;
    }

    private void OnOwnerPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (!ReferenceEquals(sender, _owner)) return;
        if (args.PropertyName == nameof(PlayerViewModel.Player)) SubscribePlayer(_owner?.Player);
        if (args.PropertyName is nameof(PlayerViewModel.Player) or nameof(PlayerViewModel.HighEnergyCurve)
            or nameof(PlayerViewModel.IsHighEnergyBarVisible) or nameof(PlayerViewModel.CanSeek)
            or nameof(PlayerViewModel.IsConnecting) or nameof(PlayerViewModel.IsPlaybackClosing))
        {
            RefreshCurve();
        }
        else if (args.PropertyName == nameof(PlayerViewModel.IsPreviewProgressChanging))
        {
            if (_previewSlider is not null) RefreshLayout();
        }
    }

    private void OnPlayerPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is not (nameof(MpvPlayer.Duration) or nameof(MpvPlayer.IsLoading)
            or nameof(MpvPlayer.IsPlaybackInitialized))) return;
        if (DispatcherQueue.HasThreadAccess) RefreshIfCurrent();
        else DispatcherQueue.TryEnqueue(RefreshIfCurrent);

        void RefreshIfCurrent()
        {
            if (ReferenceEquals(sender, _player)) RefreshCurve();
        }
    }

    private void RefreshCurve()
    {
        var duration = _player?.Duration ?? 0;
        var curve = _owner?.HighEnergyCurve;
        if (!ReferenceEquals(curve, _curve) || !_duration.Equals(duration))
        {
            _curve = curve;
            _duration = duration;
            _points = HighEnergyCurveBuilder.Normalize(curve, duration);
            _geometryWidth = -1;
        }

        Visibility = _owner is { CanSeek: true, IsHighEnergyBarVisible: true, IsConnecting: false, IsPlaybackClosing: false }
            && _player is { IsPlaybackInitialized: true, IsLoading: false } && _points.Count > 0
            ? Visibility.Visible : Visibility.Collapsed;
        RefreshLayout();
    }

    internal void RefreshLayout()
    {
        if (!IsLoaded || Visibility != Visibility.Visible) return;
        LayoutWave();
        // A lazily loaded transport or a collapsed range can still be waiting for its first arrange.
        if (_layoutQueued) return;
        _layoutQueued = DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            _layoutQueued = false;
            if (IsLoaded) LayoutWave();
        });
    }

    private void LayoutWave()
    {
        if (Visibility != Visibility.Visible || ActiveRange is not { } range) return;

        var slider = range as Slider;
        var inset = slider is null ? 0 : SliderThumbInset;
        // The bottom wave has its own row above the bar; sliders use their actual template track.
        var top = slider is null ? ActualHeight : (ActualHeight / 2) - 2;
        if (IsLoaded && slider is { IsLoaded: true } && FindTrack(slider) is { ActualWidth: > 0 } track)
        {
            top = track.TransformToVisual(this).TransformPoint(default).Y;
        }

        SetLeft(WaveLayer, inset);
        SetTop(WaveLayer, top - WaveHeight);
        var width = Math.Max(0, ActualWidth - (2 * inset));
        WaveLayer.Visibility = width > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (width <= 0) return;

        var rebuild = Math.Abs(width - _geometryWidth) >= PixelTolerance || _geometryWidth <= 0;
        if (rebuild)
        {
            _geometryWidth = width;
            WaveLayer.Width = PlayedLayer.Width = width;
            WaveLayer.Height = PlayedLayer.Height = WaveHeight;
            // WinUI 3 PathGeometry cannot be shared across two Path elements (throws 0x80070057).
            UnplayedArea.Data = BuildGeometry(width, fill: true);
            PlayedArea.Data = BuildGeometry(width, fill: true);
            UnplayedRidge.Data = BuildGeometry(width, fill: false);
            PlayedRidge.Data = BuildGeometry(width, fill: false);
        }

        UpdateClip(force: true);
    }

    private void UpdateClip(bool force = false)
    {
        if (Visibility != Visibility.Visible || _geometryWidth <= 0 || ActiveRange is not { } range) return;
        var span = range.Maximum - range.Minimum;
        var ratio = span > 0 ? Math.Clamp((range.Value - range.Minimum) / span, 0, 1) : 0;
        var width = _geometryWidth * ratio;
        if (force || Math.Abs(width - PlayedClip.Rect.Width) >= PixelTolerance)
        {
            PlayedClip.Rect = new Rect(0, 0, width, WaveHeight);
        }
    }

    private PathGeometry BuildGeometry(double width, bool fill)
    {
        // Leave half a DIP on either side of the 1-DIP ridge so its stroke stays inside the wave.
        const double inset = 0.5;
        var height = WaveHeight - (2 * inset);
        var start = new Point(0, inset + ((1 - _points[0].Y) * height));
        var figure = new PathFigure { StartPoint = start, IsClosed = fill, IsFilled = fill };
        foreach (var segment in HighEnergyCurveBuilder.BuildSegments(_points, width, height))
        {
            figure.Segments.Add(new BezierSegment
            {
                Point1 = ToPoint(segment.Control1),
                Point2 = ToPoint(segment.Control2),
                Point3 = ToPoint(segment.End),
            });
        }

        if (fill)
        {
            figure.Segments.Add(new LineSegment { Point = new Point(width, WaveHeight) });
            figure.Segments.Add(new LineSegment { Point = new Point(0, WaveHeight) });
        }

        var geometry = new PathGeometry();
        geometry.Figures.Add(figure);
        return geometry;

        static Point ToPoint(HighEnergyCurveBuilder.Point point) => new(point.X, point.Y + inset);
    }

    private static FrameworkElement? FindTrack(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is FrameworkElement { Name: "HorizontalTrackRect" } track) return track;
            if (FindTrack(child) is { } nested) return nested;
        }

        return null;
    }
}
