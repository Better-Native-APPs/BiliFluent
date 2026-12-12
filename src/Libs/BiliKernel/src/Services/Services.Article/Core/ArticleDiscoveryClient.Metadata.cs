using Richasy.BiliKernel.Bili;
using Richasy.BiliKernel.Http;
using Richasy.BiliKernel.Models.Article;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Richasy.BiliKernel.Services.Article.Core;

internal sealed partial class ArticleDiscoveryClient
{
    private const int MaximumMetadataCharacters = 256 * 1024;
    private const int MaximumMetadataBytes = MaximumMetadataCharacters * 4;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    internal async Task<ArticleMetadata> GetMetadataAsync(string articleId, string? expectedAuthorId,
        Func<string, ArticleMetadata?>? readCache, Action<string, ArticleMetadata>? writeCache, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var parameters = new Dictionary<string, string> { ["id"] = articleId };
        using var request = BiliHttpClient.CreateRequest(HttpMethod.Get, new Uri(BiliApis.Article.ArticleViewInfo));
        _authenticator.AuthorizeRestRequest(request, parameters);
        cancellationToken.ThrowIfCancellationRequested();

        string? cacheKey = null;
        if (readCache is not null || writeCache is not null)
        {
            parameters.TryGetValue("access_key", out var accessKey);
            var cookies = request.Headers.TryGetValues("Cookie", out var values) ? string.Join(";", values) : string.Empty;
            var sessionBytes = Encoding.UTF8.GetBytes(accessKey + "\n" + cookies);
#if NETSTANDARD2_0
            using var sha = SHA256.Create();
            var digest = BitConverter.ToString(sha.ComputeHash(sessionBytes)).Replace("-", string.Empty).ToLowerInvariant();
#else
            var digest = Convert.ToHexStringLower(SHA256.HashData(sessionBytes));
#endif
            cacheKey = articleId + ":" + expectedAuthorId + ":" + digest;
            var cached = readCache?.Invoke(cacheKey);
            cancellationToken.ThrowIfCancellationRequested();
            if (cached is not null) return cached;
        }

        var metadata = await ReadMetadataAsync(request, expectedAuthorId, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (cacheKey is not null) writeCache?.Invoke(cacheKey, metadata);
        return metadata;
    }

    private async Task<ArticleMetadata> ReadMetadataAsync(HttpRequestMessage request, string? expectedAuthorId, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            return await ParseMetadataAsync(response.Content, expectedAuthorId, cancellationToken).ConfigureAwait(false);
        }
        catch (KernelException) when (cancellationToken.IsCancellationRequested)
        {
            // The shared SDK transport wraps transport cancellation.
            throw new OperationCanceledException(cancellationToken);
        }
    }

    private static async Task<ArticleMetadata> ParseMetadataAsync(HttpContent content, string? expectedAuthorId, CancellationToken cancellationToken)
    {
        var charset = content.Headers.ContentType?.CharSet?.Trim('"');
        if (!string.IsNullOrEmpty(charset) && !charset.Equals("utf-8", StringComparison.OrdinalIgnoreCase)
            && !charset.Equals("utf8", StringComparison.OrdinalIgnoreCase)) throw InvalidMetadata();

        // The SDK has already buffered the response. Bound additional decoding and JSON traversal here.
#if NETSTANDARD2_0
        using var stream = await content.ReadAsStreamAsync().ConfigureAwait(false);
#else
        using var stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
#endif
        using var bytes = new MemoryStream();
        var buffer = new byte[16 * 1024];
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var count = await stream.ReadAsync(buffer, 0, Math.Min(buffer.Length, MaximumMetadataBytes - (int)bytes.Length + 1),
                cancellationToken).ConfigureAwait(false);
            if (count == 0) break;
            if (count > MaximumMetadataBytes - bytes.Length) throw InvalidMetadata();
            bytes.Write(buffer, 0, count);
        }

        try
        {
            var data = bytes.GetBuffer();
            var length = (int)bytes.Length;
            var start = length >= 3 && data[0] == 0xef && data[1] == 0xbb && data[2] == 0xbf ? 3 : 0;
            if (StrictUtf8.GetCharCount(data, start, length - start) > MaximumMetadataCharacters) throw InvalidMetadata();
            using var document = JsonDocument.Parse(new ReadOnlyMemory<byte>(data, start, length - start), new JsonDocumentOptions { MaxDepth = 32 });
            var remaining = 50000;
            CheckMetadataDocument(document.RootElement, ref remaining, cancellationToken);
            return ProjectMetadata(document.RootElement, expectedAuthorId);
        }
        catch (Exception ex) when (ex is JsonException or DecoderFallbackException or InvalidOperationException)
        {
            throw InvalidMetadata();
        }
    }

    private static ArticleMetadata ProjectMetadata(JsonElement root, string? expectedAuthorId)
    {
        if (ReadNumber(root, "code") is not 0) throw InvalidMetadata();
        if (!root.TryGetProperty("data", out var data)) throw InvalidMetadata();
        var like = ReadNumber(data, "like");
        var favorite = data.TryGetProperty("favorite", out var favoriteValue) ? favoriteValue.GetBoolean() : (bool?)null;
        var verified = expectedAuthorId is not null;
        if (verified)
        {
            if (!data.TryGetProperty("mid", out var mid)) throw InvalidMetadata();
            var id = mid.ValueKind == JsonValueKind.String ? mid.GetString()
                : mid.ValueKind == JsonValueKind.Number ? mid.GetRawText() : null;
            if (NormalizeAuthorId(id) != NormalizeAuthorId(expectedAuthorId)) throw new KernelException("文章元数据作者不匹配");
            if (like is not (0 or 1) || favorite is null) throw InvalidMetadata();
        }

        var following = data.TryGetProperty("attention", out var attention) && attention.ValueKind == JsonValueKind.True;
        var hasStats = data.TryGetProperty("stats", out var stats) && stats.ValueKind != JsonValueKind.Null;
        if (!hasStats)
        {
            if (!verified) throw InvalidMetadata();
            return new(like > 0, favorite == true, following, null, null, null, null, null, null);
        }

        return new(like > 0, favorite == true, following, Counter(stats, "view"), Counter(stats, "favorite"),
            Counter(stats, "like"), Counter(stats, "reply"), Counter(stats, "share"), Counter(stats, "coin"));
    }

    private static string NormalizeAuthorId(string? value)
        => value is { Length: > 0 and <= 20 } && ulong.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0
            ? id.ToString(CultureInfo.InvariantCulture) : throw InvalidMetadata();

    private static int? ReadNumber(JsonElement element, string key)
        => !element.TryGetProperty(key, out var value) || value.ValueKind == JsonValueKind.Null
            ? null : value.TryGetInt32(out var number) ? number : throw InvalidMetadata();

    private static int? Counter(JsonElement stats, string key)
        => ReadNumber(stats, key) is { } value ? value >= 0 ? value : throw InvalidMetadata() : null;

    private static void CheckMetadataDocument(JsonElement element, ref int remaining, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (--remaining < 0) throw InvalidMetadata();
        if (element.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in element.EnumerateObject())
            {
                if (!names.Add(property.Name)) throw InvalidMetadata();
                CheckMetadataDocument(property.Value, ref remaining, cancellationToken);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var child in element.EnumerateArray()) CheckMetadataDocument(child, ref remaining, cancellationToken);
        }
    }

    private static KernelException InvalidMetadata() => new("无法获取有效的文章元数据");
}
