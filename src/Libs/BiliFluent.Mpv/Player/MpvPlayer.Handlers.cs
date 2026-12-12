// Copyright (c) Richasy. All rights reserved.
// Licensed under the MIT License.

using System.Timers;

namespace Richasy.MpvKernel.Player;

public sealed partial class MpvPlayer
{
    private void OnStatusTimerElapsedAsync(object? sender, ElapsedEventArgs e)
    {
        RunPlayerCallbackAsync(() =>
        {
            // Five-second state checks, thirty-second correction for observed values.
            var refreshObserved = Interlocked.Increment(ref _statusRefreshTicks) % ObservedPropertyRefreshTicks == 0;
            return RefreshStatusAsync(refreshObserved);
        }, "status-timer");
    }

    private void OnHistoryTimerElapsedAsync(object? sender, ElapsedEventArgs e)
    {
        RunPlayerCallbackAsync(() =>
        {
            // Capture the whole request now. Its observer only retains a logger after await.
            var history = _historyResolver;
            return history != null && !IsLoading && Duration > 0 && !Client.IsDisposed
                ? history.SaveHistoryAsync(Position, Duration, PlaybackState)
                : Task.CompletedTask;
        }, "history-timer");
    }

    private void OnClientShutdown(object? sender, EventArgs e)
    {
        RunPlayerCallback(() =>
        {
            DetachClientEvents();
            PostCounted(_ => SetShutdownProperties());
        }, "shutdown");
    }

    private void OnFileEnd(object? sender, EventArgs e)
    {
        RunPlayerCallback(() =>
        {
            if (_isTlsError) return;

            var snapshot = Client.CaptureFileEndState();
            PostCounted(_ => ApplyPlaybackState(snapshot.Result.Value, snapshot.StateSequence,
                snapshot.AudioResumePresentationVersion, isFileEnd: true));
        }, "file-end");
    }

    private void OnDataNotify(object? sender, MpvClientNotifyEventArgs e)
        => RunPlayerCallbackAsync(() => HandleDataNotifyAsync(e), "data-notify");

    private async Task HandleDataNotifyAsync(MpvClientNotifyEventArgs e)
    {
        switch (e.Id)
        {
            case MpvClientEventId.StateChanged:
                if (e.AudioResumePresentationVersion is { } version && e.Data is MpvPlayerState state)
                    PostCounted(_ => ApplyPlaybackState(state, e.StateSequence, version));
                break;
            case MpvClientEventId.VolumeChanged:
                PostCounted(_ => Volume = (double)e.Data!);
                break;
            case MpvClientEventId.SpeedChanged:
                PostCounted(_ => PlaybackRate = (double)e.Data!);
                break;
            case MpvClientEventId.DurationChanged:
                PostCounted(_ => Duration = (double)e.Data!);
                break;
            case MpvClientEventId.PositionChanged:
                QueuePosition((double)e.Data!);
                break;
            case MpvClientEventId.FullScreenChanged:
                PostCounted(_ => IsFullScreen = (bool)e.Data!);
                break;
            case MpvClientEventId.CompactOverlayChanged:
                PostCounted(_ => IsCompactOverlay = (bool)e.Data!);
                break;
            case MpvClientEventId.TrackCountChanged:
                await InitializeTracksAsync().ConfigureAwait(false);
                break;
            case MpvClientEventId.PlaybackRestart:
                _isTlsError = false;
                PostCounted(_ => IsPlaybackInitialized = true);
                break;
            case MpvClientEventId.CacheSpeedChanged:
                PostCounted(_ => CacheSpeed = (long)e.Data!);
                break;
            default:
                break;
        }
    }

    private void OnErrorOccurred(object? sender, MpvError e)
    {
        RunPlayerCallback(() =>
        {
            if (e == MpvError.TlsError) _isTlsError = true;
        }, "player-error");
    }

    private void OnFileLoaded(object? sender, EventArgs e)
        => RunPlayerCallbackAsync(HandleFileLoadedAsync, "file-loaded");

    private async Task HandleFileLoadedAsync()
    {
        PostCounted(_ => IsLoading = false);
        await RefreshStatusAsync().ConfigureAwait(false);
        TryRunPlayerWork(() =>
        {
            if (Math.Abs(Duration - 1) < 0.01)
                PostCounted(_ => Client.ThrowError(MpvError.LoadingFailed));
        });
    }

    private void OnFileLoading(object? sender, EventArgs e)
        => PostCounted(_ => IsLoading = true);

    // Both admission and execution are guarded: old UI queue entries become no-ops.
    private void PostCounted(SendOrPostCallback callback)
    {
        RunPlayerCallback(() =>
        {
            lock (_uiPostSync)
            {
                var epoch = ++_uiPostEpoch;
                EnqueueCounted(() =>
                {
                    // If coalescing moved a position past this state (e.g. Seeking or EOF),
                    // deliver it here only if it originally preceded this state.
                    PendingPosition? position;
                    lock (_uiPostSync)
                    {
                        position = TakePositionThroughLocked(epoch - 1);
                    }
                    try { ApplyPendingPosition(position); }
                    finally { callback(null); }
                });
            }
        }, "ui-enqueue");
    }

    private void QueuePosition(double value)
    {
        lock (_uiPostSync)
        {
            var version = Interlocked.Increment(ref _positionUpdateVersion);
            Interlocked.Exchange(ref _latestPosition, new PendingPosition(value, version, _uiPostEpoch));
            if (!_positionPostPending) PostPositionLocked();
        }
    }

    private void PostPositionLocked()
    {
        var epoch = _uiPostEpoch;
        _positionPostPending = true;
        try { EnqueueCounted(() => DrainPosition(epoch)); }
        catch
        {
            _positionPostPending = false;
            throw;
        }
    }

    private void DrainPosition(long epoch)
    {
        PendingPosition? position;
        lock (_uiPostSync)
        {
            _positionPostPending = false;
            position = TakePositionThroughLocked(epoch);
            if (_latestPosition is not null) PostPositionLocked();
        }

        ApplyPendingPosition(position);
    }

    private PendingPosition? TakePositionThroughLocked(long epoch)
        => _latestPosition is { Epoch: var positionEpoch } && positionEpoch <= epoch
            ? Interlocked.Exchange(ref _latestPosition, null)
            : null;

    private void ApplyPendingPosition(PendingPosition? position)
    {
        if (position is not null && position.Version == Interlocked.Read(ref _positionUpdateVersion))
        {
            Position = position.Value;
        }
    }

    private void EnqueueCounted(Action callback)
    {
        Client.CountUiPost();
        _uiContext.Post(_ => RunPlayerCallback(callback, "ui-post"), null);
    }
}
