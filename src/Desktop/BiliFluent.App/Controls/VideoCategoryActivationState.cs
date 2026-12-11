// Copyright (c) Bili Copilot. All rights reserved.

namespace BiliCopilot.UI.Controls;

/// <summary>
/// Coalesced action returned for high-frequency viewport or layout notifications.
/// </summary>
internal enum ViewportNotificationAction
{
    None,
    QueueActivationCheck,
    QueueSamplePass,
}

/// <summary>
/// Pure activation-cache and viewport-coalescing state machine for <see cref="VideoCategorySource"/>.
/// Decouples steady scroll/layout churn from repeated visual-tree activation walks.
/// </summary>
internal struct VideoCategoryActivationState
{
    private bool _loaded;
    private bool _hasPage;
    private bool _treeCacheValid;
    private bool _treeActive;
    private bool _activationCheckQueued;

    public readonly bool IsTreeCacheValid => _treeCacheValid;

    public readonly bool CachedTreeActive => _treeActive;

    public readonly bool IsActivationCheckQueued => _activationCheckQueued;

    public void OnLoaded(bool hasPage)
    {
        _loaded = true;
        _hasPage = hasPage;
        _treeCacheValid = false;
        _treeActive = false;
        _activationCheckQueued = false;
    }

    public void OnUnloaded()
    {
        _loaded = false;
        _hasPage = false;
        _treeCacheValid = false;
        _treeActive = false;
        _activationCheckQueued = false;
    }

    public void RecordTreeEvaluation(bool isActive, bool canCache)
    {
        if (!_loaded || !_hasPage || !canCache)
        {
            _treeCacheValid = false;
            _treeActive = false;
            return;
        }

        _treeCacheValid = true;
        _treeActive = isActive;
    }

    /// <summary>
    /// Invalidates cached visual-tree state after an ancestor Visibility/Opacity change and
    /// coalesces activation re-evaluation into a single queued check per dispatcher tick.
    /// </summary>
    public bool InvalidateTreeForCoalescedCheck()
    {
        _treeCacheValid = false;
        if (!_loaded || !_hasPage || _activationCheckQueued)
        {
            return false;
        }

        _activationCheckQueued = true;
        return true;
    }

    /// <summary>
    /// Invalidates cached visual-tree state for an immediate synchronous check
    /// (such as frame ActivationChanged or XamlRoot host-visibility change).
    /// </summary>
    public void InvalidateTreeImmediate()
    {
        _treeCacheValid = false;
        _activationCheckQueued = false;
    }

    /// <summary>
    /// Clears the queued-check flag when a coalesced or synchronous activation check executes.
    /// </summary>
    public void ConsumeQueuedActivationCheck()
        => _activationCheckQueued = false;

    /// <summary>
    /// Fast-path check for steady-state viewport/layout notifications.
    /// Returns <see langword="true"/> when the caller can act without querying WinRT page-activation state.
    /// During steady scrolling inside an active, verified host with no pending sample, sets <paramref name="action"/> to <see cref="ViewportNotificationAction.None"/>.
    /// </summary>
    public readonly bool TryHandleVerifiedViewport(bool hasPendingSample, out ViewportNotificationAction action)
    {
        if (!_loaded || !_hasPage)
        {
            action = ViewportNotificationAction.None;
            return true;
        }

        if (_treeCacheValid)
        {
            action = hasPendingSample
                ? ViewportNotificationAction.QueueSamplePass
                : ViewportNotificationAction.None;
            return true;
        }

        action = ViewportNotificationAction.None;
        return false;
    }

    /// <summary>
    /// Slow-path decision called only when <see cref="TryHandleVerifiedViewport"/> returns <see langword="false"/>
    /// (the visual-tree cache is not yet valid).
    /// </summary>
    public ViewportNotificationAction OnUnverifiedViewportOrLayoutChanged(bool pageIsActive, bool wasActive)
    {
        if (!_loaded || !_hasPage)
        {
            return ViewportNotificationAction.None;
        }

        if (!pageIsActive && !wasActive)
        {
            return ViewportNotificationAction.None;
        }

        if (_activationCheckQueued)
        {
            return ViewportNotificationAction.None;
        }

        _activationCheckQueued = true;
        return ViewportNotificationAction.QueueActivationCheck;
    }
}
