using System;
using System.Runtime.ExceptionServices;
using Microsoft.Graphics.Canvas;
using Microsoft.UI;
using Windows.Foundation;

namespace Richasy.Danmaku.Legacy;

// All GPU writes happen on the Win2D game loop, with releases and resets
// serialized by the renderer's canvas lock.
internal sealed class DanmakuSpriteAtlas : IDisposable
{
    private const int MaxPages = 8;
    private readonly CanvasDevice _device;
    private readonly int _width;
    private readonly int _height;
    private readonly DanmakuAtlasShelves _shelves;
    private readonly CanvasRenderTarget[] _targets = new CanvasRenderTarget[MaxPages];
    private readonly CanvasDrawingSession[] _sessions = new CanvasDrawingSession[MaxPages];

    public DanmakuSpriteAtlas(CanvasDevice device)
    {
        _device = device;
        int maximumSize = device.MaximumBitmapSizeInPixels;
        _width = Math.Min(2048, maximumSize);
        _height = Math.Min(1024, maximumSize);
        _shelves = new DanmakuAtlasShelves(_width, _height, MaxPages);
    }

    public bool Fits(int width, int height) => _shelves.Fits(width, height);

    public bool TryAllocate(int width, int height, out Slot slot)
    {
        slot = default;
        if (!_shelves.TryAllocate(width, height, out var placement)) return false;

        slot = new Slot(placement, new Rect(placement.X, placement.Y, width, height));
        return true;
    }

    public CanvasDrawingSession OpenPage(Slot slot)
    {
        var page = slot.Placement.Page;
        int i = page.Index;
        _targets[i] ??= new CanvasRenderTarget(_device, _width, _height, 96);
        var session = _sessions[i] ??= _targets[i].CreateDrawingSession();
        if (page.NeedsClear)
        {
            session.Clear(Colors.Transparent);
            page.NeedsClear = false;
        }
        return session;
    }

    public CanvasRenderTarget GetTarget(Slot slot) => _targets[slot.Placement.Page.Index];

    public void EndWrites()
    {
        Exception error = null;
        for (int i = 0; i < _sessions.Length; i++)
        {
            var session = _sessions[i];
            _sessions[i] = null;
            try
            {
                session?.Dispose();
            }
            catch (Exception ex)
            {
                error ??= ex;
            }
        }
        if (error is not null) ExceptionDispatchInfo.Throw(error);
    }

    public void Reset() => _shelves.Reset();

    public void Dispose()
    {
        for (int i = 0; i < _targets.Length; i++)
        {
            _targets[i]?.Dispose();
            _targets[i] = null;
        }
    }

    internal readonly record struct Slot(DanmakuAtlasShelves.Placement Placement, Rect SourceRect)
    {
        public void Release() => Placement.Release();
    }
}
