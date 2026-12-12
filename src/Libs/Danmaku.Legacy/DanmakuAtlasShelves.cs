using System;

namespace Richasy.Danmaku.Legacy;

internal sealed class DanmakuAtlasShelves(int width, int height, int maxPages)
{
    private const int Gutter = 1;
    private readonly Page[] _pages = new Page[maxPages];
    private int _pageCount;

    public bool Fits(int spriteWidth, int spriteHeight)
        => spriteWidth > 0 && spriteHeight > 0
            && spriteWidth <= width - 2 * Gutter && spriteHeight <= height - 2 * Gutter;

    public bool TryAllocate(int spriteWidth, int spriteHeight, out Placement placement)
    {
        placement = default;
        if (!Fits(spriteWidth, spriteHeight)) return false;

        for (int i = 0; i < _pageCount; i++)
        {
            if (_pages[i].TryAllocate(spriteWidth, spriteHeight, out placement)) return true;
        }

        if (_pageCount == _pages.Length) return false;
        var page = new Page(_pageCount, width, height);
        _pages[_pageCount++] = page;
        return page.TryAllocate(spriteWidth, spriteHeight, out placement);
    }

    public void Reset()
    {
        for (int i = 0; i < _pageCount; i++)
        {
            _pages[i].Reset();
        }
    }

    internal readonly record struct Placement(Page Page, int X, int Y, int Width, int Height, int PageGeneration)
    {
        public void Release() => Page.Release(PageGeneration);
    }

    internal sealed class Page(int index, int width, int height)
    {
        public int Index { get; } = index;
        public int ActiveCount { get; private set; }
        public bool NeedsClear { get; set; } = true;
        private int _currentX;
        private int _currentY;
        private int _rowHeight;
        private int _generation;

        public bool TryAllocate(int spriteWidth, int spriteHeight, out Placement placement)
        {
            int packedWidth = spriteWidth + 2 * Gutter;
            int packedHeight = spriteHeight + 2 * Gutter;
            int x = _currentX;
            int y = _currentY;
            int rowHeight = _rowHeight;
            if (x + packedWidth > width)
            {
                x = 0;
                y += rowHeight;
                rowHeight = 0;
            }
            if (y + packedHeight > height)
            {
                placement = default;
                return false;
            }

            _currentX = x + packedWidth;
            _currentY = y;
            _rowHeight = Math.Max(rowHeight, packedHeight);
            ActiveCount++;
            placement = new Placement(this, x + Gutter, y + Gutter, spriteWidth, spriteHeight, _generation);
            return true;
        }

        public void Release(int generation)
        {
            if (_generation == generation && --ActiveCount == 0)
            {
                Reset();
            }
        }

        public void Reset()
        {
            _currentX = _currentY = _rowHeight = ActiveCount = 0;
            NeedsClear = true;
            _generation++;
        }
    }
}
