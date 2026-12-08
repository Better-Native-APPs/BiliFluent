// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.Models.Constants;
using BiliCopilot.UI.Toolkits;
using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.InteropServices;

namespace BiliCopilot.UI.Diagnostics;

/// <summary>
/// Strictly opt-in, privacy-preserving error reporter with local deduplication and session rate capping.
/// Sends zero bytes unless <see cref="SettingNames.IsErrorTelemetryEnabled"/> is explicitly enabled by the user.
/// </summary>
internal static class ErrorTelemetryReporter
{
    internal const string IntakeEndpoint = "https://bilifluent-telemetry.bilifluent.workers.dev/v1/report";
    internal const int MaxReportsPerSession = 5;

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

    internal static bool IsEnabled()
    {
        try
        {
            return SettingsToolkit.ReadLocalSetting(SettingNames.IsErrorTelemetryEnabled, false);
        }
        catch
        {
            return false;
        }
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
        int maxPerSession = MaxReportsPerSession)
    {
        if (exception is null || !isEnabledProvider())
        {
            return null;
        }

        var (appVersion, buildChannel, osVersion, arch) = GetEnvironmentDescriptor();
        var report = ErrorTelemetrySanitizer.CreateReport(exception, category, appVersion, buildChannel, osVersion, arch, context);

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
        if (exception is null)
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
            _ = Task.Run(() => SendPayloadAsync(payloadJson, appVersion));
        }
        catch
        {
            // Telemetry must never disrupt application flow or trigger secondary exceptions.
        }
    }

    private static async Task SendPayloadAsync(string payloadJson, string appVersion)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, IntakeEndpoint)
            {
                Content = new StringContent(payloadJson, Encoding.UTF8, "application/json"),
            };
            request.Headers.TryAddWithoutValidation("X-BiliFluent-Client", $"BiliFluent/{appVersion}");
            using var response = await SharedHttpClient.Value.SendAsync(request, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
        }
        catch
        {
            // Silently swallow all network, timeout, and TLS errors.
        }
    }
}
