using Richasy.MpvKernel.Core.Enums;

namespace BiliCopilot.UI.Controls.Danmaku;

/// <summary>
/// Reconciles MPV state snapshots with native pause events and the playback clock.
/// Accessed only by the panel dispatcher.
/// </summary>
internal sealed class DanmakuPlaybackState
{
    private uint? _lastPosition;
    private int _forwardSamples;
    private bool _nativePaused;

    internal bool IsAdvancing => _forwardSamples >= 2;

    internal static double NormalizeRate(double rate) => double.IsFinite(rate) && rate > 0 ? rate : 1d;

    internal bool ShouldRun(MpvPlayerState state)
        => !_nativePaused && (state == MpvPlayerState.Playing
            || (state is MpvPlayerState.Paused or MpvPlayerState.Buffering && IsAdvancing));

    internal void ObserveNativePause(bool paused)
    {
        _nativePaused = paused;
        ResetPosition();
    }

    internal void ObservePosition(uint position, MpvPlayerState state)
    {
        if (_nativePaused || state is MpvPlayerState.Idle or MpvPlayerState.End or MpvPlayerState.Seeking)
        {
            ResetPosition();
            return;
        }

        // A single forward sample may be a seek, late notification, or status refresh.
        if (_lastPosition is { } last)
        {
            if (position > last && _forwardSamples < 2) _forwardSamples++;
            else if (position < last) _forwardSamples = 0;
        }
        _lastPosition = position;
    }

    internal void ResetPosition() => (_lastPosition, _forwardSamples) = (null, 0);

    internal void ResetMedia() => ObserveNativePause(false);
}
