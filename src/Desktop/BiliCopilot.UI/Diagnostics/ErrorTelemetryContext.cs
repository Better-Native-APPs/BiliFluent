// Copyright (c) Bili Copilot. All rights reserved.

using System.Globalization;
using System.Text.RegularExpressions;

namespace BiliCopilot.UI.Diagnostics;

/// <summary>
/// Decision outcome for the first-run telemetry consent gate.
/// </summary>
internal readonly record struct TelemetryConsentDecision(bool ShouldPrompt, bool IsReportingEnabled);

/// <summary>
/// Thread-safe, lightweight in-memory collector of strictly non-PII technical runtime context
/// for opt-in crash and playback failure diagnostics.
/// </summary>
internal static partial class ErrorTelemetryContext
{
    internal const int MaxTrailSteps = 5;

    private static readonly Lock SyncRoot = new();
    private static readonly DateTimeOffset ProcessStartedUtc = DateTimeOffset.UtcNow;
    private static readonly string[] TrailRing = new string[MaxTrailSteps];

    private static int _trailHead;
    private static int _trailCount;
    private static string? _currentPage;
    private static string? _displayMetrics;
    private static string? _hardwareSummary;
    private static ActivePlaybackSnapshot? _activePlayback;

    [GeneratedRegex(@"^(BV[0-9A-Za-z]{10}|av\d+|ep\d+|ss\d+|live:\d+)$", RegexOptions.CultureInvariant)]
    private static partial Regex PublicMediaIdRegex();

    [GeneratedRegex(@"^[A-Za-z0-9:._-]{1,40}$", RegexOptions.CultureInvariant)]
    private static partial Regex SafeTokenRegex();

    [GeneratedRegex(@"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}")]
    private static partial Regex GuidRegex();

    private sealed record ActivePlaybackSnapshot(
        string? MediaKind,
        string? PublicMediaId,
        string? Quality,
        string? Hwdec,
        string? Vo,
        string? Profile,
        string? DanmakuEngine,
        bool? RelayOn);

    /// <summary>
    /// Evaluates first-run consent state. Before the user explicitly confirms, reporting MUST remain disabled.
    /// </summary>
    internal static TelemetryConsentDecision EvaluateConsent(bool keyExists, bool? storedValue)
        => keyExists
            ? new TelemetryConsentDecision(ShouldPrompt: false, IsReportingEnabled: storedValue == true)
            : new TelemetryConsentDecision(ShouldPrompt: true, IsReportingEnabled: false);

    /// <summary>
    /// Validates a public Bilibili media identifier against the strict allowlist regex.
    /// Returns <c>null</c> for any arbitrary string, title, URL, or non-matching text.
    /// </summary>
    internal static string? ValidatePublicMediaId(string? candidate)
    {
        if (string.IsNullOrWhiteSpace(candidate))
        {
            return null;
        }

        var trimmed = candidate.Trim();
        return PublicMediaIdRegex().IsMatch(trimmed) ? trimmed : null;
    }

    internal static void RecordPage(string? pageTypeName)
    {
        var token = NormalizeToken(pageTypeName, 40);
        if (token is null)
        {
            return;
        }

        lock (SyncRoot)
        {
            _currentPage = token;
            AppendTrailLocked($"page:{token}");
        }
    }

    internal static void RecordAction(string? actionTag)
    {
        var token = NormalizeToken(actionTag, 32);
        if (token is null)
        {
            return;
        }

        lock (SyncRoot)
        {
            AppendTrailLocked(token);
        }
    }

    internal static void RecordDisplayMetrics(int dpiPercent, int refreshHz, int width, int height)
    {
        var safeDpi = Math.Clamp(dpiPercent, 50, 600);
        var safeHz = refreshHz > 0 ? Math.Clamp(refreshHz, 24, 480) : 0;
        var safeW = width > 0 ? Math.Clamp(width, 320, 16384) : 0;
        var safeH = height > 0 ? Math.Clamp(height, 240, 16384) : 0;

        string formatted;
        if (safeHz > 0 && safeW > 0 && safeH > 0)
        {
            formatted = string.Create(CultureInfo.InvariantCulture, $"{safeDpi}%@{safeHz}Hz {safeW}x{safeH}");
        }
        else if (safeHz > 0)
        {
            formatted = string.Create(CultureInfo.InvariantCulture, $"{safeDpi}%@{safeHz}Hz");
        }
        else if (safeW > 0 && safeH > 0)
        {
            formatted = string.Create(CultureInfo.InvariantCulture, $"{safeDpi}% {safeW}x{safeH}");
        }
        else
        {
            formatted = string.Create(CultureInfo.InvariantCulture, $"{safeDpi}%");
        }

        lock (SyncRoot)
        {
            _displayMetrics = formatted;
        }
    }

    internal static void RecordHardwareSummary(string? gpuSummary, int dedicatedMb)
    {
        var scrubbed = ErrorTelemetrySanitizer.ScrubText(gpuSummary, 64);
        if (!string.IsNullOrEmpty(scrubbed))
        {
            scrubbed = GuidRegex().Replace(scrubbed, string.Empty);
            scrubbed = scrubbed.Replace(';', ' ').Replace('\r', ' ').Replace('\n', ' ').Trim();
            if (scrubbed.Length > 48)
            {
                scrubbed = scrubbed[..48].TrimEnd();
            }
        }

        var safeMb = Math.Max(0, dedicatedMb);
        string? formatted = (string.IsNullOrEmpty(scrubbed), safeMb > 0) switch
        {
            (false, true) => string.Create(CultureInfo.InvariantCulture, $"{scrubbed} ({safeMb}MB)"),
            (false, false) => scrubbed,
            (true, true) => string.Create(CultureInfo.InvariantCulture, $"vram:{safeMb}MB"),
            _ => null,
        };

        if (formatted is null)
        {
            return;
        }

        lock (SyncRoot)
        {
            _hardwareSummary = formatted;
        }
    }

    internal static void RecordActivePlayback(
        string? mediaKind,
        string? publicMediaId,
        string? quality,
        string? hwdec,
        string? vo,
        string? profile,
        string? danmakuEngine,
        bool? relayOn)
    {
        var normalizedKind = mediaKind?.Trim().ToLowerInvariant() switch
        {
            "video" => "video",
            "pgc" => "pgc",
            "live" => "live",
            _ => null,
        };

        var validatedId = ValidatePublicMediaId(publicMediaId);
        var snapshot = new ActivePlaybackSnapshot(
            MediaKind: normalizedKind,
            PublicMediaId: validatedId,
            Quality: NormalizeToken(quality, 16),
            Hwdec: NormalizeToken(hwdec?.ToLowerInvariant(), 20),
            Vo: NormalizeToken(vo?.ToLowerInvariant(), 20),
            Profile: NormalizeToken(profile?.ToLowerInvariant(), 20),
            DanmakuEngine: NormalizeToken(danmakuEngine?.ToLowerInvariant(), 16),
            RelayOn: relayOn);

        lock (SyncRoot)
        {
            _activePlayback = snapshot;
        }
    }

    internal static void ClearActivePlayback()
    {
        lock (SyncRoot)
        {
            _activePlayback = null;
        }
    }

    internal static bool IsPlayerCrashContext()
    {
        lock (SyncRoot)
        {
            return _activePlayback is not null
                || (_currentPage is not null && _currentPage.Contains("Player", StringComparison.OrdinalIgnoreCase));
        }
    }

    internal static string BuildContextSnapshot(string? source, bool includeActiveMediaId, string? extraContext = null)
    {
        string? currentPage;
        string? display;
        string? gpu;
        ActivePlaybackSnapshot? playback;
        string? trail;

        lock (SyncRoot)
        {
            currentPage = _currentPage;
            display = _displayMetrics;
            gpu = _hardwareSummary;
            playback = _activePlayback;
            trail = BuildTrailLocked();
        }

        var parts = new List<string>(14);

        var cleanSource = SanitizeInlineValue(source, 80);
        if (!string.IsNullOrEmpty(cleanSource))
        {
            parts.Add($"source={cleanSource}");
        }

        parts.Add($"uptime={FormatUptime(DateTimeOffset.UtcNow - ProcessStartedUtc)}");

        if (!string.IsNullOrEmpty(currentPage))
        {
            parts.Add($"page={currentPage}");
        }

        if (!string.IsNullOrEmpty(display))
        {
            parts.Add($"display={display}");
        }

        if (!string.IsNullOrEmpty(gpu))
        {
            parts.Add($"gpu={gpu}");
        }

        var mem = FormatMemorySummary();
        if (!string.IsNullOrEmpty(mem))
        {
            parts.Add($"mem={mem}");
        }

        if (!string.IsNullOrEmpty(trail))
        {
            parts.Add($"trail={trail}");
        }

        if (playback is not null)
        {
            if (!string.IsNullOrEmpty(playback.MediaKind))
            {
                parts.Add($"kind={playback.MediaKind}");
            }

            if (includeActiveMediaId && !string.IsNullOrEmpty(playback.PublicMediaId))
            {
                parts.Add($"media={playback.PublicMediaId}");
            }

            if (!string.IsNullOrEmpty(playback.Quality))
            {
                parts.Add($"qn={playback.Quality}");
            }

            if (!string.IsNullOrEmpty(playback.Hwdec))
            {
                parts.Add($"hwdec={playback.Hwdec}");
            }

            if (!string.IsNullOrEmpty(playback.Vo))
            {
                parts.Add($"vo={playback.Vo}");
            }

            if (!string.IsNullOrEmpty(playback.Profile))
            {
                parts.Add($"profile={playback.Profile}");
            }

            if (!string.IsNullOrEmpty(playback.DanmakuEngine))
            {
                parts.Add($"danmaku={playback.DanmakuEngine}");
            }

            if (playback.RelayOn.HasValue)
            {
                parts.Add(playback.RelayOn.Value ? "relay=on" : "relay=off");
            }
        }

        var cleanExtra = SanitizeInlineValue(extraContext, 200);
        if (!string.IsNullOrEmpty(cleanExtra))
        {
            parts.Add($"detail={cleanExtra}");
        }

        var combined = string.Join("; ", parts);
        return ErrorTelemetrySanitizer.ScrubText(combined, ErrorTelemetrySanitizer.MaxContextLength);
    }

    internal static void ResetForTesting()
    {
        lock (SyncRoot)
        {
            Array.Clear(TrailRing);
            _trailHead = 0;
            _trailCount = 0;
            _currentPage = null;
            _displayMetrics = null;
            _hardwareSummary = null;
            _activePlayback = null;
        }
    }

    private static void AppendTrailLocked(string entry)
    {
        if (_trailCount > 0)
        {
            var lastIndex = (_trailHead - 1 + MaxTrailSteps) % MaxTrailSteps;
            if (string.Equals(TrailRing[lastIndex], entry, StringComparison.Ordinal))
            {
                return;
            }
        }

        TrailRing[_trailHead] = entry;
        _trailHead = (_trailHead + 1) % MaxTrailSteps;
        if (_trailCount < MaxTrailSteps)
        {
            _trailCount++;
        }
    }

    private static string? BuildTrailLocked()
    {
        if (_trailCount == 0)
        {
            return null;
        }

        var start = (_trailHead - _trailCount + MaxTrailSteps) % MaxTrailSteps;
        var sb = new StringBuilder();
        for (var i = 0; i < _trailCount; i++)
        {
            if (i > 0)
            {
                sb.Append('>');
            }

            sb.Append(TrailRing[(start + i) % MaxTrailSteps]);
        }

        return sb.ToString();
    }

    private static string? NormalizeToken(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        if (trimmed.Length > maxLength)
        {
            trimmed = trimmed[..maxLength];
        }

        return SafeTokenRegex().IsMatch(trimmed) ? trimmed : null;
    }

    private static string SanitizeInlineValue(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var scrubbed = ErrorTelemetrySanitizer.ScrubText(value, maxLength);
        return scrubbed.Replace('\r', ' ').Replace('\n', ' ').Trim();
    }

    private static string FormatUptime(TimeSpan uptime)
    {
        if (uptime < TimeSpan.Zero)
        {
            uptime = TimeSpan.Zero;
        }

        if (uptime.TotalHours >= 1)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{(int)uptime.TotalHours}h{uptime.Minutes:D2}m");
        }

        if (uptime.TotalMinutes >= 1)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{uptime.Minutes}m{uptime.Seconds:D2}s");
        }

        return string.Create(CultureInfo.InvariantCulture, $"{uptime.Seconds}s");
    }

    private static string FormatMemorySummary()
    {
        try
        {
            var wsMb = Environment.WorkingSet / (1024L * 1024L);
            var gcMb = GC.GetTotalMemory(forceFullCollection: false) / (1024L * 1024L);
            return string.Create(CultureInfo.InvariantCulture, $"ws:{wsMb}MB/gc:{gcMb}MB");
        }
        catch
        {
            return string.Empty;
        }
    }
}
