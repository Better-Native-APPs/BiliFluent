// Copyright (c) Richasy. All rights reserved.
// Licensed under the MIT License.

using Richasy.MpvKernel.Player.Models;

namespace Richasy.MpvKernel.Player;

public sealed partial class MpvPlayer
{
    /// <summary>
    /// Presents a requested audio recovery as playing and buffering while its source is renewed.
    /// This changes UI intent only; the client keeps the native player paused.
    /// </summary>
    public void PresentAudioOutputRecoveryResume()
    {
        var sequence = Volatile.Read(ref _lastAppliedStateSequence);
        var presentation = Client.AudioResumePresentationVersion;
        PostCounted(_ =>
        {
            // This is a UI-only overlay. Do not reassert a queued intent after a
            // newer native state or audio recovery presentation was observed.
            if (sequence == _lastAppliedStateSequence && presentation == Client.AudioResumePresentationVersion)
                SetPlaybackPresentation(MpvPlayerState.Buffering, recoveringAudio: true);
        });
    }

    private void ApplyPlaybackState(MpvPlayerState state, long sequence, long presentation, bool isFileEnd = false)
    {
        // Notification, refresh and EOF posts can arrive out of sampling order. Only
        // accepted snapshots advance the UI watermark, even if the value is unchanged.
        if (sequence <= _lastAppliedStateSequence || !Client.TryGetAudioResumePresentation(presentation, out var recoveringAudio))
            return;

        Volatile.Write(ref _lastAppliedStateSequence, sequence);
        if (isFileEnd) IsLoading = false;
        SetPlaybackPresentation(state, recoveringAudio && !isFileEnd);
    }

    private void SetPlaybackPresentation(MpvPlayerState state, bool recoveringAudio)
    {
        var next = new PlaybackPresentation(state, recoveringAudio);
        var previous = _playbackPresentation;
        var stateChanged = previous.State != next.State;
        var playingChanged = previous.IsPlaying != next.IsPlaying;
        var bufferingChanged = previous.IsBuffering != next.IsBuffering;
        var stoppedChanged = previous.IsStopped != next.IsStopped;

        if (stateChanged) OnPropertyChanging(nameof(PlaybackState));
        if (playingChanged) OnPropertyChanging(nameof(IsPlaying));
        if (bufferingChanged) OnPropertyChanging(nameof(IsBuffering));
        if (stoppedChanged) OnPropertyChanging(nameof(IsStopped));

        // Publish one UI presentation before any observer can read derived properties.
        _playbackPresentation = next;

        if (stateChanged) OnPropertyChanged(nameof(PlaybackState));
        if (playingChanged) OnPropertyChanged(nameof(IsPlaying));
        if (bufferingChanged) OnPropertyChanged(nameof(IsBuffering));
        if (stoppedChanged) OnPropertyChanged(nameof(IsStopped));
    }

    private void TryShowSubtitle()
        => RunPlayerCallback(() => _subtitleResolver?.ShowSubtitle(Convert.ToInt32(Position)), "subtitle");

    private async Task InitializeTracksAsync()
    {
        if (!TryStartPlayerOperation(Client.GetTracksAsync, out var pending)) return;
        var tracks = await pending.ConfigureAwait(false);
        if (_isDisposed) return;
        if (tracks.IsSuccess)
        {
            PostCounted(_ =>
            {
                var args = new MpvTrackUpdatedEventArgs(tracks.Value);
                TrackUpdated?.Invoke(this, args);
            });
        }
    }
}
