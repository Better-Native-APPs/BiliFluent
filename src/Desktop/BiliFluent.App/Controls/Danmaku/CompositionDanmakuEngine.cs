using Microsoft.Extensions.Logging;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.UI.Composition;
using Microsoft.Graphics.DirectX;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Hosting;
using Richasy.Danmaku.Enums;
using Richasy.Danmaku.Legacy;
using Richasy.Danmaku.Models;
using System.Diagnostics;
using System.Numerics;

namespace BiliCopilot.UI.Controls.Danmaku;

/// <summary>UI-thread scheduler for ordinary danmaku; the compositor owns all per-frame motion.</summary>
internal sealed partial class CompositionDanmakuEngine
{
    private const double DefaultLifetimeMs = 4000;
    private const float LaneGap = 4;
    private const int MaxIdleSprites = 32;
    private const long MaxIdleSurfaceBytes = 8 * 1024 * 1024;
    private const DirectXPixelFormat RasterPixelFormat = DirectXPixelFormat.B8G8R8A8UIntNormalized;
    private readonly FrameworkElement _host;
    private readonly Compositor _compositor;
    private readonly ContainerVisual _layer;
    private readonly InsetClip _clip;
    private readonly CompositionEasingFunction _linear;
    private readonly DispatcherQueueTimer _timer;
    private readonly ILogger _logger;
    private readonly List<ActiveItem> _active = [];
    private readonly List<DanmakuItem> _items = [];
    private readonly List<SurfaceSlot> _idleSprites = new(MaxIdleSprites);
    private long _idleSurfaceBytes;
    private CanvasDevice? _device;
    private CompositionGraphicsDevice? _graphics;
    private ActiveItem? _frozen;
    private int _next;
    private bool _visible = true;
    private bool _paused = true;
    private bool _closed;
    private double _positionMs;
    private long _positionAt = Stopwatch.GetTimestamp();
    private float _width;
    private float _height;
    private float _rasterScale = 1;
    private double _speed = 1;
    private double _extraSpeed = 1;
    private double _fontScale = 1;
    private float _area = 1;
    private float _outline = 1;
    private string _font = "Microsoft YaHei UI";
    private bool _bold = true;
    private bool _rolling = true;
    private bool _top = true;
    private bool _bottom = true;
    private bool _autoDensity = true;
    private int _density = -1;

    internal CompositionDanmakuEngine(FrameworkElement host, ILogger logger)
    {
        _host = host;
        _logger = logger;
        _compositor = ElementCompositionPreview.GetElementVisual(host).Compositor;
        _layer = _compositor.CreateContainerVisual();
        _clip = _compositor.CreateInsetClip();
        _layer.Clip = _clip;
        _linear = _compositor.CreateLinearEasingFunction();
        ElementCompositionPreview.SetElementChildVisual(host, _layer);
        _timer = host.DispatcherQueue.CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(50);
        _timer.Tick += OnTick;
        _host.SizeChanged += OnHostSizeChanged;
        UpdateViewport();
    }

    internal void SetDanmakuList(IReadOnlyList<DanmakuItem> items)
    {
        VerifyAccess();
        Clear();
        _items.AddRange(items);
        UpdateTimer();
    }

    internal void UpdateViewport()
    {
        VerifyAccess();
        var width = (float)_host.ActualWidth;
        var height = (float)_host.ActualHeight;
        var scale = (float)(_host.XamlRoot?.RasterizationScale ?? 1);
        if (_width == width && _height == height && _rasterScale == scale) return;

        var now = Stopwatch.GetTimestamp();
        Snapshot(now);
        _width = width;
        _height = height;
        _rasterScale = scale;
        InvalidateRasterization();
        _layer.Size = new Vector2(width, height);
        for (var i = _active.Count - 1; i >= 0; i--)
        {
            var entry = _active[i];
            var y = entry.Item.Mode == DanmakuMode.Bottom ? height - entry.Lane - entry.Height : entry.Lane;
            if (y < 0 || y + entry.Height > height || width <= 0)
            {
                RemoveAt(i);
                continue;
            }

            entry.Y = y;
            if (!entry.Rolling) entry.X = (width - entry.Width) / 2;
            entry.EndX = entry.Item.Mode == DanmakuMode.ReverseRolling ? width : -entry.Width;
        }
        RestoreMotion(now);
        UpdateTimer();
    }

    internal void SetVisible(bool visible)
    {
        VerifyAccess();
        if (_visible == visible) return;
        var now = Stopwatch.GetTimestamp();
        Snapshot(now);
        SetClock(CurrentTime(now), now);
        _visible = visible;
        _layer.IsVisible = visible;
        RestoreMotion(now);
        UpdateTimer();
    }

    internal void Seek(uint ms)
    {
        VerifyAccess();
        ClearVisuals();
        var left = 0;
        var right = _items.Count;
        while (left < right)
        {
            var mid = left + ((right - left) / 2);
            if (_items[mid].StartMs < ms) left = mid + 1;
            else right = mid;
        }
        _next = left;
        InvalidateRasterization(rewind: false);
        SetClock(ms, Stopwatch.GetTimestamp());
        UpdateTimer();
    }

    internal void UpdateTime(uint ms)
    {
        VerifyAccess();
        var now = Stopwatch.GetTimestamp();
        // Only the player's explicit Seeking transition may clear visuals.
        // A delayed/quantized sample or the first sample after pause is not a seek.
        SetClock(ms, now);
    }

    internal void Pause()
    {
        VerifyAccess();
        if (_paused) return;
        var now = Stopwatch.GetTimestamp();
        SetClock(CurrentTime(now), now);
        _paused = true;
        Snapshot(now);
        RestoreMotion(now);
        UpdateTimer();
    }

    internal void Resume()
    {
        VerifyAccess();
        if (!_paused) return;
        _paused = false;
        var now = Stopwatch.GetTimestamp();
        _positionAt = now;
        RestoreMotion(now);
        ScheduleRasterization();
        UpdateTimer();
    }

    internal void SetRollingSpeed(double speed, double extraSpeed)
    {
        VerifyAccess();
        speed = Math.Max(0.1, speed);
        extraSpeed = Math.Max(0.1, extraSpeed);
        if (_speed == speed && _extraSpeed == extraSpeed) return;
        var now = Stopwatch.GetTimestamp();
        SetClock(CurrentTime(now), now);
        Snapshot(now);
        _speed = speed;
        _extraSpeed = extraSpeed;
        RestoreMotion(now);
    }

    internal void SetOpacity(double value) { VerifyAccess(); _layer.Opacity = (float)Math.Clamp(value, 0, 1); }
    internal void SetRollingAreaRatio(int value) { VerifyAccess(); _area = Math.Clamp(value, 1, 10) / 10f; }
    internal void SetDanmakuFontSizeOffset(double value)
    {
        VerifyAccess();
        if (_fontScale == value) return;
        _fontScale = value;
        InvalidateRasterization();
    }
    internal void SetFontFamilyName(string? value)
    {
        VerifyAccess();
        value ??= "Microsoft YaHei UI";
        if (_font == value) return;
        _font = value;
        InvalidateRasterization();
    }
    internal void SetIsTextBold(bool value)
    {
        VerifyAccess();
        if (_bold == value) return;
        _bold = value;
        InvalidateRasterization();
    }
    internal void SetOutlineSize(double value)
    {
        VerifyAccess();
        var outline = (float)Math.Max(0, value);
        if (_outline == outline) return;
        _outline = outline;
        InvalidateRasterization();
    }
    internal void SetRollingDensity(int value) { VerifyAccess(); _density = value > 0 ? value * 10 : -1; }
    internal void SetAutoControlDensity(bool value) { VerifyAccess(); _autoDensity = value; }

    internal void SetDanmakuEnabledType(bool rolling, bool top, bool bottom)
    {
        VerifyAccess();
        (_rolling, _top, _bottom) = (rolling, top, bottom);
        for (var i = _active.Count - 1; i >= 0; i--)
            if (!IsEnabled(_active[i].Item.Mode)) RemoveAt(i);
        UpdateTimer();
    }

    internal void AddRealtimeDanmaku(DanmakuItem item, bool insertToList)
    {
        VerifyAccess();
        item.AllowDensityControl = false;
        var queued = _visible && _realtime.Count < MaxPreparedItems;
        if (queued) _realtime.Enqueue(item);
        if (insertToList)
        {
            var index = _items.FindIndex(candidate => candidate.StartMs > item.StartMs);
            if (index < 0) index = _items.Count;
            _items.Insert(index, item);
            // The realtime queue owns this occurrence, including while paused.
            if (index < _next) _next++;
            else if (queued) item.IsRealtime = true;
        }
        ScheduleRasterization();
        UpdateTimer();
    }

    internal bool TryHitTest(double x, double y, out DanmakuHitInfo info)
        => TryHitTestCore(x, y, null, out info);

    internal bool TryFreezeItem(double x, double y, string sourceId, out DanmakuHitInfo info)
        => TryHitTestCore(x, y, sourceId, out info);

    private bool TryHitTestCore(double x, double y, string? freezeSourceId, out DanmakuHitInfo info)
    {
        VerifyAccess();
        info = default;
        if (!_visible || x < 0 || y < 0 || x >= _width || y >= _height) return false;
        var now = Stopwatch.GetTimestamp();
        for (var i = _active.Count - 1; i >= 0; i--)
        {
            var entry = _active[i];
            if (y < entry.Y || y > entry.Y + entry.Height) continue;
            var left = entry.LiveX(now);
            if (x < left || x > left + entry.Width) continue;
            var item = entry.Item;
            if (freezeSourceId is not null)
            {
                if (!string.Equals(item.Id, freezeSourceId, StringComparison.Ordinal)) return false;
                FreezeItem(entry, now);
            }
            info = new DanmakuHitInfo(item.Id, item.Text, item.StartMs, item.Mode, new Rect(left, entry.Y, entry.Width, entry.Height));
            return true;
        }
        return false;
    }

    private void FreezeItem(ActiveItem entry, long now)
    {
        if (entry == _frozen) return;
        ReleaseFrozenItem();
        Snapshot(entry, now);
        _frozen = entry;
        ApplyMotion(entry, now);
        UpdateTimer();
    }

    internal void ReleaseFrozenItem()
    {
        VerifyAccess();
        if (_frozen is not { } entry) return;
        _frozen = null;
        ApplyMotion(entry, Stopwatch.GetTimestamp());
        UpdateTimer();
    }

    internal void Clear()
    {
        VerifyAccess();
        ClearVisuals();
        _items.Clear();
        _next = 0;
        InvalidateRasterization(rewind: false);
        UpdateTimer();
    }

    internal void Close()
    {
        VerifyAccess();
        if (_closed) return;
        _closed = true;
        _timer.Stop();
        _timer.Tick -= OnTick;
        _host.SizeChanged -= OnHostSizeChanged;
        Clear();
        ElementCompositionPreview.SetElementChildVisual(_host, null);
        _layer.Dispose();
        _clip.Dispose();
        _linear.Dispose();
        ReleaseGraphics();
        RetireRasterizer();
    }

    private void OnTick(DispatcherQueueTimer sender, object args)
        => Pump(Stopwatch.GetTimestamp());

    private void OnHostSizeChanged(object sender, SizeChangedEventArgs args) => UpdateViewport();

    private void Pump(long now)
    {
        VerifyAccess();
        var started = Stopwatch.GetTimestamp();
        if (_visible && _width > 0 && _height > 0)
        {
            for (var i = _active.Count - 1; i >= 0; i--)
            {
                var entry = _active[i];
                if (!_paused && entry != _frozen && entry.Moving && entry.Elapsed(now) >= entry.DurationMs) RemoveAt(i);
            }

            var position = CurrentTime(now);
            var committed = 0;
            while (committed < MaxCommitsPerTick && Stopwatch.GetElapsedTime(started).TotalMilliseconds < CommitBudgetMs)
            {
                // Future scheduled textures cannot block an immediate send while paused.
                var index = FindReadyItem(position);
                if (index < 0) break;
                var prepared = _ready[index];
                _ready.RemoveAt(index);
                using (prepared) TrySpawn(prepared, prepared.Realtime ? 0 : Math.Max(0, position - prepared.Item.StartMs), now);
                committed++;
            }
        }
        ScheduleRasterization();
        UpdateTimer();
    }

    private int FindReadyItem(double position)
    {
        for (var i = 0; i < _ready.Count; i++)
        {
            var item = _ready[i];
            if (item.Realtime || (!_paused && item.Item.StartMs <= position)) return i;
        }
        return -1;
    }

    private bool TrySpawn(RasterizedItem prepared, double lateMs, long now)
    {
        var item = prepared.Item;
        if (_width <= 24 || _height <= 0 || !IsEnabled(item.Mode) || string.IsNullOrWhiteSpace(item.Text)) return false;
        var rolling = item.Mode is DanmakuMode.Rolling or DanmakuMode.ReverseRolling;
        if (rolling && item.AllowDensityControl && _density > 0
            && _active.Count(entry => entry.Rolling) >= _density) return false;
        if (!rolling && lateMs >= DefaultLifetimeMs) return false;

        try
        {
            var width = prepared.Width;
            var height = prepared.Height;

            var reverse = item.Mode == DanmakuMode.ReverseRolling;
            var velocity = GetSpeedDipPerSec(width, _rasterScale, _speed, _extraSpeed);
            var ageDistance = rolling ? (float)(lateMs / (1000 * _extraSpeed) * velocity) : 0;
            if (rolling && ageDistance >= _width + width) return false;
            var x = rolling ? reverse ? -width + ageDistance : _width - ageDistance : (_width - width) / 2;
            var endX = reverse ? _width : -width;
            var lane = FindLane(item, height, width, x, velocity, now);
            if (lane < 0) return false;
            var y = item.Mode == DanmakuMode.Bottom ? _height - lane - height : lane;

            EnsureGraphics();
            var pixelSize = new Size(prepared.PixelWidth, prepared.PixelHeight);
            var slot = RentSurface(pixelSize);
            try
            {
                var dpi = 96 * _rasterScale;
                using (var bitmap = CanvasBitmap.CreateFromBytes(_device!, prepared.Pixels,
                    prepared.PixelWidth, prepared.PixelHeight, Windows.Graphics.DirectX.DirectXPixelFormat.B8G8R8A8UIntNormalized,
                    dpi, CanvasAlphaMode.Premultiplied))
                using (var ds = CanvasComposition.CreateDrawingSession(slot.Surface,
                    new Rect(0, 0, pixelSize.Width, pixelSize.Height), dpi))
                {
                    // Clear recycled surfaces, including under transparent text edges.
                    ds.Clear(Colors.Transparent);
                    ds.DrawImage(bitmap);
                }

                slot.Sprite.Size = new Vector2(width, height);
                var entry = new ActiveItem(item, slot, width, height, lane, rolling)
                {
                    X = x, Y = y, EndX = endX, RemainingMediaMs = DefaultLifetimeMs - lateMs,
                };
                ApplyMotion(entry, Stopwatch.GetTimestamp());
                _layer.Children.InsertAtTop(slot.Sprite);
                _active.Add(entry);
                return true;
            }
            catch
            {
                slot.Dispose();
                throw;
            }
        }
        catch (Exception ex) when (_device?.IsDeviceLost(ex.HResult) == true)
        {
            _logger.LogWarning("Danmaku | Composition drawing device lost; re-creating graphics resources.");
            _device.RaiseDeviceLost();
            return false;
        }
    }

    private float FindLane(DanmakuItem item, float height, float width, float x, float speed, long now)
    {
        var rolling = item.Mode is DanmakuMode.Rolling or DanmakuMode.ReverseRolling;
        var limit = _height * _area;
        var lane = 0f;
        while (lane + height <= limit)
        {
            var next = lane;
            foreach (var entry in _active)
            {
                var oppositeFixed = item.Mode is DanmakuMode.Top or DanmakuMode.Bottom
                    && entry.Item.Mode is DanmakuMode.Top or DanmakuMode.Bottom && entry.Item.Mode != item.Mode;
                if (!oppositeFixed && entry.Item.Mode != item.Mode) continue;
                var candidateY = item.Mode == DanmakuMode.Bottom ? _height - lane - height : lane;
                if (candidateY >= entry.Y + entry.Height + LaneGap || candidateY + height + LaneGap <= entry.Y) continue;
                if (rolling && CanFollow(entry, width, x, speed, now)) continue;
                var occupiedUntil = item.Mode == DanmakuMode.Bottom ? _height - entry.Y : entry.Y + entry.Height;
                next = Math.Max(next, occupiedUntil + LaneGap);
            }
            if (next == lane) return lane;
            lane = next;
        }
        return rolling && (!_autoDensity || !item.AllowDensityControl) && height <= limit ? 0 : -1;
    }

    private bool CanFollow(ActiveItem previous, float width, float x, float speed, long now)
    {
        if (previous == _frozen || !previous.Moving) return false;
        var previousX = previous.LiveX(now);
        var reverse = previous.Item.Mode == DanmakuMode.ReverseRolling;
        var gap = reverse ? previousX - (x + width) : x - (previousX + previous.Width);
        var remainingSeconds = Math.Max(0, previous.DurationMs - previous.Elapsed(now)) / 1000;
        return gap - Math.Max(0, speed - previous.Speed) * remainingSeconds >= LaneGap;
    }

    private float GetFontSize(float baseSize)
    {
        var size = baseSize * _fontScale;
        if (_width < 800)
        {
            size *= _width / 800;
            if (size >= 30) size *= 0.75;
        }
        return (int)Math.Max(size, 2);
    }

    internal static float GetSpeedDipPerSec(float itemWidth, float rasterScale, double speed, double extraSpeed)
        => (float)(100 * speed * extraSpeed * (1 + Math.Min(itemWidth * rasterScale * 0.0015, 0.2)));

    private bool IsEnabled(DanmakuMode mode) => mode switch
    {
        DanmakuMode.Rolling or DanmakuMode.ReverseRolling => _rolling,
        DanmakuMode.Top => _top,
        DanmakuMode.Bottom => _bottom,
        _ => false,
    };

    private void Snapshot(long now)
    {
        foreach (var entry in _active) Snapshot(entry, now);
    }

    private void Snapshot(ActiveItem entry, long now)
    {
        entry.X = entry.LiveX(now);
        if (!entry.Rolling && entry.Moving) entry.RemainingMediaMs -= entry.Elapsed(now) * _extraSpeed;
        entry.Moving = false;
    }

    private void RestoreMotion(long now)
    {
        foreach (var entry in _active) ApplyMotion(entry, now);
    }

    private void ApplyMotion(ActiveItem entry, long now)
    {
        entry.Sprite.StopAnimation("Offset");
        entry.Sprite.Offset = new Vector3(entry.X, entry.Y, 0);
        entry.Moving = false;
        if (_paused || !_visible || entry == _frozen) return;

        entry.Moving = true;
        entry.StartAt = now;
        if (entry.Rolling)
        {
            entry.Speed = GetSpeedDipPerSec(entry.Width, _rasterScale, _speed, _extraSpeed);
            var distance = entry.Item.Mode == DanmakuMode.ReverseRolling ? entry.EndX - entry.X : entry.X - entry.EndX;
            entry.DurationMs = Math.Max(0, distance / entry.Speed * 1000);
            if (entry.DurationMs <= 0) return;
            using var motion = _compositor.CreateVector3KeyFrameAnimation();
            motion.Duration = TimeSpan.FromMilliseconds(Math.Max(1, entry.DurationMs));
            motion.InsertKeyFrame(0, new Vector3(entry.X, entry.Y, 0), _linear);
            motion.InsertKeyFrame(1, new Vector3(entry.EndX, entry.Y, 0), _linear);
            entry.Sprite.StartAnimation("Offset", motion);
        }
        else
        {
            entry.DurationMs = Math.Max(0, entry.RemainingMediaMs / _extraSpeed);
        }
    }

    private double CurrentTime(long now)
        => _positionMs + (_paused || !_visible ? 0 : Stopwatch.GetElapsedTime(_positionAt, now).TotalMilliseconds * _extraSpeed);

    private void SetClock(double ms, long now) => (_positionMs, _positionAt) = (ms, now);

    private void UpdateTimer()
    {
        var hasWork = _paused
            ? _realtime.Count > 0 || FindReadyItem(0) >= 0
            : _next < _items.Count || _ready.Count > 0 || _realtime.Count > 0
                || _rasterizing || _active.Any(static entry => entry.Moving);
        if (!_closed && _visible && _width > 24 && _height > 0 && hasWork)
        {
            if (!_timer.IsRunning) _timer.Start();
        }
        else
        {
            _timer.Stop();
        }
    }

    private void EnsureGraphics()
    {
        if (_graphics is not null) return;
        // Win2D's UI surfaces and upload bitmaps share this device with each other,
        // never with the worker's private CanvasDevice.
        var device = CanvasDevice.GetSharedDevice();
        var graphics = CanvasComposition.CreateCompositionGraphicsDevice(_compositor, device);
        _graphics = graphics;
        _device = device;
        device.DeviceLost += OnDeviceLost;
        graphics.RenderingDeviceReplaced += OnRenderingDeviceReplaced;
    }

    private void OnDeviceLost(CanvasDevice sender, object args)
        => _host.DispatcherQueue.TryEnqueue(() =>
        {
            if (_closed || !ReferenceEquals(sender, _device)) return;
            ClearVisuals();
            ReleaseGraphics();
            UpdateTimer();
        });

    private void OnRenderingDeviceReplaced(CompositionGraphicsDevice sender, object args)
        => _host.DispatcherQueue.TryEnqueue(() =>
        {
            if (_closed || !ReferenceEquals(sender, _graphics)) return;
            // Old surface contents are invalid even if the graphics object survives.
            ClearVisuals();
            ClearIdleSurfaces();
            UpdateTimer();
        });

    private void ReleaseGraphics()
    {
        ClearIdleSurfaces();
        if (_device is { } device) device.DeviceLost -= OnDeviceLost;
        _device = null;
        if (_graphics is { } graphics)
        {
            graphics.RenderingDeviceReplaced -= OnRenderingDeviceReplaced;
            graphics.Dispose();
        }
        _graphics = null;
    }

    private void ClearVisuals()
    {
        for (var i = _active.Count - 1; i >= 0; i--) RemoveAt(i);
    }

    private void RemoveAt(int index)
    {
        var entry = _active[index];
        _active.RemoveAt(index);
        if (entry == _frozen) _frozen = null;
        _layer.Children.Remove(entry.Sprite);
        entry.Sprite.StopAnimation("Offset");
        ReturnSurface(entry.Slot);
    }

    private SurfaceSlot RentSurface(Size size)
    {
        if (_idleSprites.Count == 0)
        {
            var surface = _graphics!.CreateDrawingSurface(size, RasterPixelFormat, DirectXAlphaMode.Premultiplied);
            CompositionSurfaceBrush? brush = null;
            SpriteVisual? sprite = null;
            try
            {
                brush = _compositor.CreateSurfaceBrush(surface);
                brush.Stretch = CompositionStretch.Fill;
                sprite = _compositor.CreateSpriteVisual();
                sprite.Brush = brush;
                return new SurfaceSlot(surface, brush, sprite, size);
            }
            catch
            {
                sprite?.Dispose();
                brush?.Dispose();
                surface.Dispose();
                throw;
            }
        }

        // Prefer an exact match to avoid reallocating the backing texture; use
        // the oldest idle sprite if Win2D must resize its surface anyway.
        var index = 0;
        for (var i = _idleSprites.Count - 1; i >= 0; i--)
        {
            if (!_idleSprites[i].Size.Equals(size)) continue;
            index = i;
            break;
        }
        var slot = _idleSprites[index];
        _idleSprites.RemoveAt(index);
        _idleSurfaceBytes -= slot.Bytes;
        if (slot.Size.Equals(size)) return slot;
        try
        {
            CanvasComposition.Resize(slot.Surface, size);
            slot.Size = size;
            return slot;
        }
        catch
        {
            slot.Dispose();
            throw;
        }
    }

    private void ReturnSurface(SurfaceSlot slot)
    {
        if (_closed || slot.Bytes > MaxIdleSurfaceBytes)
        {
            slot.Dispose();
            return;
        }
        while (_idleSprites.Count == MaxIdleSprites || slot.Bytes > MaxIdleSurfaceBytes - _idleSurfaceBytes)
        {
            var oldest = _idleSprites[0];
            _idleSprites.RemoveAt(0);
            _idleSurfaceBytes -= oldest.Bytes;
            oldest.Dispose();
        }
        _idleSprites.Add(slot);
        _idleSurfaceBytes += slot.Bytes;
    }

    private void ClearIdleSurfaces()
    {
        foreach (var slot in _idleSprites) slot.Dispose();
        _idleSprites.Clear();
        _idleSurfaceBytes = 0;
    }

    private void VerifyAccess()
    {
        if (!_host.DispatcherQueue.HasThreadAccess)
            throw new InvalidOperationException("Composition danmaku must be accessed on its UI DispatcherQueue.");
    }

    private sealed class SurfaceSlot(CompositionDrawingSurface surface, CompositionSurfaceBrush brush,
        SpriteVisual sprite, Size size) : IDisposable
    {
        internal CompositionDrawingSurface Surface { get; } = surface;
        internal SpriteVisual Sprite { get; } = sprite;
        internal Size Size { get; set; } = size;
        internal long Bytes => (long)Size.Width * (long)Size.Height * 4;

        public void Dispose()
        {
            Sprite.Dispose();
            brush.Dispose();
            Surface.Dispose();
        }
    }

    private sealed class ActiveItem(DanmakuItem item, SurfaceSlot slot, float width, float height, float lane, bool rolling)
    {
        internal DanmakuItem Item { get; } = item;
        internal SurfaceSlot Slot { get; } = slot;
        internal SpriteVisual Sprite => Slot.Sprite;
        internal float Width { get; } = width;
        internal float Height { get; } = height;
        internal float Lane { get; } = lane;
        internal bool Rolling { get; } = rolling;
        internal float X { get; set; }
        internal float Y { get; set; }
        internal float EndX { get; set; }
        internal float Speed { get; set; }
        internal double DurationMs { get; set; }
        internal double RemainingMediaMs { get; set; }
        internal long StartAt { get; set; }
        internal bool Moving { get; set; }

        internal double Elapsed(long now) => Math.Max(0, Stopwatch.GetElapsedTime(StartAt, now).TotalMilliseconds);

        internal float LiveX(long now)
            => Rolling && Moving
                ? X + ((EndX - X) * (float)(DurationMs > 0 ? Math.Clamp(Elapsed(now) / DurationMs, 0, 1) : 1))
                : X;
    }
}
