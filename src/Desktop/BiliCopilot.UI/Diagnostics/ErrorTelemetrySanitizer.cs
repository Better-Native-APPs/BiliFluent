// Copyright (c) Bili Copilot. All rights reserved.

using System.Buffers;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace BiliCopilot.UI.Diagnostics;

/// <summary>
/// Sanitized telemetry payload matching Cloudflare Worker intake schema v1.
/// </summary>
internal sealed record ErrorTelemetryReport(
    string AppVersion,
    string BuildChannel,
    string OsVersion,
    string Arch,
    string Category,
    string ExceptionType,
    string HResult,
    string Fingerprint,
    string StackSummary,
    string Context,
    string OccurredAtUtc);

/// <summary>
/// Pure client-side PII scrubber, fingerprint generator, and AOT-safe JSON serializer for opt-in error telemetry.
/// </summary>
internal static partial class ErrorTelemetrySanitizer
{
    internal const int SchemaVersion = 1;
    internal const int MaxStackFrames = 15;
    internal const int MaxStackSummaryLength = 4000;
    internal const int MaxContextLength = 1000;

    [GeneratedRegex(@"[A-Za-z]:\\Users\\[^\\\s""'<>|]+", RegexOptions.IgnoreCase)]
    private static partial Regex WindowsUserPathRegex();

    [GeneratedRegex(@"/mnt/[a-z]/Users/[^/\s""'<>|]+", RegexOptions.IgnoreCase)]
    private static partial Regex WslUserPathRegex();

    [GeneratedRegex(@"/home/[^/\s""'<>|]+", RegexOptions.IgnoreCase)]
    private static partial Regex UnixUserPathRegex();

    [GeneratedRegex(@"\b(SESSDATA|bili_jct|DedeUserID|DedeUserID__ckMd5|sid|access_key|refresh_token|csrf|buvid[0-9]*|phone)=[^;\s&""']+", RegexOptions.IgnoreCase)]
    private static partial Regex SecretPairRegex();

    [GeneratedRegex(@"\b(mid|uid)=\d+", RegexOptions.IgnoreCase)]
    private static partial Regex UserIdPairRegex();

    [GeneratedRegex(@"(Bearer|Authorization)\s+[A-Za-z0-9._~+/=-]{8,}", RegexOptions.IgnoreCase)]
    private static partial Regex BearerTokenRegex();

    [GeneratedRegex(@"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}")]
    private static partial Regex EmailRegex();

    [GeneratedRegex(@"\b(?:\d{1,3}\.){3}\d{1,3}\b")]
    private static partial Regex Ipv4Regex();

    internal static string ScrubText(string? input, int maxLength = 2000)
    {
        if (string.IsNullOrWhiteSpace(input) || maxLength <= 0)
        {
            return string.Empty;
        }

        var working = input.Length > maxLength * 2 ? input[..(maxLength * 2)] : input;
        working = WindowsUserPathRegex().Replace(working, "<win-user-dir>");
        working = WslUserPathRegex().Replace(working, "<wsl-user-dir>");
        working = UnixUserPathRegex().Replace(working, "<unix-user-dir>");
        working = SecretPairRegex().Replace(working, "$1=<redacted>");
        working = UserIdPairRegex().Replace(working, "$1=<redacted>");
        working = BearerTokenRegex().Replace(working, "$1 <redacted>");
        working = EmailRegex().Replace(working, "<email>");
        working = Ipv4Regex().Replace(working, "<ip>");

        var trimmed = working.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }

    internal static string FormatHResult(int hresult)
        => $"0x{unchecked((uint)hresult):X8}";

    internal static string BuildStackSummary(Exception exception, int maxFrames = MaxStackFrames, int maxLength = MaxStackSummaryLength)
    {
        ArgumentNullException.ThrowIfNull(exception);

        var sb = new StringBuilder();
        var current = exception;
        var depth = 0;
        while (current is not null && depth < 3)
        {
            if (depth > 0)
            {
                sb.AppendLine("--- InnerException ---");
            }

            sb.Append(current.GetType().FullName ?? current.GetType().Name)
                .Append(" (")
                .Append(FormatHResult(current.HResult))
                .Append(')');

            var scrubbedMessage = ScrubText(current.Message, 240);
            if (!string.IsNullOrEmpty(scrubbedMessage))
            {
                sb.Append(": ").Append(scrubbedMessage);
            }

            sb.AppendLine();

            if (!string.IsNullOrWhiteSpace(current.StackTrace))
            {
                var lines = current.StackTrace.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
                var count = Math.Min(lines.Length, maxFrames);
                for (var i = 0; i < count; i++)
                {
                    sb.AppendLine(ScrubText(lines[i], 240));
                }
            }

            current = current.InnerException;
            depth++;
        }

        return ScrubText(sb.ToString(), maxLength);
    }

    internal static string? ExtractTopFrame(Exception exception)
    {
        if (string.IsNullOrWhiteSpace(exception.StackTrace))
        {
            return null;
        }

        var lines = exception.StackTrace.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        return lines.Length > 0 ? ScrubText(lines[0], 200) : null;
    }

    internal static string ComputeFingerprint(string category, string exceptionType, string hresult, string? topFrame)
    {
        var input = string.Create(
            CultureInfo.InvariantCulture,
            $"{category.Trim().ToLowerInvariant()}|{exceptionType.Trim()}|{hresult.Trim().ToUpperInvariant()}|{(topFrame ?? string.Empty).Trim()}");
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexStringLower(bytes);
    }

    internal static ErrorTelemetryReport CreateReport(
        Exception exception,
        string category,
        string appVersion,
        string buildChannel,
        string osVersion,
        string arch,
        string? context = null,
        DateTimeOffset? occurredAtUtc = null)
    {
        var exType = ScrubText(exception.GetType().FullName ?? exception.GetType().Name, 160);
        if (string.IsNullOrEmpty(exType))
        {
            exType = "System.Exception";
        }

        var hresult = FormatHResult(exception.HResult);
        var topFrame = ExtractTopFrame(exception);
        var fingerprint = ComputeFingerprint(category, exType, hresult, topFrame);
        var stackSummary = BuildStackSummary(exception);
        var scrubbedContext = ScrubText(context, MaxContextLength);
        var timestamp = (occurredAtUtc ?? DateTimeOffset.UtcNow).ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

        return new ErrorTelemetryReport(
            AppVersion: appVersion,
            BuildChannel: buildChannel,
            OsVersion: ScrubText(osVersion, 80),
            Arch: arch.Trim().ToLowerInvariant(),
            Category: category.Trim().ToLowerInvariant(),
            ExceptionType: exType,
            HResult: hresult,
            Fingerprint: fingerprint,
            StackSummary: stackSummary,
            Context: scrubbedContext,
            OccurredAtUtc: timestamp);
    }

    internal static string BuildPayloadJson(ErrorTelemetryReport report, bool indented = false)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = indented }))
        {
            writer.WriteStartObject();
            writer.WriteNumber("schemaVersion", SchemaVersion);
            writer.WriteString("appVersion", report.AppVersion);
            writer.WriteString("buildChannel", report.BuildChannel);
            writer.WriteString("osVersion", report.OsVersion);
            writer.WriteString("arch", report.Arch);
            writer.WriteString("category", report.Category);
            writer.WriteString("exceptionType", report.ExceptionType);
            writer.WriteString("hresult", report.HResult);
            writer.WriteString("fingerprint", report.Fingerprint);
            writer.WriteString("stackSummary", report.StackSummary);
            writer.WriteString("context", report.Context);
            writer.WriteString("occurredAtUtc", report.OccurredAtUtc);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    internal static string CreateSamplePayloadJson(string appVersion, string buildChannel, string osVersion, string arch)
    {
        const string sampleCategory = "playback-fatal";
        const string sampleType = "System.InvalidOperationException";
        const string sampleHResult = "0x80131509";
        const string sampleTopFrame = "at BiliCopilot.UI.ViewModels.Core.PlayerViewModel.OnClientErrorOccurred()";
        var fp = ComputeFingerprint(sampleCategory, sampleType, sampleHResult, sampleTopFrame);
        var sample = new ErrorTelemetryReport(
            AppVersion: appVersion,
            BuildChannel: buildChannel,
            OsVersion: ScrubText(osVersion, 80),
            Arch: arch.Trim().ToLowerInvariant(),
            Category: sampleCategory,
            ExceptionType: sampleType,
            HResult: sampleHResult,
            Fingerprint: fp,
            StackSummary: $"{sampleType} ({sampleHResult}): MpvError.VoInitFailed\n   {sampleTopFrame}",
            Context: "source=mpv-error; uptime=3m42s; page=VideoPlayerPage; display=150%@144Hz 2560x1440; gpu=NVIDIA GeForce RTX 4070 (12288MB); mem=ws:248MB/gc:52MB; trail=page:PopularPage>page:VideoPlayerPage>play:video>quality:switch>danmaku:win2d; kind=video; media=BV1xx411c7mD; qn=116; hwdec=d3d11va; vo=gpu-next; profile=default; danmaku=win2d; relay=on",
            OccurredAtUtc: DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        return BuildPayloadJson(sample, indented: true);
    }
}
