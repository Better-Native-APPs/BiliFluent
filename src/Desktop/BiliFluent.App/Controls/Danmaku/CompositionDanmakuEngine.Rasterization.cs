using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Text;
using Microsoft.UI;
using Microsoft.UI.Text;
using Richasy.Danmaku.Enums;
using Richasy.Danmaku.Models;
using System.Diagnostics;
using System.Numerics;
using Windows.Storage.Streams;
using Windows.UI;
using Microsoft.Extensions.Logging;
using PixelBuffer = Windows.Storage.Streams.Buffer;

namespace BiliCopilot.UI.Controls.Danmaku;

internal sealed partial class CompositionDanmakuEngine
{
    private const int RasterBatchSize = 6;
    private const int MaxPreparedItems = 12;
    private const int MaxScheduledPreparedItems = MaxPreparedItems - 2;
    private const int MaxCommitsPerTick = 2;
    private const double CommitBudgetMs = 2;
    private const double PrepareAheadMs = 500;
    private readonly List<RasterizedItem> _ready = [];
    private readonly Queue<DanmakuItem> _realtime = [];
    private readonly TextRasterizer _rasterizer = new();
    private CancellationTokenSource _rasterCancellation = new();
    private bool _rasterizing;
    private int _rasterGeneration;
    private int _rasterFirstIndex;
    private int _rasterBatchGeneration;

    private void InvalidateRasterization(bool rewind = true)
    {
        var previousGeneration = _rasterGeneration++;
        _rasterCancellation.Cancel();
        _rasterCancellation.Dispose();
        _rasterCancellation = new();
        // Prepared future items must be reconsidered using the new style/viewport.
        if (rewind)
        {
            foreach (var item in _ready)
                if (!item.Realtime) _next = Math.Min(_next, item.ListIndex);
            if (_rasterizing && _rasterBatchGeneration == previousGeneration)
                _next = Math.Min(_next, _rasterFirstIndex);
        }
        foreach (var item in _ready) item.Dispose();
        _ready.Clear();
        _realtime.Clear();
    }

    private void ScheduleRasterization()
    {
        if (_closed || !_visible || _width <= 24 || _height <= 0 || _rasterizing
            || _ready.Count >= MaxPreparedItems) return;
        var position = CurrentTime(Stopwatch.GetTimestamp());
        if (_realtime.Count == 0 && (_paused || _ready.Count >= MaxScheduledPreparedItems
            || _next >= _items.Count || _items[_next].StartMs > position + PrepareAheadMs)) return;
        var requests = new List<RasterRequest>(RasterBatchSize);
        var generation = _rasterGeneration;
        _rasterFirstIndex = _next;
        while (requests.Count < Math.Min(RasterBatchSize, MaxPreparedItems - _ready.Count))
        {
            var realtime = _realtime.TryDequeue(out var item);
            var index = _next;
            if (!realtime)
            {
                if (_paused || _ready.Count + requests.Count >= MaxScheduledPreparedItems) break;
                if (_next >= _items.Count || _items[_next].StartMs > position + PrepareAheadMs) break;
                item = _items[_next++];
                if (item.IsRealtime) { item.IsRealtime = false; continue; }
            }
            if (!IsEnabled(item!.Mode) || string.IsNullOrWhiteSpace(item.Text)) continue;
            requests.Add(new RasterRequest(item, index, realtime, _width, _rasterScale,
                GetFontSize(item.BaseFontSize), item.FontFamilyName ?? _font, item.IsBold ?? _bold, _outline));
        }
        if (requests.Count == 0) return;
        _rasterizing = true;
        _rasterBatchGeneration = generation;
        var token = _rasterCancellation.Token;
        _ = CompleteRasterizationAsync(requests, generation, token);
    }

    private async Task CompleteRasterizationAsync(List<RasterRequest> requests, int generation, CancellationToken token)
    {
        List<RasterizedItem>? prepared = null;
        Exception? error = null;
        try { prepared = await Task.Run(() => _rasterizer.Render(requests, token)).ConfigureAwait(false); }
        catch (OperationCanceledException) { }
        catch (Exception ex) { error = ex; }
        if (!_host.DispatcherQueue.TryEnqueue(() =>
        {
            _rasterizing = false;
            if (_closed || generation != _rasterGeneration)
            {
                if (prepared is not null) foreach (var item in prepared) item.Dispose();
                if (!_closed)
                {
                    ScheduleRasterization();
                    UpdateTimer();
                }
                return;
            }
            if (error is not null)
                _logger.LogWarning(error, "Danmaku | Background text rasterization failed.");
            if (prepared is not null)
            {
                foreach (var item in prepared)
                {
                    _ready.Add(item);
                }
            }
            // Commit on the bounded timer, not in a continuation burst.
            UpdateTimer();
        }) && prepared is not null)
            foreach (var item in prepared) item.Dispose();
    }

    private void RetireRasterizer()
    {
        _rasterCancellation.Cancel();
        _rasterCancellation.Dispose();
        // Device teardown waits for the single worker, never blocks the UI thread.
        _ = Task.Run(() => _rasterizer.Dispose());
    }

    private readonly record struct RasterRequest(DanmakuItem Item, int ListIndex, bool Realtime,
        float ViewportWidth, float Scale, float FontSize, string Font, bool Bold, float Outline);

    // The worker fills the buffer before publishing it and relinquishes it until
    // the UI commits or discards the item. No GPU resource crosses this boundary.
    private sealed class RasterizedItem(RasterRequest request, PixelBufferPool pool, PixelBuffer pixels,
        int pixelWidth, int pixelHeight) : IDisposable
    {
        private PixelBuffer? _pixels = pixels;
        internal DanmakuItem Item => request.Item;
        internal int ListIndex => request.ListIndex;
        internal bool Realtime => request.Realtime;
        internal IBuffer Pixels => _pixels!;
        internal int PixelWidth => pixelWidth;
        internal int PixelHeight => pixelHeight;
        internal float Width => pixelWidth / request.Scale;
        internal float Height => pixelHeight / request.Scale;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _pixels, null) is { } buffer) pool.Return(buffer);
        }
    }

    private sealed class PixelBufferPool
    {
        private const uint MaxRetainedBytes = 8 * 1024 * 1024;
        private readonly List<PixelBuffer> _buffers = new(MaxPreparedItems);
        private uint _retainedBytes;
        private bool _closed;

        internal PixelBuffer Rent(uint bytes)
        {
            lock (_buffers)
            {
                var best = -1;
                for (var i = 0; i < _buffers.Count; i++)
                {
                    var capacity = _buffers[i].Capacity;
                    if (capacity >= bytes && (best < 0 || capacity < _buffers[best].Capacity)) best = i;
                }
                if (best >= 0)
                {
                    var buffer = _buffers[best];
                    _buffers.RemoveAt(best);
                    _retainedBytes -= buffer.Capacity;
                    buffer.Length = bytes;
                    return buffer;
                }
            }
            return new PixelBuffer(bytes) { Length = bytes };
        }

        internal void Return(PixelBuffer buffer)
        {
            lock (_buffers)
            {
                if (_closed || buffer.Capacity > MaxRetainedBytes - _retainedBytes) return;
                // Replace the smallest idle buffer once the pool is full, so a workload
                // alternating short and long comments does not repeatedly allocate the long one.
                if (_buffers.Count == MaxPreparedItems)
                {
                    var smallest = 0;
                    for (var i = 1; i < _buffers.Count; i++)
                        if (_buffers[i].Capacity < _buffers[smallest].Capacity) smallest = i;
                    if (_buffers[smallest].Capacity >= buffer.Capacity) return;
                    _retainedBytes -= _buffers[smallest].Capacity;
                    _buffers.RemoveAt(smallest);
                }
                _buffers.Add(buffer);
                _retainedBytes += buffer.Capacity;
            }
        }

        internal void Close()
        {
            lock (_buffers)
            {
                _closed = true;
                _buffers.Clear();
                _retainedBytes = 0;
            }
        }
    }

    /// <summary>Worker-owned DirectWrite/Win2D resources; no XAML or Composition access.</summary>
    private sealed class TextRasterizer : IDisposable
    {
        private const int MaxScratchPixels = 2048 * 1024;
        private readonly object _gate = new();
        private readonly PixelBufferPool _pixelBuffers = new();
        private CanvasDevice? _device;
        private CanvasRenderTarget? _scratch;

        internal List<RasterizedItem> Render(List<RasterRequest> requests, CancellationToken token)
        {
            lock (_gate)
            {
                token.ThrowIfCancellationRequested();
                _device ??= new CanvasDevice();
                var prepared = new List<RasterizedItem>(requests.Count);
                try
                {
                    foreach (var request in requests)
                    {
                        token.ThrowIfCancellationRequested();
                        if (RenderItem(_device, request) is { } item) prepared.Add(item);
                    }
                    token.ThrowIfCancellationRequested();
                    return prepared;
                }
                catch (Exception ex)
                {
                    foreach (var item in prepared) item.Dispose();
                    if (_device.IsDeviceLost(ex.HResult))
                    {
                        ReleaseDevice();
                    }
                    throw;
                }
            }
        }

        private RasterizedItem? RenderItem(CanvasDevice device, RasterRequest request)
        {
            var item = request.Item;
            using var format = new CanvasTextFormat
            {
                FontFamily = request.Font, FontSize = request.FontSize,
                FontWeight = request.Bold ? FontWeights.Bold : FontWeights.Normal,
                WordWrapping = item.Mode is DanmakuMode.Rolling or DanmakuMode.ReverseRolling
                    ? CanvasWordWrapping.NoWrap : CanvasWordWrapping.Wrap,
                LocaleName = "zh-CN", Options = CanvasDrawTextOptions.EnableColorFont,
            };
            using var layout = new CanvasTextLayout(device, item.Text, format, request.ViewportWidth - 24, 0);
            var bounds = layout.DrawBounds;
            var pad = Math.Max(2, item.HasOutline ? request.Outline : 0);
            var pixelWidth = (int)Math.Ceiling((bounds.Width + 2 * pad) * request.Scale);
            var pixelHeight = (int)Math.Ceiling((bounds.Height + 2 * pad) * request.Scale);
            if (bounds.Width <= 0 || bounds.Height <= 0 || pixelWidth > device.MaximumBitmapSizeInPixels
                || pixelHeight > device.MaximumBitmapSizeInPixels) return null;
            var width = pixelWidth / request.Scale;
            var height = pixelHeight / request.Scale;
            // A 96-DPI target makes the readback rectangle exact in pixels. Scale
            // the drawing operations instead, so the scratch survives DPI changes.
            using var oversized = (long)pixelWidth * pixelHeight > MaxScratchPixels
                ? new CanvasRenderTarget(device, pixelWidth, pixelHeight, 96) : null;
            var bitmap = oversized ?? GetScratch(device, pixelWidth, pixelHeight);
            using (var ds = bitmap.CreateDrawingSession())
            {
                ds.Clear(Colors.Transparent);
                ds.Transform = Matrix3x2.CreateScale(request.Scale);
                var offset = new Vector2(pad - (float)bounds.X, pad - (float)bounds.Y);
                if (item.HasOutline && request.Outline > 0)
                {
                    var color = item.TextColor.R + item.TextColor.G + item.TextColor.B < 0x20 ? Colors.White : item.OutlineColor;
                    // Eight inexpensive glyph draws avoid CPU outline tessellation.
                    var radius = request.Outline / 2;
                    for (var y = -1; y <= 1; y++)
                        for (var x = -1; x <= 1; x++)
                            if (x != 0 || y != 0) ds.DrawTextLayout(layout, offset + new Vector2(x * radius, y * radius), color);
                }
                ds.DrawTextLayout(layout, offset, Color.FromArgb(255, item.TextColor.R, item.TextColor.G, item.TextColor.B));
                if (item.HasBorder) ds.DrawRectangle(0.5f, 0.5f, width - 1, height - 1, Colors.Gray);
            }

            var buffer = _pixelBuffers.Rent(checked((uint)pixelWidth * (uint)pixelHeight * 4));
            try
            {
                bitmap.GetPixelBytes(buffer, 0, 0, pixelWidth, pixelHeight);
                return new RasterizedItem(request, _pixelBuffers, buffer, pixelWidth, pixelHeight);
            }
            catch { _pixelBuffers.Return(buffer); throw; }
        }

        private CanvasRenderTarget GetScratch(CanvasDevice device, int width, int height)
        {
            var oldSize = _scratch?.SizeInPixels;
            if (oldSize is { } size && size.Width >= width && size.Height >= height) return _scratch!;

            var limit = (int)device.MaximumBitmapSizeInPixels;
            var grownWidth = Math.Min(limit, Math.Max((int)(oldSize?.Width ?? 0), (width + 63) / 64 * 64));
            var grownHeight = Math.Min(limit, Math.Max((int)(oldSize?.Height ?? 0), (height + 31) / 32 * 32));
            if ((long)grownWidth * grownHeight > MaxScratchPixels) (grownWidth, grownHeight) = (width, height);
            var previous = _scratch;
            _scratch = new CanvasRenderTarget(device, grownWidth, grownHeight, 96);
            previous?.Dispose();
            return _scratch;
        }

        private void ReleaseDevice()
        {
            _scratch?.Dispose();
            _scratch = null;
            _device?.Dispose();
            _device = null;
        }

        public void Dispose()
        {
            lock (_gate)
            {
                ReleaseDevice();
                _pixelBuffers.Close();
            }
        }
    }
}
