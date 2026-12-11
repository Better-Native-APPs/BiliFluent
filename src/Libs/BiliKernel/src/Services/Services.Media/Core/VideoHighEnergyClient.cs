// Copyright (c) BiliFluent. All rights reserved.
// Licensed under the MIT License.

using Richasy.BiliKernel.Bili;
using Richasy.BiliKernel.Models.Media;
using System.Globalization;
using System.Net;
using System.Text.Json;

namespace Richasy.BiliKernel.Services.Media.Core;

internal sealed class VideoHighEnergyClient(HttpClient? httpClient = null)
{
    // Keep the connection pool separate from the authenticated BiliHttpClient.
    private static readonly HttpClient AnonymousClient = new(new HttpClientHandler
    {
        UseCookies = false,
        AllowAutoRedirect = false,
        AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
    });

    public async Task<VideoHighEnergyCurve?> GetAsync(string aid, long cid, CancellationToken cancellationToken)
    {
        if (cid <= 0 || !long.TryParse(aid, NumberStyles.None, CultureInfo.InvariantCulture, out var numericAid)
            || numericAid <= 0 || cancellationToken.IsCancellationRequested)
        {
            return null;
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        var url = new Uri(FormattableString.Invariant($"{BiliApis.Video.HighEnergy}?aid={numericAid}&cid={cid}&r=loader"));
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Referrer = new Uri("https://www.bilibili.com/");

        try
        {
            using var response = await (httpClient ?? AnonymousClient)
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            if (response.StatusCode != HttpStatusCode.OK)
            {
                return null;
            }

            // HttpContent owns this stream; disposing the response releases it.
#if NETSTANDARD2_0
            var content = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
#else
            var content = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
#endif
            using var document = await JsonDocument.ParseAsync(content, cancellationToken: timeout.Token).ConfigureAwait(false);
            return timeout.IsCancellationRequested ? null : Parse(document.RootElement);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException or JsonException)
        {
            return null;
        }
    }

    private static VideoHighEnergyCurve? Parse(JsonElement root)
    {
        if (TryGet(root, "modules", out var modules) && modules.ValueKind == JsonValueKind.Array)
        {
            foreach (var module in modules.EnumerateArray())
            {
                if (TryGet(module, "name", out var name) && name.ValueKind == JsonValueKind.String && name.ValueEquals("pbp")
                    && TryGet(module, "params", out var parameters) && TryGet(parameters, "data", out var data)
                    && ParseData(data) is { } curve)
                {
                    return curve;
                }
            }
        }

        return ParseData(root);
    }

    private static VideoHighEnergyCurve? ParseData(JsonElement data)
    {
        if (!TryGet(data, "step_sec", out var step) || step.ValueKind != JsonValueKind.Number
            || !step.TryGetDouble(out var seconds) || seconds is not (> 0 and < double.PositiveInfinity)
            || !TryGet(data, "events", out var events) || !TryGet(events, "default", out var samples)
            || samples.ValueKind != JsonValueKind.Array || samples.GetArrayLength() == 0)
        {
            return null;
        }

        var points = new double[samples.GetArrayLength()];
        var index = 0;
        var hasValidSample = false;
        foreach (var sample in samples.EnumerateArray())
        {
            // Preserve invalid slots: moving the next sample would shift its seek time.
            if (sample.ValueKind == JsonValueKind.Number && sample.TryGetDouble(out var value)
                && value is >= 0 and < double.PositiveInfinity)
            {
                points[index++] = value;
                hasValidSample = true;
            }
            else
            {
                points[index++] = double.NaN;
            }
        }

        return hasValidSample ? new VideoHighEnergyCurve(seconds, Array.AsReadOnly(points)) : null;
    }

    private static bool TryGet(JsonElement element, string property, out JsonElement value)
    {
        value = default;
        return element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out value);
    }
}
