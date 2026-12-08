// Copyright (c) BiliFluent. All rights reserved.

namespace BiliCopilot.UI.Services.Notifications;

internal readonly record struct VideoMomentCandidate(
    string Id,
    string Title,
    string Publisher,
    string? CoverUri,
    string? AvatarUri,
    string PageType,
    string Arguments);

internal readonly record struct VideoMomentSelectionResult(
    IReadOnlyList<VideoMomentCandidate> ToNotify,
    IReadOnlyList<string> NextSeenIds,
    bool IsColdSeed);

internal readonly record struct BackgroundRunContext(
    bool IsNotificationEnabled,
    bool IsVideoMomentNotificationEnabled,
    bool IsBackgroundNotificationEnabled,
    bool PauseOnBatterySaver,
    bool IsForegroundRunning,
    bool IsSignedIn,
    bool IsEnergySaverOn,
    bool IsBackgroundWorkCostHigh);

internal readonly record struct BackgroundRunDecision(bool ShouldRun, string Reason);

internal enum NotificationSystemHealth
{
    DisabledByApp,
    ForegroundOnly,
    DeniedBySystemNotifications,
    DeniedBySystemBackground,
    PausedByBatterySaver,
    ReadySystemManaged,
    ReadyAlwaysAllowed,
    StatusUnknown,
}

internal readonly record struct NotificationSystemPolicyInput(
    bool IsNotificationEnabled,
    bool IsVideoMomentNotificationEnabled,
    bool IsBackgroundNotificationEnabled,
    bool PauseOnBatterySaver,
    int IntervalMinutes,
    bool IsWindowsNotificationsAllowed,
    bool IsWindowsBackgroundKnown,
    bool IsWindowsBackgroundDenied,
    bool IsWindowsBackgroundAlwaysAllowed,
    bool IsEnergySaverOn);

/// <summary>
/// Pure policy for video-moment notification deduplication, interval normalization, and background system cooperation.
/// </summary>
internal static class VideoMomentNotificationPolicy
{
    public const int DefaultIntervalMinutes = 60;
    public const int MinimumWindowsIntervalMinutes = 15;
    public const int MaxNotificationsPerRun = 3;
    public const int MaxRetainedMomentIds = 20;

    public static readonly int[] AllowedIntervalMinutes = [30, 60, 120, 240];

    public static int NormalizeIntervalMinutes(int minutes)
    {
        if (minutes <= 0)
        {
            return DefaultIntervalMinutes;
        }

        var best = DefaultIntervalMinutes;
        var bestDistance = int.MaxValue;
        foreach (var allowed in AllowedIntervalMinutes)
        {
            var distance = Math.Abs(allowed - minutes);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = allowed;
            }
        }

        return Math.Max(MinimumWindowsIntervalMinutes, best);
    }

    public static int GetIntervalIndex(int minutes)
    {
        var normalized = NormalizeIntervalMinutes(minutes);
        var index = Array.IndexOf(AllowedIntervalMinutes, normalized);
        return index >= 0 ? index : 1;
    }

    public static int GetIntervalByIndex(int index)
        => index >= 0 && index < AllowedIntervalMinutes.Length
            ? AllowedIntervalMinutes[index]
            : DefaultIntervalMinutes;

    public static IReadOnlyList<string> ParseSeenMomentIds(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return Array.Empty<string>();
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<string>();
        foreach (var part in raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (seen.Add(part))
            {
                result.Add(part);
                if (result.Count >= MaxRetainedMomentIds)
                {
                    break;
                }
            }
        }

        return result;
    }

    public static string FormatSeenMomentIds(IReadOnlyList<string> ids)
    {
        if (ids is null || ids.Count == 0)
        {
            return string.Empty;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var retained = new List<string>(Math.Min(ids.Count, MaxRetainedMomentIds));
        foreach (var id in ids)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                continue;
            }

            var trimmed = id.Trim();
            if (seen.Add(trimmed))
            {
                retained.Add(trimmed);
                if (retained.Count >= MaxRetainedMomentIds)
                {
                    break;
                }
            }
        }

        return string.Join(',', retained);
    }

    public static VideoMomentSelectionResult SelectNotifications(
        IReadOnlyList<VideoMomentCandidate> latest,
        IReadOnlyList<string> seenIds)
    {
        if (latest is null || latest.Count == 0)
        {
            return new VideoMomentSelectionResult(Array.Empty<VideoMomentCandidate>(), seenIds ?? Array.Empty<string>(), false);
        }

        var existing = seenIds ?? Array.Empty<string>();
        var nextSeen = MergeSeenIds(latest, existing);

        // Cold-seed on first run or fresh login so historical items never spam notifications.
        if (existing.Count == 0)
        {
            return new VideoMomentSelectionResult(Array.Empty<VideoMomentCandidate>(), nextSeen, true);
        }

        var seenSet = new HashSet<string>(existing, StringComparer.Ordinal);
        var toNotify = new List<VideoMomentCandidate>(MaxNotificationsPerRun);
        var emittedIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in latest)
        {
            if (string.IsNullOrWhiteSpace(item.Id))
            {
                continue;
            }

            if (seenSet.Contains(item.Id) || !emittedIds.Add(item.Id))
            {
                continue;
            }

            toNotify.Add(item);
            if (toNotify.Count >= MaxNotificationsPerRun)
            {
                break;
            }
        }

        return new VideoMomentSelectionResult(toNotify, nextSeen, false);
    }

    public static BackgroundRunDecision EvaluateBackgroundRun(BackgroundRunContext context)
    {
        if (!context.IsNotificationEnabled)
        {
            return new BackgroundRunDecision(false, "master-disabled");
        }

        if (!context.IsVideoMomentNotificationEnabled)
        {
            return new BackgroundRunDecision(false, "video-disabled");
        }

        if (!context.IsBackgroundNotificationEnabled)
        {
            return new BackgroundRunDecision(false, "background-disabled");
        }

        if (context.IsForegroundRunning)
        {
            return new BackgroundRunDecision(false, "foreground-running");
        }

        if (!context.IsSignedIn)
        {
            return new BackgroundRunDecision(false, "signed-out");
        }

        if (context.PauseOnBatterySaver && context.IsEnergySaverOn)
        {
            return new BackgroundRunDecision(false, "battery-saver");
        }

        if (context.PauseOnBatterySaver && context.IsBackgroundWorkCostHigh)
        {
            return new BackgroundRunDecision(false, "high-work-cost");
        }

        return new BackgroundRunDecision(true, "ok");
    }

    public static NotificationSystemHealth EvaluateSystemHealth(NotificationSystemPolicyInput input)
    {
        if (!input.IsNotificationEnabled || !input.IsVideoMomentNotificationEnabled)
        {
            return NotificationSystemHealth.DisabledByApp;
        }

        if (!input.IsWindowsNotificationsAllowed)
        {
            return NotificationSystemHealth.DeniedBySystemNotifications;
        }

        if (!input.IsBackgroundNotificationEnabled)
        {
            return NotificationSystemHealth.ForegroundOnly;
        }

        if (!input.IsWindowsBackgroundKnown)
        {
            return NotificationSystemHealth.StatusUnknown;
        }

        if (input.IsWindowsBackgroundDenied)
        {
            return NotificationSystemHealth.DeniedBySystemBackground;
        }

        if (input.PauseOnBatterySaver && input.IsEnergySaverOn)
        {
            return NotificationSystemHealth.PausedByBatterySaver;
        }

        return input.IsWindowsBackgroundAlwaysAllowed
            ? NotificationSystemHealth.ReadyAlwaysAllowed
            : NotificationSystemHealth.ReadySystemManaged;
    }

    private static IReadOnlyList<string> MergeSeenIds(
        IReadOnlyList<VideoMomentCandidate> latest,
        IReadOnlyList<string> existing)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var merged = new List<string>(MaxRetainedMomentIds);

        foreach (var item in latest)
        {
            if (string.IsNullOrWhiteSpace(item.Id))
            {
                continue;
            }

            if (seen.Add(item.Id))
            {
                merged.Add(item.Id);
                if (merged.Count >= MaxRetainedMomentIds)
                {
                    return merged;
                }
            }
        }

        foreach (var id in existing)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                continue;
            }

            if (seen.Add(id))
            {
                merged.Add(id);
                if (merged.Count >= MaxRetainedMomentIds)
                {
                    return merged;
                }
            }
        }

        return merged;
    }
}
