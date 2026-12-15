// Copyright (c) BiliFluent. All rights reserved.

using BiliCopilot.UI.Features.Playback.Interaction;
using BiliCopilot.UI.Models.Constants;
using BiliCopilot.UI.Resolvers;
using BiliCopilot.UI.SponsorBlock.Rules;
using BiliCopilot.UI.Toolkits;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using Richasy.BiliKernel.Bili.Media;
using Richasy.BiliKernel.Models.Media;
using Richasy.MpvKernel;
using Richasy.MpvKernel.Core.Enums;
using Richasy.WinUIKernel.Share.Base;
using System.Globalization;

namespace BiliCopilot.UI.ViewModels.Core;

public sealed partial class PlayerViewModel
{
    private InteractiveGraphSession? _interactiveGraph;
    private DispatcherQueueTimer? _interactionCountdownTimer;
    private long _interactiveRootCid;
    private bool _interactionEofCheckStarted;
    private bool _interactionEofReached;

    [ObservableProperty]
    public partial bool IsInteractiveVideo { get; private set; }

    [ObservableProperty]
    public partial bool IsInteractiveVideoUnavailable { get; private set; }

    [ObservableProperty]
    public partial bool IsInteractiveTransitioning { get; private set; }

    internal InteractivePrompt? InteractionPrompt => _interactiveGraph?.Prompt;
    internal InteractiveEdgeInfo? InteractionEdge => _interactiveGraph?.Edge;
    internal InteractiveSkin? CurrentSkin => _interactiveGraph?.CurrentSkin;
    internal IReadOnlyList<StoryNodeEntry> InteractionRoute => _interactiveGraph?.LocalRouteHistory ?? [];
    internal IReadOnlyList<InteractiveVisibleVariable> VisibleVariables => _interactiveGraph?.VisibleVariables ?? [];
    internal double InteractionCountdown { get; private set; }

    private void ResetInteractiveVideo()
    {
        _interactionCountdownTimer?.Stop();
        _interactiveGraph = null;
        _interactiveRootCid = 0;
        InteractionCountdown = 0;
        IsInteractiveVideo = false;
        IsInteractiveVideoUnavailable = false;
        IsInteractiveTransitioning = false;
        NotifyInteractionEdge();
    }

    private async Task InitializeInteractiveVideoAsync(VideoConnectorViewModel video)
    {
        IsInteractiveVideo = true;
        var token = CurrentPlaybackToken;
        var service = this.Get<IPlayerService>();
        try
        {
            if (video._part is not { } part || !long.TryParse(part.Identifier.Id, out _interactiveRootCid) || _interactiveRootCid <= 0)
                throw new InvalidOperationException("The interactive video has no root segment.");

            var version = ParseGraphVersion(video._view.InteractiveVideoSnapshot);
            if (version <= 0) version = await RefreshGraphVersionAsync(service, video, token);
            var id = string.IsNullOrWhiteSpace(video.BvId) ? video._view.Information.Identifier.Id : video.BvId;
            var attempt = new InteractiveGraphSession(id, version);
            var (session, edge, restarted) = await ResolveInteractionEdgeAsync(service, video, attempt, 0, token);
            CheckMediaAdmission();
            var cid = GetRootCid(edge);
            video._part = CreateInteractionPart(video, cid, edge.Title);
            _interactiveRootCid = cid;
            session.Enter(new(edge, cid));
            _interactiveGraph = session;
            NotifyInteractionEdge();
            if (restarted) ShowInteractionGraphChanged();
        }
        catch (Exception ex) when (!token.IsCancellationRequested && !IsPlaybackClosing)
        {
            ReportInteractionFailure(ex);
        }
    }

    private static long ParseGraphVersion(InteractiveVideoSnapshot? snapshot)
        => long.TryParse(snapshot?.GraphVersion, NumberStyles.None, CultureInfo.InvariantCulture, out var version) ? version : 0;

    private async Task<long> RefreshGraphVersionAsync(IPlayerService service, VideoConnectorViewModel video, CancellationToken token)
    {
        var version = await service.GetInteractiveGraphVersionAsync(video._view.Information.Identifier, _interactiveRootCid, token);
        return ParseGraphVersion(version) is > 0 and var current
            ? current : throw new InvalidOperationException("The server did not supply an interactive graph version.");
    }

    private Task<(InteractiveGraphSession Session, InteractiveEdgeInfo Edge, bool Restarted)> ResolveInteractionEdgeAsync(
        IPlayerService service, VideoConnectorViewModel video, InteractiveGraphSession session, long edgeId, CancellationToken token)
        => InteractiveGraphSession.ResolveEdgeAsync(session, edgeId,
            (version, edge, buvid, cancellation) => service.GetInteractiveEdgeInfoAsync(session.VideoId, version, edge, buvid, cancellation),
            cancellation => RefreshGraphVersionAsync(service, video, cancellation), token);

    private long GetRootCid(InteractiveEdgeInfo edge)
        => edge.StoryList?.FirstOrDefault(node => node.Cid > 0 && (node.EdgeId == edge.EdgeId || node.NodeId == edge.EdgeId))?.Cid
            ?? _interactiveRootCid;

    private static VideoPart CreateInteractionPart(VideoConnectorViewModel video, long cid, string? title)
    {
        var key = cid.ToString(CultureInfo.InvariantCulture);
        var original = video._view.Parts?.FirstOrDefault(part => part.Identifier.Id == key);
        return new(new(key, title ?? original?.Identifier.Title ?? video.Title, original?.Identifier.Cover),
            original?.Index ?? 0, original?.Duration ?? 0);
    }

    internal Task ChooseInteractionAsync(InteractivePrompt prompt, InteractiveChoice choice)
        => ReferenceEquals(prompt, InteractionPrompt) && prompt.Choices.Contains(choice)
            ? BeginInteractionTransitionAsync(choice, null, restart: false) : Task.CompletedTask;

    internal Task BacktrackInteractionAsync(StoryNodeEntry entry)
    {
        var route = InteractionRoute;
        for (var i = 0; i < route.Count; i++)
        {
            if (ReferenceEquals(route[i], entry)) return BeginInteractionTransitionAsync(null, i, restart: false);
        }

        return Task.CompletedTask;
    }

    internal Task RestartInteractionAsync() => BeginInteractionTransitionAsync(null, null, restart: true);

    private Task BeginInteractionTransitionAsync(InteractiveChoice? choice, int? historyIndex, bool restart)
    {
        var version = CurrentGeneration;
        if (!IsCurrentPlayback(version) || IsConnecting || IsInteractiveTransitioning || IsInteractiveVideoUnavailable
            || _interactiveGraph is not { } session || Connector is not VideoConnectorViewModel video
            || Player is not { } player) return Task.CompletedTask;

        IsInteractiveTransitioning = true;
        _interactionCountdownTimer?.Stop();
        return OwnWork(ChangeInteractionSegmentAsync(session, video, player, choice, historyIndex, restart, version, CurrentPlaybackToken));
    }

    private async Task ChangeInteractionSegmentAsync(InteractiveGraphSession session, VideoConnectorViewModel video,
        Richasy.MpvKernel.Player.MpvPlayer player, InteractiveChoice? choice, int? historyIndex, bool restart,
        long version, CancellationToken token)
    {
        var entered = false;
        try
        {
            await _initializationGate.WaitAsync(token);
            entered = true;
            if (!IsCurrentPlayback(version)) return;
            var service = this.Get<IPlayerService>();
            var previous = historyIndex is int index ? session.LocalRouteHistory[index] : null;
            var requestedEdge = choice?.Id ?? previous?.EdgeId ?? 0;
            var (next, edge, restarted) = await ResolveInteractionEdgeAsync(service, video, session, requestedEdge, token);
            if (!IsCurrentPlayback(version)) return;
            if (restart && !restarted) next = new(next.VideoId, next.GraphVersion, next.Buvid);
            if (restarted || restart)
            {
                historyIndex = null;
                previous = null;
                choice = null;
            }

            var cid = choice?.Cid ?? previous?.Cid ?? GetRootCid(edge);
            var part = CreateInteractionPart(video, cid, edge.Title);
            var resolver = this.Get<VideoMediaSourceResolver>();
            resolver.Initialize(_snapshot, part);
            resolver.SetInitializationCancellation(token);
            resolver.WindowHandle = Window!.RenderHwnd;
            // Resolve playurl before retiring the current segment, so access errors leave it intact.
            await resolver.LoadMediaInfoAsync();
            if (!IsCurrentPlayback(version)) return;

            IsConnecting = true;
            CancelAudioResumeUserIntent();
            RetireSponsorBinding(RetirementReason.Replacement);
            await DrainInputAndSponsorAsync(seal: true);
            if (!IsCurrentPlayback(version)) return;
            await SuspendMpvDanmakuAsync();
            if (!IsCurrentPlayback(version)) return;
            ResetNetworkFailover();
            await SuspendNetworkMonitorAsync();
            if (!IsCurrentPlayback(version)) return;

            // The normal media/request revision guards now apply to this CID, without new media details,
            // connector, player, or HWND. New CID metadata is launched against the new generation.
            version = _playbackSession.AdvanceGeneration(version);
            ResetQualityEnhancementBadge();
            OnPropertyChanged(nameof(MediaGeneration));
            _pendingFanOutPosition = null;
            IsEnd = false;
            _isTlsFailed = false;
            _isDanmakuInitialized = false;
            IsDanmakuLoading = false;
            Danmaku.ClearAll();
            ResetChapters();
            ResetHighEnergy();
            ResetCommandDanmakuMedia();
            Subtitles.Clear();
            IsSubtitleEmpty = true;
            video._part = part;
            _sourceResolver = resolver;
            Title = part.Identifier.Title ?? video.Title;
            NativeContentTitle = Title;
            var history = this.Get<VideoMediaHistoryResolver>();
            history.Initialize(video._view, part, _snapshot, startFromBeginning: true);
            _historyResolver = history;
            resolver.WillRelayNextLoad = player.WillRelayNextOnDemandLoad;
            ConfigureAdaptiveCaps(resolver);
            WatchAutomaticAudio();
            StartNetworkMonitor();
            InitializeVideoChapters();
            InitializeVideoHighEnergy();
            InitializeCommandDanmaku();

            await player.ReplaceSegmentAsync(resolver, history, player.Volume, player.PlaybackRate, token);
            if (!IsCurrentPlayback(version)) return;
            next.Enter(new(edge, cid, choice, historyIndex));
            _interactiveGraph = next;
            if (requestedEdge == 0 || restarted) _interactiveRootCid = cid;
            NotifyInteractionEdge();
            BindSponsorPlayback();
            if (restarted) ShowInteractionGraphChanged();
            await LoadSourcesAsync();
            if (!IsCurrentPlayback(version)) return;
            LoadAudioSelections();
            _ = OwnWork(LoadSubtitlesAsync());
        }
        catch (Exception ex) when (!token.IsCancellationRequested && !IsPlaybackClosing)
        {
            if (IsCurrentPlayback(version)) ReportInteractionFailure(ex);
        }
        catch (Exception) when (token.IsCancellationRequested || IsPlaybackClosing)
        {
            // Full-media replacement/close already owns the next native boundary.
        }
        finally
        {
            if (entered)
            {
                IsConnecting = false;
                _initializationGate.Release();
            }
            IsInteractiveTransitioning = false;
            if (IsCurrentPlayback(version)) UpdateInteractionPlayback();
        }
    }

    private void UpdateInteractionPlayback()
    {
        if (IsPlaybackClosing || IsConnecting || IsInteractiveTransitioning || IsInteractiveVideoUnavailable
            || _interactiveGraph is not { } session || Player is not { IsPlaybackInitialized: true, IsLoading: false } player) return;
        var pendingPosition = _playbackPosition.PendingPosition;
        var position = pendingPosition ?? player.Position;
        var atEnd = player.Duration > 0 && position >= player.Duration - 0.05;
        if (pendingPosition is not null || player.PlaybackState != MpvPlayerState.End)
        {
            _interactionEofCheckStarted = false;
            _interactionEofReached = false;
        }
        else if (!atEnd && !_interactionEofCheckStarted && Client is { IsDisposed: false } client)
        {
            _interactionEofCheckStarted = true;
            _ = OwnWork(ConfirmInteractionEofAsync(client, CurrentGeneration, _playbackPosition.Version));
        }

        var before = session.Prompt;
        InteractiveStep step;
        if (pendingPosition is not null)
        {
            // The requested position can dismiss an old prompt immediately, but only a native
            // position after the seek can open a new one or trigger an automatic choice.
            if (!session.DismissPromptOutsideWindow(position, player.Duration, atEnd)) return;
            step = default;
        }
        else
        {
            step = session.Advance(position, player.Duration, atEnd || _interactionEofReached, Environment.TickCount64);
        }
        if (InteractionCountdown != step.Countdown)
        {
            InteractionCountdown = step.Countdown;
            OnPropertyChanged(nameof(InteractionCountdown));
        }
        if (!ReferenceEquals(before, session.Prompt)) OnPropertyChanged(nameof(InteractionPrompt));

        if (step.AutoChoice is { } choice)
        {
            _ = BeginInteractionTransitionAsync(choice, null, restart: false);
            return;
        }

        if (step.Pause && player.PlaybackState is not (MpvPlayerState.Paused or MpvPlayerState.End))
            _ = OwnWork(PauseForInteractionAsync(CurrentGeneration));

        if (step.Countdown > 0)
        {
            if (_interactionCountdownTimer is null)
            {
                _interactionCountdownTimer = queue.CreateTimer();
                _interactionCountdownTimer.Interval = TimeSpan.FromMilliseconds(100);
                _interactionCountdownTimer.Tick += (_, _) => UpdateInteractionPlayback();
            }

            if (!_interactionCountdownTimer.IsRunning) _interactionCountdownTimer.Start();
        }
        else _interactionCountdownTimer?.Stop();
    }

    private async Task ConfirmInteractionEofAsync(Richasy.MpvKernel.Core.MpvClient client, long version, long positionVersion)
    {
        // Replacing or failing a file also reports End; only keep-open's native EOF is a story boundary.
        var reached = await Task.Run(() => client.GetProperty("eof-reached", out bool eof) == MpvError.Success && eof);
        if (!reached || !IsCurrentPlayback(version) || !_playbackPosition.IsLatest(positionVersion)
            || _playbackPosition.PendingPosition is not null || Player?.PlaybackState != MpvPlayerState.End) return;
        _interactionEofReached = true;
        UpdateInteractionPlayback();
    }

    private async Task PauseForInteractionAsync(long version)
    {
        try
        {
            if (_sponsor?.CanUseBinding == true) await SetUserPausedAsync(true);
            else if (_sponsor?.HasBinding != true && Client is { IsDisposed: false } client) await client.PauseAsync();
        }
        catch (Exception ex) { if (IsCurrentPlayback(version)) ReportInteractionFailure(ex); }
    }

    private void NotifyInteractionEdge()
    {
        _interactionEofCheckStarted = false;
        _interactionEofReached = false;
        OnPropertyChanged(nameof(InteractionEdge));
        OnPropertyChanged(nameof(CurrentSkin));
        OnPropertyChanged(nameof(InteractionPrompt));
        OnPropertyChanged(nameof(InteractionRoute));
        OnPropertyChanged(nameof(VisibleVariables));
    }

    private void ReportInteractionFailure(Exception ex)
    {
        logger.LogWarning("Interactive video unavailable: {ErrorType}, API code {Code}.",
            ex.GetType().Name, (ex as InteractiveGraphException)?.Code);
        _interactionCountdownTimer?.Stop();
        IsInteractiveVideoUnavailable = true;
    }

    private void ShowInteractionGraphChanged()
        => Window?.ShowTip(ResourceToolkit.GetLocalizedString(StringNames.InteractiveGraphRestarted), InfoType.Information);
}
