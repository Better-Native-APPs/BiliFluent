using BiliCopilot.UI.Models.Constants;
using BiliCopilot.UI.Toolkits;
using CommunityToolkit.Mvvm.Input;
using Richasy.MpvKernel;
using Richasy.MpvKernel.Core.Enums;

namespace BiliCopilot.UI.ViewModels.Core;

public sealed partial class PlayerViewModel
{
    private VideoLoopType _playbackLoopMode = SettingsToolkit.ReadLocalSetting(SettingNames.PlaybackLoopMode, VideoLoopType.None);
    private bool _handlingPlaybackLoop;

    public bool IsPlaybackLoopOff => _playbackLoopMode == VideoLoopType.None;
    public bool IsSinglePlaybackLoop => _playbackLoopMode == VideoLoopType.Single;
    public bool IsListPlaybackLoop => _playbackLoopMode == VideoLoopType.List;

    [RelayCommand]
    private void SetPlaybackLoopMode(string mode)
    {
        if (!CanNavigatePlaylist || !Enum.TryParse<VideoLoopType>(mode, out var loopMode) || !Enum.IsDefined(loopMode))
            return;

        _playbackLoopMode = loopMode;
        SettingsToolkit.WriteLocalSetting(SettingNames.PlaybackLoopMode, loopMode);
        // Refresh all three states even when the user clicks the already-selected item.
        OnPropertyChanged(nameof(IsPlaybackLoopOff));
        OnPropertyChanged(nameof(IsSinglePlaybackLoop));
        OnPropertyChanged(nameof(IsListPlaybackLoop));
        if (!IsPlaybackLoopOff && IsNextTipShown)
            RequestHideNextTip?.Invoke(this, EventArgs.Empty);
    }

    private async Task HandlePlaybackLoopAsync(long version)
    {
        if (IsPlaybackLoopOff || !CanNavigatePlaylist || IsConnecting || _handlingPlaybackLoop
            || _isTlsFailed || Player?.IsPlaybackInitialized != true || Client is not { IsDisposed: false } client)
        {
            return;
        }

        _handlingPlaybackLoop = true;
        try
        {
            // End is also presented on mpv stop/error events. keep-open preserves the real EOF flag.
            var eof = await Task.Run(() => client.GetProperty("eof-reached", out bool reached) == MpvError.Success && reached);
            if (!eof || !IsCurrentPlayback(version) || IsConnecting || IsPlaybackLoopOff || Player.PlaybackState != MpvPlayerState.End)
                return;

            IsEnd = false;
            if (IsListPlaybackLoop)
            {
                var advanced = Connector switch
                {
                    VideoConnectorViewModel video => await video.PlayNextInLoopAsync(),
                    PgcConnectorViewModel pgc => await pgc.PlayNextInLoopAsync(),
                    _ => false,
                };
                if (advanced || !IsCurrentPlayback(version)) return;
            }

            await ReplayAsync(0);
        }
        finally
        {
            _handlingPlaybackLoop = false;
        }
    }
}
