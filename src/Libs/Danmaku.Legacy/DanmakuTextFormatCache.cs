// Copyright (c) Bili Copilot. All rights reserved.

using System;
using System.Collections.Generic;

namespace Richasy.Danmaku.Legacy;

// Wrapping remains part of the style: fixed danmaku and subtitles wrap, rolling ones do not.
internal readonly record struct DanmakuTextFormatKey(string FontFamily, float FontSize, bool IsBold, bool Wrap);

internal sealed class DanmakuTextFormatCache<TFormat>(Func<DanmakuTextFormatKey, TFormat> createFormat) : IDisposable
    where TFormat : IDisposable
{
    private const int Capacity = 32;
    private readonly object _gate = new();
    private readonly Dictionary<DanmakuTextFormatKey, TFormat> _formats = new(Capacity);
    private readonly Queue<DanmakuTextFormatKey> _insertionOrder = new(Capacity);
    private bool _closed;

    // Only the layout constructor borrows the format. Keep it synchronized with
    // DirectWrite's lazy format realization and prevent disposal while borrowing.
    internal TLayout CreateLayout<TState, TLayout>(DanmakuTextFormatKey key, TState state, Func<TFormat, TState, TLayout> createLayout)
        where TLayout : class
    {
        lock (_gate)
        {
            if (_closed) return null;
            if (!_formats.TryGetValue(key, out var format))
            {
                if (_formats.Count == Capacity)
                {
                    var oldest = _insertionOrder.Dequeue();
                    _formats.Remove(oldest, out var evicted);
                    evicted.Dispose();
                }

                format = createFormat(key);
                _formats.Add(key, format);
                _insertionOrder.Enqueue(key);
            }

            return createLayout(format, state);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_closed) return;
            _closed = true;
            foreach (var format in _formats.Values) format.Dispose();
            _formats.Clear();
            _insertionOrder.Clear();
        }
    }
}
