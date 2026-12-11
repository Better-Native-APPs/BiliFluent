using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Text;
using Microsoft.UI;
using Microsoft.UI.Text;
using Richasy.Danmaku.Enums;
using Richasy.Danmaku.Models;
using System.Diagnostics;
using System.Numerics;
using Windows.UI;
using Microsoft.Extensions.Logging;

namespace BiliCopilot.UI.Controls.Danmaku;

internal sealed partial class CompositionDanmakuEngine
{
    private const int RasterBatchSize = 6;
    private const int MaxPreparedItems = 12;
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

    private void InvalidateRasterization(bool rewind = true)
    {
        _rasterGeneration++;
        _rasterCancellation.Cancel();
        _rasterCancellation.Dispose();
        _rasterCancellation = new();
        // Prepared future items must be reconsidered using the new style/viewport.
        if (rewind)
        {
            foreach (var item in _ready)
                if (!item.Realtime) _next = Math.Min(_next, item.ListIndex);
            if (_rasterizing) _next = Math.Min(_next, _rasterFirstIndex);
        }
        foreach (var item in _ready) item.Dispose();
        _ready.Clear();
        _realtime.Clear();
    }

    private void ScheduleRasterization()
    {
        if (_closed || !_visible || _width <= 24 || _height <= 0 || _rasterizing
            || _ready.Count >= MaxPreparedItems || (_paused && _realtime.Count == 0)) return;
        var position = CurrentTime(Stopwatch.GetTimestamp());
        var requests = new List<RasterRequest>(RasterBatchSize);
        var generation = _rasterGeneration;
        _rasterFirstIndex = _next;
        while (requests.Count < Math.Min(RasterBatchSize, MaxPreparedItems - _ready.Count))
        {
            var realtime = _realtime.TryDequeue(out var item);
            var index = _next;
            if (!realtime)
            {
                if (_paused) break;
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
                if (!_closed) ScheduleRasterization();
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

    private sealed record RasterRequest(DanmakuItem Item, int ListIndex, bool Realtime,
        float ViewportWidth, float Scale, float FontSize, string Font, bool Bold, float Outline);

    private sealed class RasterizedItem(RasterRequest request, CanvasRenderTarget bitmap, float width, float height) : IDisposable
    {
        internal DanmakuItem Item => request.Item;
        internal int ListIndex => request.ListIndex;
        internal bool Realtime => request.Realtime;
        internal CanvasRenderTarget Bitmap { get; } = bitmap;
        internal float Width { get; } = width;
        internal float Height { get; } = height;
        public void Dispose() => Bitmap.Dispose();
    }

    /// <summary>Worker-owned DirectWrite/Win2D resources; no XAML or Composition access.</summary>
    private sealed class TextRasterizer : IDisposable
    {
        private readonly object _gate = new();
        private CanvasDevice? _device;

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
                        _device.RaiseDeviceLost();
                        _device.Dispose();
                        _device = null;
                    }
                    throw;
                }
            }
        }

        private static RasterizedItem? RenderItem(CanvasDevice device, RasterRequest request)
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
            var pixelWidth = (float)Math.Ceiling((bounds.Width + 2 * pad) * request.Scale);
            var pixelHeight = (float)Math.Ceiling((bounds.Height + 2 * pad) * request.Scale);
            if (bounds.Width <= 0 || bounds.Height <= 0 || pixelWidth > device.MaximumBitmapSizeInPixels
                || pixelHeight > device.MaximumBitmapSizeInPixels) return null;
            var width = pixelWidth / request.Scale;
            var height = pixelHeight / request.Scale;
            var bitmap = new CanvasRenderTarget(device, width, height, 96 * request.Scale);
            try
            {
                using var ds = bitmap.CreateDrawingSession();
                ds.Clear(Colors.Transparent);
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
                return new RasterizedItem(request, bitmap, width, height);
            }
            catch { bitmap.Dispose(); throw; }
        }

        public void Dispose()
        {
            lock (_gate) { _device?.Dispose(); _device = null; }
        }
    }
}
