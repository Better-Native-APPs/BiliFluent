// Copyright (c) BiliFluent. All rights reserved.

using System.Collections.Immutable;
using System.Net;
using System.Text.Json;

namespace BiliCopilot.UI.SponsorBlock.Api;

public sealed record SponsorServerNode(string Id, Uri Address, string Kind)
{
    public bool IsHttps => string.Equals(Address.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
}

public sealed record SponsorServerSnapshot(int Version, ImmutableArray<SponsorServerNode> Nodes, DateTimeOffset? UpdatedUtc = null);

public readonly record struct SponsorOtaRefreshResult(
    bool Updated,
    bool ReachedSource,
    int Version,
    string SourceKind,
    string Reason);

/// <summary>
/// Manages official BilibiliSponsorBlock API server nodes, OTA dynamic discovery, per-node failure cooldowns,
/// read-only HTTP mirror fallback gating, and user-configured custom server addresses.
/// </summary>
public sealed class SponsorServerRegistry
{
    public const string DefaultPrimaryUrl = "https://bsb.prts.cc/";
    public const string OfficialMirrorUrl = "https://bsb.mugendaimewtype.com/";
    public const string LegacyPrimaryUrl = "https://www.bsbsb.top/";
    public const string LegacyBarePrimaryUrl = "https://bsbsb.top/";
    public static readonly Uri UpstreamOtaFallbackUri =
        new("https://cdn.jsdelivr.net/gh/BilibiliSponsorBlock/plugin@master/ota/servers.json");

    public const int BuiltInVersion = 2;
    public const int MaxCustomAddressLength = 256;
    private const int MaxOtaNodes = 16;
    private const int MaxOtaPayloadBytes = 64 * 1024;
    private static readonly TimeSpan NodeCooldown = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan AutoRefreshSuccessInterval = TimeSpan.FromHours(24);
    private static readonly TimeSpan AutoRefreshFailureInterval = TimeSpan.FromHours(6);
    private static readonly TimeSpan ManualRefreshMinInterval = TimeSpan.FromSeconds(15);

    public static ImmutableArray<SponsorServerNode> BuiltInNodes { get; } =
    [
        new("official-primary", new Uri(DefaultPrimaryUrl), "primary"),
        new("official-mirror", new Uri(OfficialMirrorUrl), "mirror"),
    ];

    public static SponsorServerRegistry Shared { get; } = new(TimeProvider.System, ResolveDefaultCachePath());

    private readonly TimeProvider _clock;
    private readonly string? _cachePath;
    private readonly object _gate = new();
    private readonly Dictionary<string, DateTimeOffset> _failedUntil = new(StringComparer.OrdinalIgnoreCase);
    private SponsorServerSnapshot _snapshot;
    private DateTimeOffset _lastAutoAttemptUtc = DateTimeOffset.MinValue;
    private DateTimeOffset _lastAutoSuccessUtc = DateTimeOffset.MinValue;
    private DateTimeOffset _lastManualAttemptUtc = DateTimeOffset.MinValue;
    private int _autoRefreshRunning;

    internal SponsorServerRegistry(TimeProvider clock, string? cachePath = null)
    {
        _clock = clock;
        _cachePath = cachePath;
        _snapshot = new SponsorServerSnapshot(BuiltInVersion, BuiltInNodes);
        TryLoadCachedSnapshot();
    }

    public SponsorServerSnapshot CurrentSnapshot
    {
        get { lock (_gate) return _snapshot; }
    }

    /// <summary>
    /// Validates and normalizes an optional custom server address.
    /// Empty or whitespace input yields <c>true</c> with <paramref name="normalized"/> = <c>null</c> (automatic official nodes).
    /// </summary>
    public static bool TryNormalizeServerAddress(string? raw, out Uri? normalized, out bool isHttps)
    {
        normalized = null;
        isHttps = false;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return true;
        }

        var trimmed = raw.Trim();
        if (trimmed.Length > MaxCustomAddressLength || trimmed.Any(char.IsControl))
        {
            return false;
        }

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
        {
            return false;
        }

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(uri.Host)
            || !string.IsNullOrEmpty(uri.UserInfo)
            || !string.IsNullOrEmpty(uri.Query)
            || !string.IsNullOrEmpty(uri.Fragment))
        {
            return false;
        }

        var path = uri.AbsolutePath;
        if (string.IsNullOrEmpty(path))
        {
            path = "/";
        }
        else if (!path.EndsWith('/'))
        {
            path += "/";
        }

        var builder = new UriBuilder(uri)
        {
            Scheme = uri.Scheme.ToLowerInvariant(),
            Host = uri.Host.ToLowerInvariant(),
            Path = path,
            Query = string.Empty,
            Fragment = string.Empty,
        };
        if (builder.Uri.IsDefaultPort)
        {
            builder.Port = -1;
        }

        normalized = builder.Uri;
        isHttps = string.Equals(normalized.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
        return true;
    }

    /// <summary>
    /// Validates a persisted journal service origin (accepting legacy www.bsbsb.top and any normalized HTTP/HTTPS server).
    /// </summary>
    public static bool IsValidPersistedServiceUri(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        if (string.Equals(raw, LegacyPrimaryUrl, StringComparison.Ordinal)
            || string.Equals(raw, LegacyBarePrimaryUrl, StringComparison.Ordinal)
            || string.Equals(raw, DefaultPrimaryUrl, StringComparison.Ordinal))
        {
            return true;
        }

        return TryNormalizeServerAddress(raw, out var normalized, out _)
            && normalized is not null
            && string.Equals(normalized.AbsoluteUri, raw, StringComparison.Ordinal);
    }

    /// <summary>
    /// Ordered candidate base URIs for read-only API requests (GET).
    /// Custom server isolates requests to that host only. Official mode orders healthy HTTPS nodes first,
    /// cooled-down HTTPS nodes next, and appends official HTTP mirror(s) only when explicitly enabled.
    /// </summary>
    public ImmutableArray<Uri> GetReadCandidates(string? customServerAddress, bool allowHttpMirrorFallback)
    {
        if (!string.IsNullOrWhiteSpace(customServerAddress))
        {
            return TryNormalizeServerAddress(customServerAddress, out var custom, out _) && custom is not null
                ? [custom]
                : [];
        }

        var now = _clock.GetUtcNow();
        ImmutableArray<SponsorServerNode> nodes;
        Dictionary<string, DateTimeOffset> cooldowns;
        lock (_gate)
        {
            nodes = _snapshot.Nodes;
            PruneCooldownsLocked(now);
            cooldowns = new Dictionary<string, DateTimeOffset>(_failedUntil, StringComparer.OrdinalIgnoreCase);
        }

        var healthyHttps = new List<Uri>();
        var cooledHttps = new List<Uri>();
        var healthyHttp = new List<Uri>();
        var cooledHttp = new List<Uri>();

        foreach (var node in nodes)
        {
            var isCooled = cooldowns.TryGetValue(node.Address.AbsoluteUri, out var until) && until > now;
            if (node.IsHttps)
            {
                (isCooled ? cooledHttps : healthyHttps).Add(node.Address);
            }
            else if (allowHttpMirrorFallback)
            {
                (isCooled ? cooledHttp : healthyHttp).Add(node.Address);
            }
        }

        var ordered = ImmutableArray.CreateBuilder<Uri>(healthyHttps.Count + cooledHttps.Count + healthyHttp.Count + cooledHttp.Count);
        ordered.AddRange(healthyHttps);
        ordered.AddRange(cooledHttps);
        ordered.AddRange(healthyHttp);
        ordered.AddRange(cooledHttp);
        return ordered.ToImmutable();
    }

    /// <summary>
    /// Best target base URI for write/mutation API requests (POST).
    /// Official mode strictly selects HTTPS nodes only and NEVER uses plaintext HTTP mirrors.
    /// </summary>
    public Uri GetWriteTarget(string? customServerAddress)
    {
        if (!string.IsNullOrWhiteSpace(customServerAddress)
            && TryNormalizeServerAddress(customServerAddress, out var custom, out _)
            && custom is not null)
        {
            return custom;
        }

        var httpsCandidates = GetReadCandidates(customServerAddress: null, allowHttpMirrorFallback: false);
        return httpsCandidates.Length > 0 ? httpsCandidates[0] : new Uri(DefaultPrimaryUrl);
    }

    public void MarkNodeSucceeded(Uri baseUri)
    {
        lock (_gate)
        {
            _failedUntil.Remove(baseUri.AbsoluteUri);
        }
    }

    public void MarkNodeFailed(Uri baseUri)
    {
        lock (_gate)
        {
            _failedUntil[baseUri.AbsoluteUri] = _clock.GetUtcNow().Add(NodeCooldown);
        }
    }

    public bool TryApplySnapshot(SponsorServerSnapshot candidate)
    {
        if (candidate.Nodes.IsDefaultOrEmpty || !candidate.Nodes.Any(n => n.IsHttps))
        {
            return false;
        }

        bool applied;
        lock (_gate)
        {
            if (candidate.Version <= _snapshot.Version)
            {
                return false;
            }

            _snapshot = candidate with { UpdatedUtc = candidate.UpdatedUtc ?? _clock.GetUtcNow() };
            _failedUntil.Clear();
            applied = true;
        }

        if (applied)
        {
            TryPersistCachedSnapshot();
        }

        return applied;
    }

    /// <summary>
    /// Parses either `/api/ota` envelope (`{"servers":{...}}`) or direct `ota/servers.json` payload.
    /// Rejects payloads with invalid URIs, too many nodes, or zero HTTPS nodes.
    /// </summary>
    public static bool TryParseOtaPayload(byte[] utf8Bytes, out SponsorServerSnapshot? snapshot)
    {
        snapshot = null;
        if (utf8Bytes is null || utf8Bytes.Length == 0 || utf8Bytes.Length > MaxOtaPayloadBytes)
        {
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(utf8Bytes, new JsonDocumentOptions { MaxDepth = 16 });
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            var serversSection = root.TryGetProperty("servers", out var wrapped) && wrapped.ValueKind == JsonValueKind.Object
                ? wrapped
                : root;

            var dataElement = serversSection.TryGetProperty("data", out var nestedData) && nestedData.ValueKind == JsonValueKind.Object
                ? nestedData
                : serversSection;

            if (!dataElement.TryGetProperty("version", out var versionProp)
                || versionProp.ValueKind != JsonValueKind.Number
                || !versionProp.TryGetInt32(out var version)
                || version < 1)
            {
                return false;
            }

            if (!dataElement.TryGetProperty("nodes", out var nodesProp)
                || nodesProp.ValueKind != JsonValueKind.Array)
            {
                return false;
            }

            var nodes = ImmutableArray.CreateBuilder<SponsorServerNode>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in nodesProp.EnumerateArray())
            {
                if (nodes.Count >= MaxOtaNodes || item.ValueKind != JsonValueKind.Object)
                {
                    return false;
                }

                var id = item.TryGetProperty("id", out var idProp) && idProp.ValueKind == JsonValueKind.String
                    ? idProp.GetString()?.Trim()
                    : null;
                var address = item.TryGetProperty("address", out var addrProp) && addrProp.ValueKind == JsonValueKind.String
                    ? addrProp.GetString()?.Trim()
                    : null;
                var kind = item.TryGetProperty("kind", out var kindProp) && kindProp.ValueKind == JsonValueKind.String
                    ? kindProp.GetString()?.Trim()
                    : "mirror";

                if (string.IsNullOrWhiteSpace(id)
                    || string.IsNullOrWhiteSpace(address)
                    || string.IsNullOrWhiteSpace(kind)
                    || !TryNormalizeServerAddress(address, out var uri, out _)
                    || uri is null)
                {
                    continue;
                }

                if (seen.Add(uri.AbsoluteUri))
                {
                    nodes.Add(new SponsorServerNode(id, uri, kind));
                }
            }

            if (nodes.Count == 0 || !nodes.Any(n => n.IsHttps))
            {
                return false;
            }

            snapshot = new SponsorServerSnapshot(version, nodes.ToImmutable());
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public bool ShouldScheduleAutoRefresh(bool allHttpsFailed)
    {
        var now = _clock.GetUtcNow();
        lock (_gate)
        {
            if (_lastAutoSuccessUtc != DateTimeOffset.MinValue
                && now - _lastAutoSuccessUtc < AutoRefreshSuccessInterval
                && !allHttpsFailed)
            {
                return false;
            }

            if (_lastAutoAttemptUtc != DateTimeOffset.MinValue
                && now - _lastAutoAttemptUtc < AutoRefreshFailureInterval)
            {
                return false;
            }

            return true;
        }
    }

    public void TryScheduleAutoRefresh(HttpClient httpClient, bool allHttpsFailed)
    {
        if (!ShouldScheduleAutoRefresh(allHttpsFailed))
        {
            return;
        }

        if (Interlocked.CompareExchange(ref _autoRefreshRunning, 1, 0) != 0)
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(12));
                _ = await RefreshFromOtaAsync(httpClient, allowFallbackSnapshot: true, isManual: false, cts.Token)
                    .ConfigureAwait(false);
            }
            catch
            {
                // Auto OTA refresh is best-effort and must never crash the caller.
            }
            finally
            {
                Interlocked.Exchange(ref _autoRefreshRunning, 0);
            }
        });
    }

    public async Task<SponsorOtaRefreshResult> RefreshFromOtaAsync(
        HttpClient httpClient,
        bool allowFallbackSnapshot,
        bool isManual,
        CancellationToken cancellationToken)
    {
        var now = _clock.GetUtcNow();
        lock (_gate)
        {
            if (isManual
                && _lastManualAttemptUtc != DateTimeOffset.MinValue
                && now - _lastManualAttemptUtc < ManualRefreshMinInterval)
            {
                return new(false, false, _snapshot.Version, "none", "RateLimited");
            }

            if (isManual)
            {
                _lastManualAttemptUtc = now;
            }
            else
            {
                _lastAutoAttemptUtc = now;
            }
        }

        // 1. Try official HTTPS nodes `/api/ota` first (never OTA over plaintext HTTP).
        var httpsNodes = GetReadCandidates(customServerAddress: null, allowHttpMirrorFallback: false);
        foreach (var node in httpsNodes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var otaUri = new Uri(node, "api/ota");
            var bytes = await TryFetchOtaBytesAsync(httpClient, otaUri, cancellationToken).ConfigureAwait(false);
            if (bytes is not null && TryParseOtaPayload(bytes, out var parsed) && parsed is not null)
            {
                var updated = TryApplySnapshot(parsed);
                lock (_gate) _lastAutoSuccessUtc = _clock.GetUtcNow();
                return new(updated, true, CurrentSnapshot.Version, "official-ota", updated ? "Updated" : "UpToDate");
            }
        }

        // 2. Fallback to upstream ota/servers.json snapshot via jsDelivr if all HTTPS nodes failed.
        if (allowFallbackSnapshot)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var bytes = await TryFetchOtaBytesAsync(httpClient, UpstreamOtaFallbackUri, cancellationToken).ConfigureAwait(false);
            if (bytes is not null && TryParseOtaPayload(bytes, out var parsed) && parsed is not null)
            {
                var updated = TryApplySnapshot(parsed);
                lock (_gate) _lastAutoSuccessUtc = _clock.GetUtcNow();
                return new(updated, true, CurrentSnapshot.Version, "upstream-snapshot", updated ? "Updated" : "UpToDate");
            }
        }

        return new(false, false, CurrentSnapshot.Version, "none", "Unreachable");
    }

    public static async Task<SponsorOtaRefreshResult> RefreshSharedManuallyAsync(CancellationToken cancellationToken)
    {
        using var handler = new HttpClientHandler
        {
            AllowAutoRedirect = true,
            UseCookies = false,
            UseDefaultCredentials = false,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
        };
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(12) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd(SponsorClient.UserAgent);
        return await Shared.RefreshFromOtaAsync(http, allowFallbackSnapshot: true, isManual: true, cancellationToken).ConfigureAwait(false);
    }

    public string FormatStatusSummary(string? customServerAddress, bool allowHttpMirrorFallback)
    {
        if (!string.IsNullOrWhiteSpace(customServerAddress)
            && TryNormalizeServerAddress(customServerAddress, out var custom, out var isHttps)
            && custom is not null)
        {
            var schemeNote = isHttps ? "HTTPS" : "明文 HTTP";
            return $"自定义节点（{schemeNote}）：{custom.AbsoluteUri.TrimEnd('/')}";
        }

        var snap = CurrentSnapshot;
        var httpsHosts = snap.Nodes.Where(n => n.IsHttps).Select(n => n.Address.Authority).ToArray();
        var httpHosts = snap.Nodes.Where(n => !n.IsHttps).Select(n => n.Address.Authority).ToArray();
        var chain = httpsHosts.Length > 0 ? string.Join(" → ", httpsHosts) : "bsb.prts.cc";
        if (allowHttpMirrorFallback && httpHosts.Length > 0)
        {
            chain += " → " + string.Join(" / ", httpHosts) + "（仅只读兜底）";
        }

        return $"自动（社区清单 v{snap.Version}：{chain}）";
    }

    private static async Task<byte[]?> TryFetchOtaBytesAsync(HttpClient http, Uri uri, CancellationToken token)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, uri);
            using var res = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            if (!res.IsSuccessStatusCode)
            {
                return null;
            }

            await using var stream = await res.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            using var ms = new MemoryStream();
            var buf = new byte[4096];
            while (true)
            {
                var read = await stream.ReadAsync(buf, token).ConfigureAwait(false);
                if (read == 0) break;
                if (ms.Length + read > MaxOtaPayloadBytes) return null;
                await ms.WriteAsync(buf.AsMemory(0, read), token).ConfigureAwait(false);
            }

            return ms.ToArray();
        }
        catch
        {
            return null;
        }
    }

    private void PruneCooldownsLocked(DateTimeOffset now)
    {
        foreach (var kv in _failedUntil.Where(p => p.Value <= now).Select(p => p.Key).ToArray())
        {
            _failedUntil.Remove(kv);
        }
    }

    private void TryLoadCachedSnapshot()
    {
        if (string.IsNullOrWhiteSpace(_cachePath) || !File.Exists(_cachePath))
        {
            return;
        }

        try
        {
            var bytes = File.ReadAllBytes(_cachePath);
            if (TryParseOtaPayload(bytes, out var parsed) && parsed is not null && parsed.Version > _snapshot.Version)
            {
                _snapshot = parsed;
            }
        }
        catch
        {
            // Corrupted cache falls back cleanly to built-in official nodes.
        }
    }

    private void TryPersistCachedSnapshot()
    {
        if (string.IsNullOrWhiteSpace(_cachePath))
        {
            return;
        }

        try
        {
            var dir = Path.GetDirectoryName(_cachePath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            SponsorServerSnapshot snap;
            lock (_gate) snap = _snapshot;

            using var ms = new MemoryStream();
            using (var writer = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true }))
            {
                writer.WriteStartObject();
                writer.WriteNumber("schemaVersion", 1);
                writer.WriteStartObject("data");
                writer.WriteNumber("version", snap.Version);
                writer.WriteStartArray("nodes");
                foreach (var n in snap.Nodes)
                {
                    writer.WriteStartObject();
                    writer.WriteString("id", n.Id);
                    writer.WriteString("address", n.Address.AbsoluteUri.TrimEnd('/'));
                    writer.WriteString("kind", n.Kind);
                    writer.WriteEndObject();
                }

                writer.WriteEndArray();
                writer.WriteEndObject();
                writer.WriteEndObject();
            }

            var tmp = _cachePath + ".tmp";
            File.WriteAllBytes(tmp, ms.ToArray());
            File.Move(tmp, _cachePath, overwrite: true);
        }
        catch
        {
            // Ignore disk write issues; in-memory snapshot still works for the session.
        }
    }

    private static string? ResolveDefaultCachePath()
    {
        try
        {
            var folder = Microsoft.Windows.Storage.ApplicationData.GetDefault().LocalFolder.Path;
            return Path.Combine(folder, "SponsorBlock", "ota-servers.json");
        }
        catch
        {
            return null;
        }
    }
}
