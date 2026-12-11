// Copyright (c) BiliFluent. All rights reserved.

namespace BiliCopilot.UI.Controls.Core;

internal interface IScreenBrightnessMonitor : IDisposable
{
    byte CurrentBrightness { get; }
    IReadOnlyList<byte> Levels { get; }
    bool TrySetBrightness(byte level);
}

internal sealed class ScreenBrightnessDrag(double surfaceHeight)
{
    // A released contact's final native write must finish before the next drag probes its starting level.
    private static readonly SemaphoreSlim NativeAccess = new(1);

    private readonly object _input = new();
    private double? _pendingDelta;
    private bool _ended;
    private volatile bool _cancelled;

    internal void Update(double deltaY)
    {
        lock (_input)
        {
            if (_ended) return;
            // Replace any queued position while the WMI provider is handling a change.
            _pendingDelta = deltaY;
            Monitor.Pulse(_input);
        }
    }

    internal void End(bool cancel)
    {
        lock (_input)
        {
            _cancelled = cancel;
            _ended = true;
            Monitor.Pulse(_input);
        }
    }

    internal async Task RunAsync(Func<IScreenBrightnessMonitor?> probe, Action<byte?> publish)
    {
        await NativeAccess.WaitAsync().ConfigureAwait(false);
        try
        {
            // This worker owns the COM apartment for the probe, every write, and release.
            if (!_cancelled)
                await Task.Factory.StartNew(() => Run(probe, publish), CancellationToken.None,
                    TaskCreationOptions.LongRunning, TaskScheduler.Default).ConfigureAwait(false);
        }
        finally
        {
            lock (_input) _ended = true;
            NativeAccess.Release();
        }
    }

    private void Run(Func<IScreenBrightnessMonitor?> probe, Action<byte?> publish)
    {
        if (_cancelled) return;
        using var monitor = probe();
        if (monitor is null || monitor.Levels.Count == 0) return;

        byte? previous = null;
        while (TryRead(out var deltaY))
        {
            var requested = monitor.CurrentBrightness - (100 * deltaY / surfaceHeight);
            var level = NearestLevel(monitor.Levels, requested);
            if (previous == level) continue;
            if (!monitor.TrySetBrightness(level))
            {
                if (previous.HasValue && !_cancelled) publish(null);
                return;
            }

            previous = level;
            if (!_cancelled) publish(level);
        }
    }

    private bool TryRead(out double deltaY)
    {
        lock (_input)
        {
            while (!_ended && !_pendingDelta.HasValue) Monitor.Wait(_input);
            if (_cancelled || _pendingDelta is not { } value)
            {
                deltaY = default;
                return false;
            }

            deltaY = value;
            _pendingDelta = null;
            return true;
        }
    }

    internal static byte NearestLevel(IReadOnlyList<byte> levels, double requested)
    {
        var target = Math.Clamp(requested, 0, 100);
        var nearest = levels[0];
        var distance = Math.Abs(nearest - target);
        for (var i = 1; i < levels.Count; i++)
        {
            var level = levels[i];
            var candidate = Math.Abs(level - target);
            if (candidate < distance || (candidate == distance && level < nearest))
            {
                nearest = level;
                distance = candidate;
            }
        }

        return nearest;
    }
}
