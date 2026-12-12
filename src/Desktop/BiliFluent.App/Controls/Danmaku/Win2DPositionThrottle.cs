// Copyright (c) Bili Copilot. All rights reserved.

using System.Diagnostics;

namespace BiliCopilot.UI.Controls.Danmaku;

internal struct Win2DPositionThrottle
{
    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(60);
    private long? _lastTimestamp;
    private uint? _lastPosition;

    internal bool TryAdvance(uint position, long timestamp)
    {
        if ((_lastPosition is uint previousPosition && position <= previousPosition)
            || (_lastTimestamp is long previousTimestamp && Stopwatch.GetElapsedTime(previousTimestamp, timestamp) < Interval))
        {
            return false;
        }

        _lastPosition = position;
        _lastTimestamp = timestamp;
        return true;
    }

    internal void Reset() => this = default;

    internal void ResetInterval() => _lastTimestamp = null;
}
