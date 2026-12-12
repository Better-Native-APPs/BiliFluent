namespace BiliCopilot.UI.Features.Playback;

internal readonly record struct PlaybackSessionLease(long Generation, CancellationToken CancellationToken);

/// <summary>Owns playback admission, cancellation and the terminal work barrier, without UI or native dependencies.</summary>
internal sealed class PlaybackSessionCoordinator
{
    private readonly object _gate = new();
    private readonly object _sessionGate = new();
    // Sources are released only by replacement or successful CloseAsync; failed close retains ownership.
#pragma warning disable CA2213
    private readonly CancellationTokenSource _lifetime = new();
    private CancellationTokenSource? _sessionCancellation;
#pragma warning restore CA2213
    private readonly CancellationToken _lifetimeToken;
    private readonly HashSet<Task> _ownedWork = [];
    private PlaybackSessionLease _preparedSession;
    private PlaybackSessionLease _activeSession;
    private long _nextGeneration;
    private bool _isClosing;
    private bool _isClosed;
    private Exception? _sessionCancellationError;
    private Task? _closeTask;

    public PlaybackSessionCoordinator() => _lifetimeToken = _lifetime.Token;

    public long CurrentGeneration { get { lock (_gate) return _activeSession.Generation; } }
    public CancellationToken CurrentToken { get { lock (_gate) return _activeSession.CancellationToken; } }
    public CancellationToken LifetimeToken => _lifetimeToken;
    public bool IsClosing { get { lock (_gate) return _isClosing; } }
    public bool IsClosed { get { lock (_gate) return _isClosed; } }
#pragma warning disable VSTHRD003 // This is the actual shared close task published by this owner, not foreign work.
    public Task? CloseTask { get { lock (_gate) return _closeTask; } }
#pragma warning restore VSTHRD003
    public Exception? SessionCancellationError { get { lock (_gate) return _sessionCancellationError; } }

    public bool IsCurrent(long generation)
    {
        lock (_gate)
            return !_isClosing && generation == _activeSession.Generation
                && !_activeSession.CancellationToken.IsCancellationRequested;
    }

    public bool CanPublish(long generation) => IsCurrent(generation);

    public PlaybackSessionLease BeginSession(CancellationToken cancellationToken = default, CancellationToken scopeToken = default)
    {
        // A replacement and its publication are one transition for immediate admissions.
        lock (_sessionGate) return BeginSession(PrepareSession(cancellationToken, scopeToken));
    }

    /// <summary>Reserves a request before the caller's initialization gate, without publishing its generation.</summary>
    public PlaybackSessionLease PrepareSession(CancellationToken cancellationToken = default, CancellationToken scopeToken = default)
    {
        lock (_sessionGate)
        {
            ThrowIfClosing();
            if (SessionCancellationError is { } failure) throw failure;
            CancelCurrentSession();
            lock (_gate)
            {
                ThrowIfClosingCore();
                var previous = _sessionCancellation;
                _sessionCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetimeToken, scopeToken);
                _preparedSession = new(checked(++_nextGeneration), _sessionCancellation.Token);
                previous?.Dispose();
                return _preparedSession;
            }
        }
    }

    /// <summary>Publishes a prepared request only after input/Sponsor retirement has completed.</summary>
    public PlaybackSessionLease BeginSession(PlaybackSessionLease request)
    {
        lock (_gate)
        {
            ThrowIfClosingCore();
            request.CancellationToken.ThrowIfCancellationRequested();
            if (request != _preparedSession || request.Generation < _activeSession.Generation)
                throw new OperationCanceledException(request.CancellationToken);
            return _activeSession = request;
        }
    }

    /// <summary>Changes an interactive video's identity without canceling its shared loading request.</summary>
    public long AdvanceGeneration(long expectedGeneration)
    {
        lock (_gate)
        {
            ThrowIfClosingCore();
            if (expectedGeneration != _activeSession.Generation || _activeSession.CancellationToken.IsCancellationRequested)
                throw new OperationCanceledException(_activeSession.CancellationToken);
            _activeSession = _activeSession with { Generation = checked(++_nextGeneration) };
            return _activeSession.Generation;
        }
    }

    public bool IsPreparedSession(PlaybackSessionLease request)
    {
        lock (_gate) return request.Generation == _preparedSession.Generation;
    }

    public void CancelCurrentSession()
    {
        lock (_sessionGate)
        {
            CancellationTokenSource? source;
            lock (_gate)
            {
                source = _sessionCancellation;
            }
            try { source?.Cancel(); }
            catch (ObjectDisposedException) { }
            catch (Exception error)
            {
                lock (_gate) _sessionCancellationError = error;
                throw;
            }
        }
    }

    public void CancelLifetime()
    {
        try { _lifetime.Cancel(); }
        catch (ObjectDisposedException) { }
    }

    // Track the real operation, not its observer: producers must never wait on their own close barrier.
    public void TrackWork(Task work)
    {
        ArgumentNullException.ThrowIfNull(work);
        lock (_gate) _ownedWork.Add(work);
    }

    public void CompleteWork(Task work)
    {
        lock (_gate) _ownedWork.Remove(work);
    }

    public Task OwnWork(Task work)
    {
        TrackWork(work);
        return JoinAsync();

        async Task JoinAsync()
        {
#pragma warning disable VSTHRD003
            try { await work; }
#pragma warning restore VSTHRD003
            finally { CompleteWork(work); }
        }
    }

    /// <summary>Joins all admitted operations, observing batch failures without propagating them, as the player did.</summary>
    public async Task DrainOwnedWorkAsync(Action<Exception>? observeFailure = null)
    {
        while (true)
        {
            Task[] work;
            lock (_gate)
            {
                if (_ownedWork.Count == 0) return;
                work = _ownedWork.ToArray();
            }
#pragma warning disable VSTHRD003
            try { await Task.WhenAll(work); }
#pragma warning restore VSTHRD003
            catch (Exception error) { observeFailure?.Invoke(error); }
            finally { lock (_gate) _ownedWork.RemoveWhere(task => task.IsCompleted); }
        }
    }

    /// <summary>Publishes one close task before invoking callbacks; only an explicit retry can replace a failed attempt.</summary>
    public Task CloseAsync(Func<Task> executeClose, bool retryFailed = true)
    {
        ArgumentNullException.ThrowIfNull(executeClose);
        TaskCompletionSource completion;
        lock (_gate)
        {
            if (_closeTask is not null && (!retryFailed || !_closeTask.IsFaulted)) return _closeTask;
            completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _closeTask = completion.Task;
            _isClosing = true;
        }
        _ = CompleteCloseAsync();
        return completion.Task;

        async Task CompleteCloseAsync()
        {
            try
            {
                await executeClose();
                lock (_sessionGate)
                {
                    _sessionCancellation?.Dispose();
                    _lifetime.Dispose();
                    lock (_gate) _isClosed = true;
                }
                completion.TrySetResult();
            }
            catch (Exception error) { completion.TrySetException(error); }
        }
    }

    private void ThrowIfClosing()
    {
        lock (_gate) ThrowIfClosingCore();
    }

    private void ThrowIfClosingCore()
    {
        if (_isClosing) throw new OperationCanceledException(_lifetimeToken);
    }
}
