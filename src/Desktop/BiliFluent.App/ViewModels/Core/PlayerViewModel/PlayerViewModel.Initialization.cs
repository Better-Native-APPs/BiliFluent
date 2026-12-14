// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.Diagnostics;
using BiliCopilot.UI.Features.Playback;
using BiliCopilot.UI.Hosting;
using BiliCopilot.UI.Models;
using BiliCopilot.UI.Toolkits;
using BiliCopilot.UI.SponsorBlock.Rules;
using BiliCopilot.UI.SponsorBlock.Playback;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace BiliCopilot.UI.ViewModels.Core;

public sealed partial class PlayerViewModel
{
    private readonly PlaybackSessionCoordinator _playbackSession = new();
    private long CurrentGeneration => _playbackSession.CurrentGeneration;
    private CancellationToken CurrentPlaybackToken => _playbackSession.CurrentToken;
    // AppViewModel is a singleton that also creates players; resolve lazily, never in this constructor.
    private AppViewModel? _appOwner;
    private AppViewModel AppOwner => _appOwner ??= this.Get<AppViewModel>();
    // Managed WaitAsync/Release gate (no AvailableWaitHandle); late callers may still use it.
    // It is collected with the VM, not disposed on close; a failed retained VM may live until exit.
#pragma warning disable CA2213
    private readonly SemaphoreSlim _initializationGate = new(1, 1);
#pragma warning restore CA2213
    private readonly List<Exception> _closeCancellationErrors = [];
    private bool _hostReady;
    private bool _independentInitializationCompleted;

    // A partial/failed/closing independent session still needs a reachable main owner.
    internal bool HasUsableIndependentHost => !IsEmbedded && _independentInitializationCompleted
        && _hostReady && !IsPlaybackClosing && Window?.GetWindow().IsVisible == true;

    internal bool IsPlaybackClosing => _playbackSession.IsClosing || Window?.IsClosed == true
        || Window?.IsDisposed == true || Client?.IsDisposed == true || (_liveAccountActive && _liveAccountEnded);

    internal bool HasPublishedClose => _playbackSession.CloseTask is not null;

    private bool IsCurrentPlayback(long version) => !IsPlaybackClosing && _playbackSession.CanPublish(version);

    private void CheckMediaAdmission()
    {
        if (_liveAccountActive && _liveAccount != CaptureLiveAccount())
        {
            _liveAccountEnded = true;
            Close();
            throw new OperationCanceledException("Live account scope ended.");
        }
        CurrentPlaybackToken.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(IsPlaybackClosing, this);
    }

#pragma warning disable VSTHRD003 // The coordinator joins this exact admitted operation; the wrapper owns no media gate.
    private Task OwnWork(Task task) => _playbackSession.OwnWork(task);
#pragma warning restore VSTHRD003

    private Task RunWithoutPlayerInputAsync(Func<Task> operation, bool nativeReplay = false)
    {
        if (IsPlaybackClosing) return Task.CompletedTask;
        // Close Sponsor admission synchronously, before any cancellation callback/await.
        if (nativeReplay) RetireSponsorBinding(RetirementReason.Replay);
        else _sponsor?.CloseAdmission(RetirementReason.Paused);
        var intent = !nativeReplay && _sponsor?.CanUseBinding == true
            ? _sponsor.NoteUserIntent(PlayerIntentKind.Pause) : null;
        return OwnWork(RunWithoutPlayerInputCoreAsync(operation, CurrentGeneration, CurrentPlaybackToken, nativeReplay, intent));
    }

    private async Task RunWithoutPlayerInputCoreAsync(Func<Task> operation, long version, CancellationToken token,
        bool nativeReplay, UserIntentTicket? intent)
    {
        var entered = false;
        try
        {
            await _initializationGate.WaitAsync(token);
            entered = true;
            token.ThrowIfCancellationRequested();
            if (!IsCurrentPlayback(version)) return;
            if (nativeReplay) RetireSponsorBinding(RetirementReason.Replay);
            else if (intent is null && _sponsor is not null) return;
            ++_inputCancellations;
            try
            {
                await DrainInputAndSponsorAsync(seal: nativeReplay);
                token.ThrowIfCancellationRequested();
                if (!IsCurrentPlayback(version)) return;
                // Cancellation cannot retract native Play/Resume already started by Replay.
                // Keep the gate until the real operation finishes; never join coordinator-owned work here.
                if (nativeReplay) await SuspendMpvDanmakuAsync();
                if (nativeReplay || intent is null) await operation();
                else await _sponsor!.OpaqueControlAsync(intent, operation);
                if (IsCurrentPlayback(version))
                {
                    if (nativeReplay) BindSponsorPlayback();
                    else _sponsor?.ReopenAdmission();
                }
            }
            finally { --_inputCancellations; }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally
        {
            if (intent is not null) _sponsor?.AbandonIntent(intent);
            if (entered) _initializationGate.Release();
        }
    }

    internal Task AttachHostAsync(IPlayerHost host, CancellationToken cancellationToken)
        => OwnWork(AttachHostCoreAsync(host, cancellationToken));

    private async Task AttachHostCoreAsync(IPlayerHost host, CancellationToken cancellationToken)
    {
        if (Window is not null && !ReferenceEquals(Window, host))
            throw new InvalidOperationException("A player session cannot change hosts.");
        ObjectDisposedException.ThrowIf(IsPlaybackClosing, this);
        Window = host; // Retain partial native creation on failure for real cleanup.
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _playbackSession.LifetimeToken);
        await host.ReadyAsync(linked.Token);
        linked.Token.ThrowIfCancellationRequested();
        _hostReady = true;
        BindHost();
        await AwaitSponsorApplicationBindingAsync();
    }

    public void Close() => _ = ObserveCloseAsync(CloseAsync());

    private async void OnHostCloseRequested(object? sender, EventArgs args)
    {
        try { await BiliCopilot.UI.Live.Application.LiveCloseDiagnostics.Invoke("window", CloseAsync); }
        catch (Exception ex) { ReportCloseFailure(ex); }
    }

    private async Task ObserveCloseAsync(Task task)
    {
        // Close is never OwnWork; this observer cannot become a prerequisite of its own close drain.
#pragma warning disable VSTHRD003
        try { await task; }
#pragma warning restore VSTHRD003
        catch (Exception ex) { ReportCloseFailure(ex); }
    }

    private void ReportCloseFailure(Exception ex)
    {
        if (HasOwnedLiveResources || IsLiveMedia)
            ex = new InvalidOperationException("Live close is incomplete. Owned resources are retained.");
        logger.LogError(ex, "Player cleanup failed; host ownership retained.");
        ErrorTelemetryReporter.ReportPlaybackFailure("PlayerCloseFailed", "player-close", ex);
        ErrorMessage = ex.Message;
        AppOwner.ShowTipCommand.Execute((ex.Message, Richasy.WinUIKernel.Share.Base.InfoType.Error));
    }

    // Cache before running cleanup: recursive/parallel close callers join the actual operation.
    public Task CloseAsync()
        => CloseAsync(IsEmbedded ? CancelEmbeddedOpeningForClose : null);

    // Resolve/capture only after publication, so even a capture failure has the same real close owner.
    private void CancelEmbeddedOpeningForClose()
        => AppOwner.CaptureEmbeddedOpeningCancellation(this)?.Invoke();

    internal Task CloseAsync(Action? cancelOpening)
        => _playbackSession.CloseAsync(() => StartCloseAsync(cancelOpening), retryFailed: false);

    private Task StartCloseAsync(Action? cancelOpening)
    {
        NativeContentTitle = null;
        ResetQualityEnhancementBadge();
        ResetInteractiveVideo();
        try { ReleaseSystemMediaTransportControls(_smtc); }
        catch (Exception ex) { _closeCancellationErrors.Add(ex); }
        if (HasOwnedLiveResources || IsLiveMedia)
        {
            BeginLiveClose();
            return CompleteLiveCloseAsync(cancelOpening);
        }
        _ = SuspendPlaybackDiagnosticsAsync();
        _ = SuspendNetworkMonitorAsync();
        ClearActiveCommandDanmakus();
        HideMpvDanmaku();
        StartSponsorApplicationCleanup();
        return CompleteCloseAsync(cancelOpening);
    }

    private void CancelOpeningForClose(Action? cancelOpening)
    {
        try { cancelOpening?.Invoke(); }
        catch (Exception ex) { _closeCancellationErrors.Add(ex); }
    }

    // These reservations represent only the active synchronous Cancel scope, not the close itself.
    // Reentrant close joins them through the existing owned-work drain; callers never await close here.
    internal TaskCompletionSource BeginSynchronousCancellationScope()
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _playbackSession.TrackWork(completion.Task);
        return completion;
    }

    internal void CompleteSynchronousCancellationScope(TaskCompletionSource completion)
    {
        completion.SetResult();
        _playbackSession.CompleteWork(completion.Task);
    }

    internal void RetainOpeningCancellationFailure(Exception error)
    {
        if (_playbackSession.IsClosing) _closeCancellationErrors.Add(error);
    }

    private async Task CompleteCloseAsync(Action? cancelOpening)
    {
        await Task.Yield(); // Publish the actual close worker before any cleanup callbacks.
        try
        {
            if (Window is MainPlayerHost host) await host.PrepareForCloseAsync();
            await TrySponsorApplicationCleanupAsync();
            RetireSponsorBinding(RetirementReason.Closing);
            CancelOpeningForClose(cancelOpening);
            // Keep synchronous callback completion, but one throwing source cannot skip the other.
#pragma warning disable VSTHRD103
            try { _playbackSession.CancelLifetime(); }
#pragma warning restore VSTHRD103
            catch (Exception ex) { _closeCancellationErrors.Add(ex); }
#pragma warning disable VSTHRD103
            try { _playbackSession.CancelCurrentSession(); }
#pragma warning restore VSTHRD103
            catch (Exception ex) { _closeCancellationErrors.Add(ex); }
            try { RetainConnectorWork(); }
            catch (Exception ex) { _closeCancellationErrors.Add(ex); }
            try { Connector?.InvalidateRequests(); }
            catch (Exception ex) { _closeCancellationErrors.Add(ex); }
            try { _playerOverlay?.CancelPendingInput(); }
            catch (Exception ex) { _closeCancellationErrors.Add(ex); }
            try { _activeDanmakuDialog?.Hide(); }
            catch (Exception ex) { _closeCancellationErrors.Add(ex); }
            await DisposeCoreAsync();
        }
        catch (Exception)
        {
            foreach (var cancellationError in _closeCancellationErrors)
            {
                try { logger.LogWarning(cancellationError, "Cancellation/invalidation failed while retaining the player owner."); }
#pragma warning disable RCS1075 // Reporting must not replace the primary cleanup failure published by the coordinator.
                catch (Exception) { } // A reporting callback cannot replace the primary cleanup failure.
#pragma warning restore RCS1075
            }
            throw;
        }
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    internal Task InitializeAsync(MediaSnapshot snapshot, CancellationToken cancellationToken = default)
    {
        if (IsPlaybackClosing) return Task.CompletedTask;
        if (snapshot.Type == BiliCopilot.UI.Models.Constants.BiliMediaType.Live)
        {
            CheckLiveRelease();
            BindLiveAccount(_liveAccountActive ? _liveAccount!.Value : CaptureLiveAccount());
        }
        // Cancel callbacks run once; a later Cancel no-op must not turn a failed transition into reuse.
        if (_playbackSession.SessionCancellationError is { } failure) return OwnWork(Task.FromException(failure));
        RetireSponsorBinding(RetirementReason.Replacement);
        ClearActiveCommandDanmakus();
        // A callback may reenter CloseAsync before Cancel reports its error. Reserve this real
        // synchronous cancellation scope in the existing drain set, so close cannot release early.
        var cancellation = BeginSynchronousCancellationScope();
        try
        {
            // On callback failure retain the exact old owner/source, without generation handoff.
#pragma warning disable VSTHRD103
            try { _playbackSession.CancelCurrentSession(); }
#pragma warning restore VSTHRD103
            catch (Exception ex)
            {
                if (_playbackSession.IsClosing) _closeCancellationErrors.Add(ex);
                try { RetainConnectorWork(); Connector?.InvalidateRequests(); }
                catch (Exception invalidationError) { logger.LogWarning(invalidationError, "Old media invalidation failed after cancellation failure; ownership retained."); }
                return OwnWork(Task.FromException(ex));
            }
            if (IsPlaybackClosing) return Task.CompletedTask;
            RetainConnectorWork();
            Connector?.InvalidateRequests();
            var request = _playbackSession.PrepareSession(cancellationToken,
                snapshot.Type == BiliCopilot.UI.Models.Constants.BiliMediaType.Live ? _liveAccount!.Value.Lifetime : default);
            if (snapshot.Type == BiliCopilot.UI.Models.Constants.BiliMediaType.Live) _liveMediaPending = true;
            var operation = OwnWork(InitializeCoreAsync(snapshot, request));
            if (snapshot.Type == BiliCopilot.UI.Models.Constants.BiliMediaType.Live) _liveInitialization = operation;
            return operation;
        }
        finally
        {
            CompleteSynchronousCancellationScope(cancellation);
        }
    }

    private async Task InitializeCoreAsync(MediaSnapshot snapshot, PlaybackSessionLease request)
    {
        if (snapshot.Type == BiliCopilot.UI.Models.Constants.BiliMediaType.Live) await Task.Yield();
        var entered = false;
        try
        {
            await _initializationGate.WaitAsync(request.CancellationToken);
            entered = true;
            request.CancellationToken.ThrowIfCancellationRequested();
            IsConnecting = true;
            RetireSponsorBinding(RetirementReason.Replacement);
            await DrainInputAndSponsorAsync(seal: true);
            await SuspendMpvDanmakuAsync();
            request.CancellationToken.ThrowIfCancellationRequested();
            _playbackSession.BeginSession(request);
            ResetQualityEnhancementBadge();
            OnPropertyChanged(nameof(MediaGeneration));
            await InitializeMediaAsync(snapshot);
            request.CancellationToken.ThrowIfCancellationRequested();
            BindSponsorPlayback();
            await RefreshSponsorApplicationMetadataAsync();
            if (!IsEmbedded) _independentInitializationCompleted = true;
        }
        // A close invalidates the connector requests and refuses new admissions before it cancels this
        // source: leaving while the media still loads is a cancellation as well, not a playback failure.
        catch (Exception ex) when (ex is OperationCanceledException
            ? request.CancellationToken.IsCancellationRequested || IsPlaybackClosing
            : ex is ObjectDisposedException && IsPlaybackClosing)
        {
            if (!IsEmbedded && !_independentInitializationCompleted) throw;
        }
        catch (Exception ex)
        {
            SafeFailureContext.TryWrite(FailureStage.PlaybackInitialize, ex, () => logger);
            if (!request.CancellationToken.IsCancellationRequested) ReportPlaybackFailure(ex);
            // The opening caller closes only after this owned operation releases its gate.
            if (!IsEmbedded && !_independentInitializationCompleted) throw;
        }
        finally
        {
            if (entered)
            {
                IsConnecting = false;
                _initializationGate.Release();
            }
            if (snapshot.Type == BiliCopilot.UI.Models.Constants.BiliMediaType.Live && _playbackSession.IsPreparedSession(request))
            {
                _liveMediaPending = false;
                NotifyLivePropertiesChanged();
            }
            // Requests carry tokens, never CTS owners; replacement/close disposal belongs to the coordinator.
        }
    }

    private void ReportPlaybackFailure(Exception ex)
    {
        if (HasOwnedLiveResources || IsLiveMedia)
            ex = new InvalidOperationException("Live playback is unavailable. Refresh to resolve a new stream.");
        logger.LogError(ex, "Playback transition failed.");
        ErrorTelemetryReporter.ReportPlaybackFailure("PlaybackTransitionFailed", "player-transition", ex);
        if (!IsPlaybackClosing)
        {
            ErrorMessage = ex.Message;
            CheckBlackBackgroundVisible();
        }
    }
}
