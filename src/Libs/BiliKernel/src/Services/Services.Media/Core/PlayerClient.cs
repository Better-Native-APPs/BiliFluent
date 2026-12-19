// Copyright (c) Richasy. All rights reserved.
// Licensed under the MIT License.

using Bilibili.App.Playeronline.V1;
using Bilibili.App.Playurl.V1;
using Bilibili.App.View.V1;
using Richasy.BiliKernel.Authenticator;
using Richasy.BiliKernel.Bili;
using Richasy.BiliKernel.Bili.Authorization;
using Richasy.BiliKernel.Http;
using Richasy.BiliKernel.Models;
using Richasy.BiliKernel.Models.Media;
using Richasy.BiliKernel.Services.Media.Core.Models;
using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace Richasy.BiliKernel.Services.Media.Core;

internal sealed class PlayerClient
{
    private const int LivePacketHeaderLength = 16;
    private const int MaxLiveSocketMessageSize = 1024 * 1024;
    private const int MaxExpandedLiveMessageSize = 4 * 1024 * 1024;

    private readonly BiliHttpClient _httpClient;
    private readonly BiliAuthenticator _authenticator;
    private readonly IBiliTokenResolver _tokenResolver;
    private readonly VideoHighEnergyClient _highEnergyClient = new();

    public PlayerClient(
        BiliHttpClient httpClient,
        BiliAuthenticator authenticator,
        IBiliTokenResolver tokenResolver)
    {
        _httpClient = httpClient;
        _authenticator = authenticator;
        _tokenResolver = tokenResolver;
    }

    public async Task<VideoPlayerView> GetVideoPageDetailWithGrpcAsync(MediaIdentifier video, CancellationToken cancellationToken)
    {
        var idType = GetVideoIdType(video.Id, out var videoId);
        if (string.IsNullOrEmpty(idType))
        {
            throw new ArgumentOutOfRangeException(nameof(video), "无法识别的视频 ID");
        }

        var viewReq = new ViewReq();
        if (idType == "av")
        {
            viewReq.Aid = Convert.ToInt64(videoId);
        }
        else if (idType == "bv")
        {
            viewReq.Bvid = videoId;
        }

        viewReq.Fnval = 16;
        var request = BiliHttpClient.CreateRequest(new Uri(BiliApis.Video.DetailGrpc), viewReq);
        _authenticator.AuthorizeGrpcRequest(request);
        var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        var responseObj = await BiliHttpClient.ParseAsync(response, ViewReply.Parser).ConfigureAwait(false)
            ?? throw new KernelException("解析视频详情失败");

        IList<VideoSeason>? seasons = default;
        // GRPC 接口中不包含合集信息，需要通过 Web 接口获取.
        if (responseObj.Arc.SeasonId != 0)
        {
            var pageResponse = await GetWebVideoPageResponseAsync(responseObj.Arc.Aid.ToString(), cancellationToken).ConfigureAwait(false);
            var ugcSeason = pageResponse.View.ugc_season;
            seasons = ugcSeason?.sections?.Select(p => p.ToVideoSeason(ugcSeason)).ToList();
        }

        return responseObj.ToVideoPlayerView(seasons);
    }

    public async Task<VideoPlayerView> GetVideoPageDetailWithRestAsync(MediaIdentifier video, CancellationToken cancellationToken)
    {
        var idType = GetVideoIdType(video.Id, out var videoId);
        if (string.IsNullOrEmpty(idType))
        {
            throw new ArgumentOutOfRangeException(nameof(video), "无法识别的视频 ID");
        }

        var queryParameters = new Dictionary<string, string>();
        if (idType == "av")
        {
            queryParameters.Add("aid", videoId);
        }
        else if (idType == "bv")
        {
            queryParameters.Add("bvid", videoId);
        }

        var pageResponse = await GetWebVideoPageResponseAsync(videoId, cancellationToken).ConfigureAwait(false);
        var progress = await GetWebVideoProgressAsync(pageResponse.View.aid.ToString(), pageResponse.View.cid.ToString(), cancellationToken).ConfigureAwait(false);
        var operation = await GetWebVideoOperationInformationAsync(pageResponse.View.aid.ToString(), cancellationToken).ConfigureAwait(false);
        return pageResponse.ToVideoPlayerView(progress, operation);
    }

    public async Task<IReadOnlyList<VideoChapter>> GetVideoChaptersAsync(MediaIdentifier video, long cid, CancellationToken cancellationToken)
    {
        var idType = GetVideoIdType(video.Id, out var videoId);
        if (string.IsNullOrEmpty(idType))
        {
            throw new ArgumentOutOfRangeException(nameof(video), "Unrecognized video ID.");
        }

        var queryParameters = new Dictionary<string, string>
        {
            { idType == "av" ? "aid" : "bvid", videoId },
            { "cid", cid.ToString() },
        };

        await _authenticator.InitializeWbiAsync(cancellationToken).ConfigureAwait(false);
        using var request = BiliHttpClient.CreateRequest(HttpMethod.Get, new Uri(BiliApis.Video.PlayerWbi));
        // RequireCookie attaches existing cookies only; anonymous requests remain valid.
        _authenticator.AuthorizeRestRequest(request, queryParameters, new BiliAuthorizeExecutionSettings
        {
            ApiType = BiliApiType.Web,
            ForceNoToken = true,
            RequireCookie = true,
            NeedRID = true,
        });
        using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        var responseObj = await BiliHttpClient.ParseAsync(response, SourceGenerationContext.Default.BiliDataResponsePlayerWbiResponse).ConfigureAwait(false)
            ?? throw new KernelException("Failed to parse video chapters.");
        var points = responseObj.Data?.view_points;
        return points?.Select(point => new VideoChapter(point.from, point.to, point.content ?? string.Empty, point.imgUrl, point.type)).ToArray()
            ?? Array.Empty<VideoChapter>();
    }

    public Task<VideoHighEnergyCurve?> GetVideoHighEnergyCurveAsync(string aid, long cid, CancellationToken cancellationToken = default)
        => _highEnergyClient.GetAsync(aid, cid, cancellationToken);

    public async Task<InteractiveVideoSnapshot?> GetInteractiveGraphVersionAsync(MediaIdentifier video, long cid, CancellationToken cancellationToken)
    {
        var parameters = CreateInteractiveVideoParameters(video.Id);
        parameters.Add("cid", cid.ToString(CultureInfo.InvariantCulture));
        using var request = await CreateInteractiveRequestAsync(BiliApis.Video.PlayerWbi, parameters, cancellationToken).ConfigureAwait(false);
        var result = await _httpClient.ReadApiEnvelopeAsync(request,
            SourceGenerationContext.Default.BiliDataResponsePlayerWbiResponse, cancellationToken).ConfigureAwait(false)
            ?? throw new KernelException("Missing interactive graph response.");
        if (!result.IsSuccess()) throw new InteractiveGraphException(result.Code);
        var interaction = result.Data?.interaction;
        return interaction is { graph_version: > 0 }
            ? new InteractiveVideoSnapshot(interaction.graph_version.ToString(CultureInfo.InvariantCulture),
                interaction.history_node?.cid.ToString(CultureInfo.InvariantCulture),
                interaction.history_node?.node_id.ToString(CultureInfo.InvariantCulture))
            : null;
    }

    public async Task<InteractiveEdgeInfo> GetInteractiveEdgeInfoAsync(string bvid, long graphVersion, long edgeId, string? buvid, CancellationToken cancellationToken)
    {
        var parameters = CreateInteractiveVideoParameters(bvid);
        parameters.Add("graph_version", graphVersion.ToString(CultureInfo.InvariantCulture));
        parameters.Add("edge_id", edgeId.ToString(CultureInfo.InvariantCulture));
        if (!string.IsNullOrWhiteSpace(buvid)) parameters.Add("buvid", buvid);
        using var request = await CreateInteractiveRequestAsync(BiliApis.Video.InteractionEdge, parameters, cancellationToken).ConfigureAwait(false);
        var result = await _httpClient.ReadApiEnvelopeAsync(request,
            SourceGenerationContext.Default.BiliDataResponseInteractiveEdgeInfo, cancellationToken).ConfigureAwait(false)
            ?? throw new KernelException("Missing interactive edge response.");
        if (!result.IsSuccess()) throw new InteractiveGraphException(result.Code);
        return result.Data ?? throw new KernelException("Missing interactive edge data.");
    }

    private static Dictionary<string, string> CreateInteractiveVideoParameters(string id)
    {
        var idType = GetVideoIdType(id, out var videoId);
        if (string.IsNullOrEmpty(idType)) throw new ArgumentOutOfRangeException(nameof(id), "Unrecognized video ID.");
        return new() { [idType == "av" ? "aid" : "bvid"] = videoId };
    }

    private async Task<HttpRequestMessage> CreateInteractiveRequestAsync(string endpoint, Dictionary<string, string> parameters, CancellationToken cancellationToken)
    {
        var useWbi = true;
        try
        {
            await _authenticator.InitializeWbiAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested && _tokenResolver.GetToken() is not { UserId: > 0 })
        {
            // Both endpoints also accept anonymous web requests without WBI keys.
            useWbi = false;
        }

        var request = BiliHttpClient.CreateRequest(HttpMethod.Get, new Uri(endpoint));
        request.Headers.Referrer = new Uri("https://www.bilibili.com/");
        _authenticator.AuthorizeRestRequest(request, parameters, new BiliAuthorizeExecutionSettings
        {
            ApiType = BiliApiType.Web,
            ForceNoToken = true,
            RequireCookie = true,
            NeedRID = useWbi,
        });
        return request;
    }

    public async Task<DashMediaInformation> GetVideoPlayDetailWithRestAsync(MediaIdentifier video, long cid, CancellationToken cancellationToken, string? curLanguage = default)
    {
        var idType = GetVideoIdType(video.Id, out var videoId);
        if (idType == "bv")
        {
            videoId = AvBvConverter.Bv2Av(videoId).ToString();
        }

        var queryParameters = new Dictionary<string, string>
        {
            { "voice_balance", "1" },
            { "fnver", "0" },
            { "cid", cid.ToString() },
            { "fourk", "1" },
            { "fnval", "4048" },
            { "qn", "64" },
            { "oType", "json" },
            { "avid", videoId },
            { "mid", _tokenResolver.GetToken().UserId.ToString() },
        };

        if (!string.IsNullOrEmpty(curLanguage))
        {
            queryParameters.Add("cur_language", curLanguage);
        }

        using var request = BiliHttpClient.CreateRequest(HttpMethod.Get, new Uri(BiliApis.Video.PlayInformation));
        _authenticator.AuthorizeRestRequest(request, queryParameters);
        using var response = await SendPlaybackRequestAsync(request, cancellationToken).ConfigureAwait(false);
        var responseObj = await BiliHttpClient.ParseAsync(response, SourceGenerationContext.Default.BiliDataResponsePlayerInformation).ConfigureAwait(false)
            ?? throw new KernelException("解析视频播放详情失败");
        var info = responseObj.Data?.ToDashMediaInformation(includeAudioLanguages: true, requestedLanguage: curLanguage);
        if (!HasStream(info?.Videos) && !HasStream(info?.Audios)
            && info?.AudioQualities?.Any(quality => HasAddress(quality.Segment)) != true
            && responseObj.Data?.FlvInformation?.Any(item => !string.IsNullOrWhiteSpace(item.Url)
                || item.BackupUrls?.Any(url => !string.IsNullOrWhiteSpace(url)) == true) != true)
        {
            // Consult Web metadata only on an empty response; already-served streams and previews
            // are not blocked merely because access to the full video is restricted.
            var restriction = await GetEmptyVideoRestrictionAsync(videoId, cancellationToken).ConfigureAwait(false);
            if (restriction is { } reason) throw new PlaybackRestrictionException(reason);
        }

        return info;
    }

    private static bool HasStream(IList<DashSegmentInformation>? segments) => segments?.Any(HasAddress) == true;

    private static bool HasAddress(DashSegmentInformation? segment)
        => segment is not null && (!string.IsNullOrWhiteSpace(segment.BaseUrl)
            || segment.BackupUrls?.Any(url => !string.IsNullOrWhiteSpace(url)) == true);

    private async Task<PlaybackRestriction?> GetEmptyVideoRestrictionAsync(string aid, CancellationToken cancellationToken)
    {
        try
        {
            var page = await GetWebVideoPageResponseAsync(aid, cancellationToken).ConfigureAwait(false);
            var video = page.View;
            return PlaybackRestrictionPolicy.FromVideoDetail(video.is_upower_exclusive,
                video.ugc_pay > 0 || video.rights?.ugc_pay > 0 || video.ugc_season?.is_pay_season == true);
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            // Failure to fetch metadata doesn't establish a restriction.
            return null;
        }
    }

    private async Task<HttpResponseMessage> SendPlaybackRequestAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        try
        {
            return await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (KernelException ex)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (PlaybackRestrictionPolicy.FromApiMessage(ex.Message) is { } reason)
                throw new PlaybackRestrictionException(reason);
            throw;
        }
    }

    public async Task<DashMediaInformation> GetVideoPlayDetailWithGrpcAsync(MediaIdentifier video, long cid, CancellationToken cancellationToken)
    {
        var idType = GetVideoIdType(video.Id, out var videoId);
        if (idType == "bv")
        {
            videoId = AvBvConverter.Bv2Av(videoId).ToString();
        }

        var req = new PlayViewReq();
        req.Aid = Convert.ToInt64(videoId);
        req.Cid = cid;
        req.Fnver = 0;
        req.Fnval = 4048;
        req.Fourk = true;
        req.Qn = 112;
        req.PreferCodecType = CodeType.Code264;

        var request = BiliHttpClient.CreateRequest(new Uri(BiliApis.Video.PlayUrl), req);
        _authenticator.AuthorizeGrpcRequest(request);
        var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        var responseObj = await BiliHttpClient.ParseAsync(response, PlayViewReply.Parser).ConfigureAwait(false)
            ?? throw new KernelException("解析视频播放详情失败");

        return responseObj.ToDashMediaInformation();
    }

    public async Task<LivePlayerView> GetLivePageDetailAsync(MediaIdentifier live, CancellationToken cancellationToken)
    {
        var parameters = new Dictionary<string, string>
        {
            { "room_id", live.Id },
            { "device", "phone" },
        };

        var request = BiliHttpClient.CreateRequest(HttpMethod.Get, new Uri(BiliApis.Live.RoomDetail));
        _authenticator.AuthorizeRestRequest(request, parameters);
        var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        var responseObj = await BiliHttpClient.ParseAsync(response, SourceGenerationContext.Default.BiliDataResponseLiveRoomDetailResponse).ConfigureAwait(false)
            ?? throw new KernelException("解析直播间详情失败");
        return responseObj.Data.ToLivePlayerView();
    }

    public async Task<LiveMediaInformation> GetLivePlayDetailAsync(MediaIdentifier live, int quality, bool audioOnly, CancellationToken cancellationToken)
    {
        var parameters = new Dictionary<string, string>
        {
            { "room_id", live.Id },
            { "no_playurl", "0" },
            { "qn", quality.ToString() },
            { "codec", "0,1,2" },
            { "dolby", "5" },
            // Match the web player: SDR, PQ and HLG streams are negotiated separately.
            { "eotf", "0,1,2" },
            { "format", "0,1,2" },
            // No platform entry here: the authenticator adds it, and a second one makes the request fail.
            { "ptype", "8" },
            { "only_audio", audioOnly ? "1" : "0" },
            { "protocol", "0,1" },
            { "mask", "1" },
            { "panorama", "1" },
        };

        var request = BiliHttpClient.CreateRequest(HttpMethod.Get, new Uri(BiliApis.Live.WebPlayInformation));
        _authenticator.AuthorizeRestRequest(request, parameters, new BiliAuthorizeExecutionSettings { NeedCSRF = true, ForceNoToken = true, RequireCookie = true });
        var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        var responseObj = await BiliHttpClient.ParseAsync(response, SourceGenerationContext.Default.BiliDataResponseLiveAppPlayResponse).ConfigureAwait(false)
            ?? throw new KernelException("解析直播播放详情失败");

        return responseObj.Data.ToLiveMediaInformation();
    }

    public async Task<PgcPlayerView> GetPgcPageDetailAsync(string? seasonId, string? episodeId, CancellationToken cancellationToken)
    {
        var parameters = new Dictionary<string, string>
        {
            { "autoplay", "0" },
            { "is_show_all_series", "0" },
        };

        if (!string.IsNullOrEmpty(episodeId))
        {
            parameters.Add("ep_id", episodeId);
        }

        if (!string.IsNullOrEmpty(seasonId))
        {
            parameters.Add("season_id", seasonId);
        }

        var request = BiliHttpClient.CreateRequest(HttpMethod.Get, new Uri(BiliApis.Pgc.SeasonDetail()));
        _authenticator.AuthorizeRestRequest(request, parameters);
        var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        var responseObj = await BiliHttpClient.ParseAsync(response, SourceGenerationContext.Default.BiliDataResponsePgcDetailResponse).ConfigureAwait(false)
            ?? throw new KernelException("解析PGC详情失败");
        return responseObj.Data.ToPgcPlayerView();
    }

    public async Task<DashMediaInformation> GetPgcPlayDetailAsync(string? cid, string? episodeId, string seasonType, CancellationToken cancellationToken)
    {
        var parameters = new Dictionary<string, string>
        {
            { "voice_balance", "1" },
            { "fnver", "0" },
            { "cid", cid.ToString() },
            { "fourk", "1" },
            { "fnval", "4048" },
            { "qn", "64" },
            { "oType", "json" },
            { "module", "bangumi" },
            { "season_type", seasonType },
            { "ep_id", episodeId },
        };

        using var request = BiliHttpClient.CreateRequest(HttpMethod.Get, new Uri(BiliApis.Pgc.PlayInformation()));
        _authenticator.AuthorizeRestRequest(request, parameters, new BiliAuthorizeExecutionSettings { ApiType = BiliApiType.Web });
        using var response = await SendPlaybackRequestAsync(request, cancellationToken).ConfigureAwait(false);
        var responseObj = await BiliHttpClient.ParseAsync(response, SourceGenerationContext.Default.BiliResultResponsePlayerInformation).ConfigureAwait(false)
            ?? throw new KernelException("解析PGC播放详情失败");

        return responseObj.Result?.ToDashMediaInformation();
    }

    public async Task<OnlineViewer> GetOnlineViewerAsync(string aid, string cid, CancellationToken cancellationToken)
    {
        var req = new PlayerOnlineReq
        {
            Aid = Convert.ToInt64(aid),
            Cid = Convert.ToInt64(cid),
            PlayOpen = true
        };
        var request = BiliHttpClient.CreateRequest(new Uri(BiliApis.Video.OnlineViewerCount), req);
        _authenticator.AuthorizeGrpcRequest(request);
        var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        var responseObj = await BiliHttpClient.ParseAsync(response, PlayerOnlineReply.Parser).ConfigureAwait(false)
            ?? throw new KernelException("解析在线观看人数失败");
        return new OnlineViewer(Convert.ToInt32(responseObj.TotalNumber), responseObj.TotalText);
    }

    public async Task ToggleVideoLikeAsync(string aid, bool isLike, CancellationToken cancellationToken)
    {
        var parameters = new Dictionary<string, string>
        {
            { "aid", aid },
            { "like", isLike ? "0" : "1" },
        };

        var request = BiliHttpClient.CreateRequest(HttpMethod.Post, new Uri(BiliApis.Video.Like));
        _authenticator.AuthorizeRestRequest(request, parameters);
        await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
    }

    public async Task CoinVideoAsync(string aid, int number, bool alsoLike, CancellationToken cancellationToken)
    {
        var parameters = new Dictionary<string, string>
        {
            { "aid", aid },
            { "multiply", number.ToString() },
        };

        if (alsoLike)
        {
            parameters.Add("select_like", "1");
        }

        var request = BiliHttpClient.CreateRequest(HttpMethod.Post, new Uri(BiliApis.Video.Coin));
        _authenticator.AuthorizeRestRequest(request, parameters);
        await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
    }

    public async Task FavoriteVideoAsync(string aid, IList<string> favoriteIds, IList<string> unfavoriteIds, bool isVideo, CancellationToken cancellationToken)
    {
        var resourceId = isVideo ? "2" : "24";
        var parameters = new Dictionary<string, string>
        {
            { "resources", $"{aid}:{resourceId}" },
        };

        if (favoriteIds?.Count > 0)
        {
            parameters.Add("add_media_ids", string.Join(",", favoriteIds));
        }

        if (unfavoriteIds?.Count > 0)
        {
            parameters.Add("del_media_ids", string.Join(",", unfavoriteIds));
        }

        var request = BiliHttpClient.CreateRequest(HttpMethod.Post, new Uri(BiliApis.Video.ModifyFavorite));
        _authenticator.AuthorizeRestRequest(request, parameters);
        await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
    }

    public async Task TripleAsync(string aid, CancellationToken cancellationToken)
    {
        var parameters = new Dictionary<string, string>
        {
            { "aid", aid },
        };

        var request = BiliHttpClient.CreateRequest(HttpMethod.Post, new Uri(BiliApis.Video.Triple));
        _authenticator.AuthorizeRestRequest(request, parameters);
        await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
    }

    public async Task ReportProgressAsync(string aid, string cid, int progress, CancellationToken cancellationToken)
    {
        var parameters = new Dictionary<string, string>
        {
            { "aid", aid },
            { "cid", cid },
            { "progress", progress.ToString() },
            { "type", "3" },
        };

        var request = BiliHttpClient.CreateRequest(HttpMethod.Post, new Uri(BiliApis.Video.ProgressReport));
        _authenticator.AuthorizeRestRequest(request, parameters);
        await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
    }

    public async Task ReportProgressAsync(string aid, string cid, string episodeId, string seasonId, int progress, CancellationToken cancellationToken)
    {
        var parameters = new Dictionary<string, string>
        {
            { "aid", aid },
            { "cid", cid },
            { "epid", episodeId },
            { "sid", seasonId },
            { "progress", progress.ToString() },
            { "type", "4" },
            { "sub_type", "1" },
        };

        var request = BiliHttpClient.CreateRequest(HttpMethod.Post, new Uri(BiliApis.Video.ProgressReport));
        _authenticator.AuthorizeRestRequest(request, parameters);
        await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
    }

    public async Task<VideoOperationInformation> GetEpisodeOpeartionInformationAsync(string episodeId, CancellationToken cancellationToken)
    {
        var parameters = new Dictionary<string, string>
        {
            { "ep_id", episodeId },
        };

        var request = BiliHttpClient.CreateRequest(HttpMethod.Get, new Uri(BiliApis.Pgc.EpisodeInteraction));
        _authenticator.AuthorizeRestRequest(request, parameters);
        var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        var responseObj = await BiliHttpClient.ParseAsync(response, SourceGenerationContext.Default.BiliDataResponseEpisodeInteractionResponse).ConfigureAwait(false);
        return new VideoOperationInformation(episodeId, responseObj.Data.IsLike == 1, responseObj.Data.CoinNumber > 0, responseObj.Data.IsFavorite == 1);
    }

    public async Task<ClientWebSocket> EnterLiveRoomAsync(string roomId, CancellationToken cancellationToken)
    {
        var parameters = new Dictionary<string, string>
        {
            { "room_id", roomId },
            { "actionKey", "appkey" },
        };

        var request = BiliHttpClient.CreateRequest(HttpMethod.Post, new Uri(BiliApis.Live.EnterRoom));
        _authenticator.AuthorizeRestRequest(request, parameters);
        await _httpClient.SendAsync(request).ConfigureAwait(false);
        var liveDanmakuInfo = await GetLiveDanmakuInfoAsync(roomId).ConfigureAwait(false);
        var socket = CreateLiveSocket();
        var host = liveDanmakuInfo.HostList.FirstOrDefault()?.Host;
        if (string.IsNullOrEmpty(host))
        {
            throw new KernelException("无法获取直播弹幕服务器地址");
        }

        await socket.ConnectAsync(new Uri($"wss://{host}/sub"), cancellationToken).ConfigureAwait(false);
        if (socket.State != WebSocketState.Open)
        {
            throw new KernelException("连接直播弹幕服务器失败");
        }

        var buvid = await GetBuvidAsync(cancellationToken).ConfigureAwait(false);
        await SendLiveMessageAsync(
            socket,
            new EnterRoomMessage
            {
                roomid = Convert.ToInt32(roomId),
                uid = _tokenResolver.GetToken().UserId,
                buvid = buvid,
                protover = 2,
                key = liveDanmakuInfo.Token,
            },
            7,
            cancellationToken).ConfigureAwait(false);
        await SendLiveHeartBeatAsync(socket, cancellationToken).ConfigureAwait(false);
        return socket;
    }

    public static Task SendLiveHeartBeatAsync(ClientWebSocket socket, CancellationToken cancellationToken)
        => SendLiveMessageAsync(socket, string.Empty, 2, cancellationToken);

    public static async Task SendLiveMessageAsync(ClientWebSocket socket, object data, int action, CancellationToken cancellationToken)
    {
        var msg = data is string str ? str : string.Empty;
        if (data is EnterRoomMessage erm)
        {
            msg = JsonSerializer.Serialize(erm, SourceGenerationContext.Default.EnterRoomMessage);
        }

        var msgData = EncodeLiveData(msg, action);
        await socket.SendAsync(new ArraySegment<byte>(msgData), WebSocketMessageType.Binary, true, cancellationToken).ConfigureAwait(false);
    }

    internal static async Task<IReadOnlyList<LiveMessage>?> GetLiveSocketMessagesAsync(WebSocket socket, CancellationToken cancellationToken)
    {
        if (socket.State != WebSocketState.Open)
        {
            return default;
        }

        var buffer = new byte[4096];
        using var message = new MemoryStream();
        WebSocketReceiveResult result;
        do
        {
            result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), cancellationToken).ConfigureAwait(false);
            if (result.MessageType == WebSocketMessageType.Close)
            {
                return null;
            }

            if (result.Count > MaxLiveSocketMessageSize - message.Length)
            {
                // 不留半条消息给下一次接收，也不继续等超限消息的尾部。
                socket.Abort();
                return null;
            }

            message.Write(buffer, 0, result.Count);
        }
        while (!result.EndOfMessage);

        return result.MessageType == WebSocketMessageType.Binary
            ? ParseLiveData(message.GetBuffer().AsSpan(0, (int)message.Length))
            : null;
    }

    private static IReadOnlyList<LiveMessage>? ParseLiveData(ReadOnlySpan<byte> data)
    {
        var messages = new List<LiveMessage>();
        var expansionBudget = MaxExpandedLiveMessageSize;
        return TryParseLivePackets(data, messages, ref expansionBudget, allowCompression: true) && messages.Count > 0
            ? messages
            : null;
    }

    private static bool TryParseLivePackets(ReadOnlySpan<byte> data, List<LiveMessage> messages, ref int expansionBudget, bool allowCompression)
    {
        while (!data.IsEmpty)
        {
            if (data.Length < LivePacketHeaderLength)
            {
                return false;
            }

            var packetLength = BinaryPrimitives.ReadInt32BigEndian(data);
            var headerLength = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(4));
            if (headerLength < LivePacketHeaderLength || packetLength < headerLength || packetLength > data.Length)
            {
                return false;
            }

            var protocolVersion = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(6));
            var operation = BinaryPrimitives.ReadInt32BigEndian(data.Slice(8));
            var body = data.Slice(headerLength, packetLength - headerLength);
            data = data.Slice(packetLength);
            switch (operation)
            {
                case 8:
                    messages.Add(new LiveMessage(LiveMessageType.ConnectSuccess, "弹幕连接成功"));
                    break;
                case 3:
                    if (body.Length < sizeof(int)) return false;
                    messages.Add(new LiveMessage(LiveMessageType.Online, BinaryPrimitives.ReadInt32BigEndian(body)));
                    break;
                case 5 when protocolVersion == 2:
                    // 压缩容器内仍是带头部的数据包；只接受一层压缩，并共用整个消息的解压额度。
                    if (!allowCompression
                        || DecompressData(body, ref expansionBudget) is not { } expanded
                        || !TryParseLivePackets(expanded, messages, ref expansionBudget, allowCompression: false))
                    {
                        return false;
                    }
                    break;
                case 5 when protocolVersion is 0 or 1:
#if NETSTANDARD2_0
                    var text = Encoding.UTF8.GetString(body.ToArray());
#else
                    var text = Encoding.UTF8.GetString(body);
#endif
                    if (ParseMessage(text) is { } message) messages.Add(message);
                    break;
            }
        }

        return true;
    }

    private static LiveMessage? ParseMessage(string jsonMessage)
    {
        try
        {
#if DEBUG
            Debug.WriteLine(jsonMessage);
#endif
            if (!jsonMessage.EndsWith("}"))
            {
                return default;
            }

            using var doc = JsonDocument.Parse(jsonMessage);
            var obj = doc.RootElement;
            var cmd = obj.GetProperty("cmd").ToString();
            if (cmd.Contains("DANMU_MSG"))
            {
                var msg = new LiveDanmakuMessage();
                if (obj.TryGetProperty("info", out var info) && info.GetArrayLength() != 0)
                {
                    var array = info.EnumerateArray().ToArray();
                    msg.Text = array.ElementAt(1).ToString();
                    if (array[2].GetArrayLength() != 0)
                    {
                        msg.UserName = array[2][1].ToString() + ":";

                        if (Convert.ToInt32(array[2][3].ToString()) == 1)
                        {
                            msg.VipText = "老爷";
                            msg.IsVip = true;
                        }

                        if (Convert.ToInt32(array[2][4].ToString()) == 1)
                        {
                            msg.VipText = "年费老爷";
                            msg.IsVip = false;
                            msg.IsBigVip = true;
                        }

                        if (Convert.ToInt32(array[2][2].ToString()) == 1)
                        {
                            msg.VipText = "房管";
                            msg.IsAdmin = true;
                        }
                    }

                    if (array[3].GetArrayLength() != 0)
                    {
                        msg.MedalName = array[3][1].ToString();
                        msg.MedalLevel = array[3][0].ToString();
                        msg.MedalColor = array[3][4].ToString();
                        msg.HasMedal = true;
                    }

                    if (array[4].GetArrayLength() != 0)
                    {
                        msg.Level = "UL" + array[4][0].ToString();
                        msg.LevelColor = array[4][2].ToString();
                    }

                    if (array[5].GetArrayLength() != 0)
                    {
                        msg.UserTitle = array[5][0].ToString();
                        msg.HasTitle = true;
                    }

                    var danmakuInfo = new LiveDanmakuInformation(msg.Text, msg.ContentColor, msg.UserName, msg.Level, msg.LevelColor, msg.IsAdmin);
                    return new LiveMessage(LiveMessageType.Danmaku, danmakuInfo);
                }
            }
        }
        catch (Exception ex)
        {
            // TODO: 记录错误.
            Debug.WriteLine(ex.Message);
        }

        return default;
    }

    private static string GetVideoIdType(string id, out string newId)
    {
        newId = null;
        if (id.StartsWith("bv", System.StringComparison.InvariantCultureIgnoreCase))
        {
            newId = id;
            return "bv";
        }
        else
        {
            id = id.ToLowerInvariant().Replace("av", string.Empty);
            if (long.TryParse(id, out _))
            {
                newId = id;
                return "av";
            }
        }

        return string.Empty;
    }

    /// <summary>
    /// 对数据进行编码.
    /// </summary>
    /// <param name="msg">文本内容.</param>
    /// <param name="action">2=心跳，7=进房.</param>
    /// <returns>编码后的数据.</returns>
    private static byte[] EncodeLiveData(string msg, int action)
    {
        var data = Encoding.UTF8.GetBytes(msg);

        // 头部长度固定16
        var length = data.Length + 16;
        var buffer = new byte[length];
        using var ms = new MemoryStream(buffer);

        // 数据包长度
        var b = BitConverter.GetBytes(buffer.Length).ToArray();
        Array.Reverse(b);
        ms.Write(b, 0, 4);

        // 数据包头部长度,固定16
        b = BitConverter.GetBytes(16);
        Array.Reverse(b);
        ms.Write(b, 2, 2);

        // 协议版本，0=JSON,1=Int32,2=Buffer
        b = BitConverter.GetBytes(0);
        Array.Reverse(b);
        ms.Write(b, 0, 2);

        // 操作类型
        b = BitConverter.GetBytes(action);
        Array.Reverse(b);
        ms.Write(b, 0, 4);

        // 数据包头部长度,固定1
        b = BitConverter.GetBytes(1);
        Array.Reverse(b);
        ms.Write(b, 0, 4);

        // 数据
        ms.Write(data, 0, data.Length);

        var bytes = ms.ToArray();
        ms.Flush();
        return bytes;
    }

    /// <summary>
    /// 解压直播数据.
    /// </summary>
    private static byte[]? DecompressData(ReadOnlySpan<byte> data, ref int expansionBudget)
    {
        // The server wraps deflate in a two-byte zlib header and a four-byte checksum.
        if (data.Length <= 6) return null;
        try
        {
            using var compressed = new MemoryStream(data.Slice(2, data.Length - 6).ToArray(), writable: false);
            using var stream = new DeflateStream(compressed, CompressionMode.Decompress);
            using var output = new MemoryStream();
            var block = new byte[4096];
            int count;
            while ((count = stream.Read(block, 0, block.Length)) != 0)
            {
                if (count > expansionBudget) return null;
                expansionBudget -= count;
                output.Write(block, 0, count);
            }

            return output.ToArray();
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    private static ClientWebSocket CreateLiveSocket()
    {
        var socket = new ClientWebSocket();
        socket.Options.SetRequestHeader("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/116.0.0.0 Safari/537.36 Edg/116.0.1938.69");
        return socket;
    }

    private async Task<string> GetBuvidAsync(CancellationToken cancellationToken)
    {
        var request = BiliHttpClient.CreateRequest(HttpMethod.Get, new Uri(BiliApis.Account.Buvid));
        _authenticator.AuthorizeRestRequest(request, default, new BiliAuthorizeExecutionSettings { RequireCookie = true });
        var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        var responseObj = await BiliHttpClient.ParseAsync(response, SourceGenerationContext.Default.BiliDataResponseBuvidResponse).ConfigureAwait(false);
        return responseObj.Data.B3;
    }

    private async Task<LiveDanmakuResponse> GetLiveDanmakuInfoAsync(string roomId)
    {
        var queryParameters = new Dictionary<string, string>
        {
            { "id", roomId },
        };

        var request = BiliHttpClient.CreateRequest(HttpMethod.Get, new Uri(BiliApis.Live.WebDanmakuInformation));
        _authenticator.AuthorizeRestRequest(request, queryParameters, new BiliAuthorizeExecutionSettings { RequireCookie = true });
        var response = await _httpClient.SendAsync(request).ConfigureAwait(false);
        var danmakuRes = await BiliHttpClient.ParseAsync(response, SourceGenerationContext.Default.BiliDataResponseLiveDanmakuResponse).ConfigureAwait(false);
        return danmakuRes.Data;
    }

    private async Task<PlayerProgress?> GetWebVideoProgressAsync(string aid, string cid, CancellationToken cancellationToken)
    {
        try
        {
            var queryParameters = new Dictionary<string, string>
            {
                { "aid", aid },
                { "cid", cid },
            };
            var wbiRequest = BiliHttpClient.CreateRequest(HttpMethod.Get, new Uri(BiliApis.Video.PlayerWbi));
            _authenticator.AuthorizeRestRequest(wbiRequest, queryParameters, new BiliAuthorizeExecutionSettings { ApiType = BiliApiType.Web, ForceNoToken = true, RequireCookie = true, NeedRID = true });
            var wbiResponse = await _httpClient.SendAsync(wbiRequest, cancellationToken).ConfigureAwait(false);
            var wbiResponseObj = await BiliHttpClient.ParseAsync(wbiResponse, SourceGenerationContext.Default.BiliDataResponsePlayerWbiResponse).ConfigureAwait(false);
            return wbiResponseObj.Data.ToPlayerProgress();
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex.Message);
        }

        return default;
    }

    private async Task<VideoOperationInformation?> GetWebVideoOperationInformationAsync(string aid, CancellationToken cancellationToken)
    {
        try
        {
            var queryParameters = new Dictionary<string, string>
            {
                { "aid", aid },
            };

            var request = BiliHttpClient.CreateRequest(HttpMethod.Get, new Uri(BiliApis.Video.WebVideoActions));
            _authenticator.AuthorizeRestRequest(request, queryParameters, new BiliAuthorizeExecutionSettings { ApiType = BiliKernel.Models.BiliApiType.Web, ForceNoToken = true, RequireCookie = true, NeedRID = true });
            var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
            var responseObj = await BiliHttpClient.ParseAsync(response, SourceGenerationContext.Default.BiliDataResponseArchiveRelationResponse).ConfigureAwait(false);
            return responseObj.Data.ToVideoOperationInformation(aid);
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex.Message);
        }

        return default;
    }

    private async Task<VideoPageResponse> GetWebVideoPageResponseAsync(string aid, CancellationToken cancellationToken)
    {
        if (aid.StartsWith("bv", StringComparison.OrdinalIgnoreCase))
        {
            aid = AvBvConverter.Bv2Av(aid).ToString();
        }

        var queryParameters = new Dictionary<string, string>
        {
            { "aid", aid },
        };

        var request = BiliHttpClient.CreateRequest(HttpMethod.Get, new Uri(BiliApis.Video.Detail));
        _authenticator.AuthorizeRestRequest(request, queryParameters, new BiliAuthorizeExecutionSettings { ApiType = BiliApiType.Web, ForceNoToken = true, RequireCookie = true, NeedRID = true });
        var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        var responseObj = await BiliHttpClient.ParseAsync(response, SourceGenerationContext.Default.BiliDataResponseVideoPageResponse).ConfigureAwait(false);
        return responseObj.Data;
    }
}
