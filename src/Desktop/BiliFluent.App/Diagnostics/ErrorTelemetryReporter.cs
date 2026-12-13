// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.Models.Constants;
using BiliCopilot.UI.Toolkits;
using Microsoft.Windows.Storage;
using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace BiliCopilot.UI.Diagnostics;

/// <summary>
/// Strictly opt-in, privacy-preserving error reporter with local deduplication and session rate capping.
/// Sends zero bytes unless <see cref="SettingNames.IsErrorTelemetryEnabled"/> is explicitly written and enabled by the user.
/// </summary>
internal static class ErrorTelemetryReporter
{
    internal const string IntakeEndpoint = "https://bilifluent-telemetry.bilifluent.workers.dev/v1/report";
    internal const int MaxReportsPerSession = 5;

    private const string SettingsContainerName = "v1";
    private static readonly ConcurrentDictionary<string, byte> ReportedFingerprints = new(StringComparer.Ordinal);
    private static readonly Lazy<HttpClient> SharedHttpClient = new(() =>
    {
        var handler = new SocketsHttpHandler
        {
            UseCookies = false,
            AllowAutoRedirect = false,
            ConnectTimeout = TimeSpan.FromSeconds(4),
        };
        return new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(6),
        };
    });

    private static int _sentCount;

    internal static TelemetryConsentDecision GetConsentDecision()
    {
        var (keyExists, storedValue) = ReadPersistedConsent();
        return ErrorTelemetryContext.EvaluateConsent(keyExists, storedValue);
    }

    internal static bool NeedsFirstRunConsent()
        => GetConsentDecision().ShouldPrompt;

    internal static bool IsEnabled()
        => GetConsentDecision().IsReportingEnabled;

    internal static void RecordConsentChoice(bool enabled)
    {
        SettingsToolkit.WriteLocalSetting(SettingNames.IsErrorTelemetryEnabled, enabled);
    }

    internal static (string AppVersion, string BuildChannel, string OsVersion, string Arch) GetEnvironmentDescriptor()
    {
        var appVersion = "2.2612.2.0";
        var buildChannel = "release";
        try
        {
            var v = Package.Current.Id.Version;
            appVersion = string.Create(CultureInfo.InvariantCulture, $"{v.Major}.{v.Minor}.{v.Build}.{v.Revision}");
#if DEBUG
            buildChannel = "debug";
#else
            buildChannel = v.Revision > 0 ? "prerelease" : "release";
#endif
        }
        catch
        {
#if DEBUG
            buildChannel = "debug";
#endif
        }

        var osVersion = $"Windows {Environment.OSVersion.Version}";
        var arch = RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant();
        return (appVersion, buildChannel, osVersion, arch);
    }

    internal static string GetSamplePayloadJson()
    {
        var (appVersion, buildChannel, osVersion, arch) = GetEnvironmentDescriptor();
        return ErrorTelemetrySanitizer.CreateSamplePayloadJson(appVersion, buildChannel, osVersion, arch);
    }

    /// <summary>
    /// Evaluates local opt-in, session cap, and per-fingerprint deduplication gates.
    /// Returns the sanitized payload JSON if approved, or <c>null</c> if suppressed.
    /// </summary>
    internal static string? TryPreparePayload(
        string category,
        Exception exception,
        string? context,
        Func<bool> isEnabledProvider,
        ConcurrentDictionary<string, byte> seenFingerprints,
        ref int sentCounter,
        int maxPerSession = MaxReportsPerSession,
        string? extraDetail = null)
    {
        if (exception is null || !isEnabledProvider())
        {
            return null;
        }

        var includeActiveMediaId = ShouldIncludeActiveMediaId(category);
        var enrichedContext = ErrorTelemetryContext.BuildContextSnapshot(context, includeActiveMediaId, extraDetail);
        var (appVersion, buildChannel, osVersion, arch) = GetEnvironmentDescriptor();
        var report = ErrorTelemetrySanitizer.CreateReport(exception, category, appVersion, buildChannel, osVersion, arch, enrichedContext);

        if (!seenFingerprints.TryAdd(report.Fingerprint, 0))
        {
            return null;
        }

        var nextCount = Interlocked.Increment(ref sentCounter);
        if (nextCount > maxPerSession)
        {
            return null;
        }

        return ErrorTelemetrySanitizer.BuildPayloadJson(report);
    }

    /// <summary>
    /// Fire-and-forget sanitized error submission. Never throws or blocks the UI thread.
    /// </summary>
    internal static void TryReportException(string category, Exception? exception, string? context = null)
    {
        if (exception is null || exception is OperationCanceledException)
        {
            return;
        }

        try
        {
            var payloadJson = TryPreparePayload(category, exception, context, IsEnabled, ReportedFingerprints, ref _sentCount);
            if (string.IsNullOrEmpty(payloadJson))
            {
                return;
            }

            var (appVersion, _, _, _) = GetEnvironmentDescriptor();
            _ = Task.Run(() => SendPayloadAsync(payloadJson, appVersion, CancellationToken.None));
        }
        catch
        {
            // Telemetry must never disrupt application flow or trigger secondary exceptions.
        }
    }

    /// <summary>
    /// Bounded asynchronous submission for short-lived background tasks so enabled reports can flush before exit.
    /// Returns immediately with zero allocations when telemetry is disabled.
    /// </summary>
    internal static Task TryReportExceptionAsync(
        string category,
        Exception? exception,
        string? context = null,
        CancellationToken cancellationToken = default)
    {
        if (exception is null || exception is OperationCanceledException || !IsEnabled())
        {
            return Task.CompletedTask;
        }

        try
        {
            var payloadJson = TryPreparePayload(category, exception, context, static () => true, ReportedFingerprints, ref _sentCount);
            if (string.IsNullOrEmpty(payloadJson))
            {
                return Task.CompletedTask;
            }

            var (appVersion, _, _, _) = GetEnvironmentDescriptor();
            return SendBoundedAsync(payloadJson, appVersion, cancellationToken);
        }
        catch
        {
            return Task.CompletedTask;
        }
    }

    /// <summary>
    /// Reports a genuine terminal playback failure under <c>playback-fatal</c>.
    /// Ignores user cancellations and transient offline/network errors.
    /// </summary>
    internal static void ReportPlaybackFailure(string failureCode, string? technicalDetail = null, Exception? exception = null)
    {
        if (exception is not null && IsIgnoredPlaybackException(exception))
        {
            return;
        }

        try
        {
            if (!IsEnabled())
            {
                return;
            }

            var effectiveCode = string.IsNullOrWhiteSpace(failureCode) ? "playback-fatal" : failureCode.Trim();
            var effectiveException = exception ?? new InvalidOperationException(effectiveCode);
            var payloadJson = TryPreparePayload(
                "playback-fatal",
                effectiveException,
                effectiveCode,
                static () => true,
                ReportedFingerprints,
                ref _sentCount,
                extraDetail: technicalDetail);
            if (string.IsNullOrEmpty(payloadJson))
            {
                return;
            }

            var (appVersion, _, _, _) = GetEnvironmentDescriptor();
            _ = Task.Run(() => SendPayloadAsync(payloadJson, appVersion, CancellationToken.None));
        }
        catch
        {
            // Telemetry must never disrupt playback or error presentation.
        }
    }

    private static bool ShouldIncludeActiveMediaId(string category)
    {
        if (string.Equals(category, "playback-fatal", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (string.Equals(category, "background-task", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return ErrorTelemetryContext.IsPlayerCrashContext();
    }

    private static readonly int[] ExpectedPlaybackBusinessCodes =
    [
        -101,     // Account not logged in
        -403,     // Access forbidden (e.g. region/VIP/paid restriction)
        -404,     // Video or resource not found
        -412,     // Rate-limited / risk control
        -10403,   // Area or copyright restriction
        62002,    // Video unavailable / invisible
        62004,    // Video under review
        62012,    // Private video (author only)
        19002003, // Live room does not exist
    ];

    internal static bool IsIgnoredPlaybackException(Exception exception)
    {
        var current = exception;
        var depth = 0;
        var sawKernelException = false;
        while (current is not null && depth < 4)
        {
            if (current is OperationCanceledException or HttpRequestException or SocketException or TimeoutException)
            {
                return true;
            }

            if (string.Equals(current.GetType().FullName, "Richasy.BiliKernel.KernelException", StringComparison.Ordinal))
            {
                sawKernelException = true;
            }

            if (sawKernelException && TryExtractBilibiliErrorCode(current.Message, out var code)
                && Array.IndexOf(ExpectedPlaybackBusinessCodes, code) >= 0)
            {
                return true;
            }

            current = current.InnerException;
            depth++;
        }

        return false;
    }

    internal static bool TryExtractBilibiliErrorCode(string? message, out int code)
    {
        code = 0;
        if (string.IsNullOrWhiteSpace(message))
        {
            return false;
        }

        const string token = "\"code\"";
        var idx = message.IndexOf(token, StringComparison.OrdinalIgnoreCase);
        if (idx < 0)
        {
            return false;
        }

        idx += token.Length;
        while (idx < message.Length && (message[idx] == ' ' || message[idx] == ':' || message[idx] == '\t'))
        {
            idx++;
        }

        if (idx >= message.Length)
        {
            return false;
        }

        var start = idx;
        if (message[idx] == '-')
        {
            idx++;
        }

        var digitsStart = idx;
        while (idx < message.Length && char.IsAsciiDigit(message[idx]))
        {
            idx++;
        }

        if (idx == digitsStart)
        {
            return false;
        }

        return int.TryParse(message.AsSpan(start, idx - start), NumberStyles.Integer, CultureInfo.InvariantCulture, out code);
    }

    private static (bool KeyExists, bool? StoredValue) ReadPersistedConsent()
    {
        try
        {
            if (GlobalDependencies.Services is not null)
            {
                if (!SettingsToolkit.IsSettingKeyExist(SettingNames.IsErrorTelemetryEnabled))
                {
                    return (false, null);
                }

                var value = SettingsToolkit.ReadLocalSetting(SettingNames.IsErrorTelemetryEnabled, false);
                return (true, value);
            }
        }
        catch
        {
            // Fall through to direct packaged LocalSettings access (e.g. headless background task process).
        }

        try
        {
            var container = ApplicationData.GetDefault().LocalSettings.CreateContainer(
                SettingsContainerName,
                ApplicationDataCreateDisposition.Always);
            var key = SettingNames.IsErrorTelemetryEnabled.ToString();
            if (container.Values.TryGetValue(key, out var raw))
            {
                return raw switch
                {
                    bool b => (true, b),
                    string s when bool.TryParse(s, out var parsed) => (true, parsed),
                    _ => (true, false),
                };
            }

            return (false, null);
        }
        catch
        {
            return (false, null);
        }
    }

    private static async Task SendBoundedAsync(string payloadJson, string appVersion, CancellationToken cancellationToken)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(TimeSpan.FromSeconds(3));
            await SendPayloadAsync(payloadJson, appVersion, cts.Token).ConfigureAwait(false);
        }
        catch
        {
            // Never propagate telemetry cancellation or network failures.
        }
    }

    private static async Task SendPayloadAsync(string payloadJson, string appVersion, CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, IntakeEndpoint)
            {
                Content = new StringContent(payloadJson, Encoding.UTF8, "application/json"),
            };
            request.Headers.TryAddWithoutValidation("X-BiliFluent-Client", $"BiliFluent/{appVersion}");
            using var response = await SharedHttpClient.Value
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
        }
        catch
        {
            // Silently swallow all network, timeout, and TLS errors.
        }
    }
}
