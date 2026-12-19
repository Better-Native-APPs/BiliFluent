// Copyright (c) Richasy. All rights reserved.
// Licensed under the MIT License.

using Bilibili.App.Playurl.V1;
using Bilibili.App.View.V1;
using Richasy.BiliKernel.Adapters;
using Richasy.BiliKernel.Models;
using Richasy.BiliKernel.Models.Base;
using Richasy.BiliKernel.Models.Media;
using Richasy.BiliKernel.Models.User;
using Richasy.BiliKernel.Services.Media.Core.Models;
using RestDashItem = Richasy.BiliKernel.Services.Media.Core.Models.DashItem;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Richasy.BiliKernel.Services.Media.Core;

internal static class VideoAdapter
{
    public static VideoInformation ToVideoInformation(this CuratedPlaylistVideo video)
    {
        var identifier = new MediaIdentifier(video.AvId.ToString(), video.Title, video.Cover.ToVideoCover());
        var publisher = video.Owner.ToPublisherProfile();
        var communityInfo = video.Stat.ToVideoCommunityInformation();
        var publishTime = DateTimeOffset.FromUnixTimeSeconds(video.PublishTime ?? 0).ToLocalTime();
        var info = new VideoInformation(
            identifier,
            publisher,
            video.Duration,
            video.BvId,
            publishTime,
            communityInformation: communityInfo);
        info.AddExtensionIfNotNull(VideoExtensionDataId.Cid, video.Cid);
        info.AddExtensionIfNotNull(VideoExtensionDataId.MediaType, MediaType.Video);
        info.AddExtensionIfNotNull(VideoExtensionDataId.RecommendReason, video.RecommendReason?.Content);

        return info;
    }

    public static VideoInformation ToVideoInformation(this RecommendCard card)
    {
        var id = card.VideoId.ToString(CultureInfo.InvariantCulture);
        var identifier = new MediaIdentifier(id, card.Title, card.Cover.ToVideoCover());
        var publisher = new PublisherInfo { Publisher = card.Args?.UpName ?? string.Empty, UserId = card.Args?.UpId ?? card.Args?.UpMid ?? 0 };
        var communityInfo = new VideoCommunityInformation(id,
            string.IsNullOrEmpty(card.PlayCountText) ? null : card.PlayCountText.ToCountNumber(),
            string.IsNullOrEmpty(card.DanmakuCountText) ? null : card.DanmakuCountText.ToCountNumber());
        var duration = card.PlayerArgs?.Duration ?? (string.IsNullOrEmpty(card.DurationText) ? (int?)null : card.DurationText.ToDurationSeconds());
        var info = new VideoInformation(
            identifier,
            publisher.ToPublisherProfile(),
            duration,
            communityInformation: communityInfo);

        var flyoutItems = (card.OverflowFlyout ?? Array.Empty<OverflowFlyoutItem>()).Where(p => p.Reasons != null).Select(p => new VideoOverflowFlyoutItem
        {
            Id = p.Type,
            Title = p.Title,
            Options = p.Reasons!.Where(r => r.Id.HasValue).GroupBy(r => r.Id.GetValueOrDefault())
                .ToDictionary(r => r.Key.ToString(CultureInfo.InvariantCulture), r => r.First().Name ?? string.Empty),
        }).ToList();

        info.AddExtensionIfNotNull(VideoExtensionDataId.Cid, card.PlayerArgs?.Cid);
        info.AddExtensionIfNotNull(VideoExtensionDataId.MediaType, MediaType.Video);
        info.AddExtensionIfNotNull(VideoExtensionDataId.RecommendReason, string.IsNullOrEmpty(card.RecommendReason) ? card.RecommendReasonStyle?.Text : card.RecommendReason);
        info.AddExtensionIfNotNull(VideoExtensionDataId.TagId, card.Args?.TagId);
        info.AddExtensionIfNotNull(VideoExtensionDataId.TagName, card.Args?.TagName);
        if (flyoutItems.Count > 0)
        {
            info.AddExtensionIfNotNull(VideoExtensionDataId.OverflowFlyout, new VideoOverflowFlyout { Items = flyoutItems });
        }

        return info;
    }

    public static VideoInformation ToVideoInformation(this Bilibili.App.Card.V1.Card card)
    {
        var v5 = card.SmallCoverV5;
        var baseCard = v5.Base;
        var shareInfo = baseCard.ThreePointV4.SharePlane;
        var title = baseCard.Title;
        var id = shareInfo.Aid.ToString();
        var bvId = shareInfo.Bvid;
        var publisherInfo = new PublisherInfo { Publisher = shareInfo.Author, UserId = shareInfo.AuthorId };
        var description = shareInfo.Desc;

        var cover = baseCard.Cover.ToVideoCover();
        var highlight = v5.RcmdReasonStyle?.Text ?? string.Empty;
        var duration = v5.CoverRightText1.ToDurationSeconds();
        var identifier = new MediaIdentifier(id, title, cover);
        var publishTimeText = v5.RightDesc2.Split('·').Last().Trim();

        var playCount = baseCard.ThreePointV4.SharePlane.PlayNumber.ToCountNumber("次");
        var communityInfo = new VideoCommunityInformation(id, playCount);

        var info = new VideoInformation(
            identifier,
            publisherInfo.ToPublisherProfile(),
            duration,
            bvId,
            communityInformation: communityInfo);
        info.AddExtensionIfNotNull(VideoExtensionDataId.Subtitle, publishTimeText);
        info.AddExtensionIfNotNull(VideoExtensionDataId.Description, description);
        info.AddExtensionIfNotNull(VideoExtensionDataId.MediaType, MediaType.Video);
        info.AddExtensionIfNotNull(VideoExtensionDataId.RecommendReason, highlight);
        info.AddExtensionIfNotNull(VideoExtensionDataId.Cid, shareInfo.FirstCid);

        return info;
    }

    public static VideoInformation ToVideoInformation(this Bilibili.App.Show.Rank.V1.Item item)
    {
        var id = item.Param;
        var title = item.Title;
        var duration = item.Duration;
        var publishTime = DateTimeOffset.FromUnixTimeSeconds(item.PubDate).ToLocalTime();

        var user = new PublisherInfo { UserId = item.Mid, Publisher = item.Name, PublisherAvatar = item.Face }.ToPublisherProfile();
        var cover = item.Cover.ToVideoCover();
        var communityInfo = new VideoCommunityInformation(
            item.Param,
            item.Play,
            item.Danmaku,
            item.Like,
            item.Favourite,
            commentCount: item.Reply);

        var identifier = new MediaIdentifier(id, title, cover);
        var info = new VideoInformation(
            identifier,
            user,
            duration,
            publishTime: publishTime,
            communityInformation: communityInfo);
        info.AddExtensionIfNotNull(VideoExtensionDataId.Cid, item.Cid);
        info.AddExtensionIfNotNull(VideoExtensionDataId.MediaType, MediaType.Video);
        info.AddExtensionIfNotNull(VideoExtensionDataId.TagId, item.Rid);
        info.AddExtensionIfNotNull(VideoExtensionDataId.TagName, item.Rname);
        return info;
    }

    public static VideoInformation ToVideoInformation(this PartitionVideo video)
    {
        var identifier = new MediaIdentifier(video.Parameter, video.Title, video.Cover.ToVideoCover());
        var communityInfo = new VideoCommunityInformation(video.Parameter, video.PlayCount, video.DanmakuCount, video.LikeCount, favoriteCount: video.FavouriteCount, commentCount: video.ReplyCount);
        var publishTime = DateTimeOffset.FromUnixTimeSeconds(video.PublishDateTime ?? 0).ToLocalTime();
        var info = new VideoInformation(
            identifier,
            default,
            video.Duration,
            publishTime: publishTime,
            communityInformation: communityInfo);
        info.AddExtensionIfNotNull(VideoExtensionDataId.Subtitle, video.Publisher);
        info.AddExtensionIfNotNull(VideoExtensionDataId.TagName, video.PartitionName);
        info.AddExtensionIfNotNull(VideoExtensionDataId.MediaType, MediaType.Video);
        return info;
    }

    public static VideoInformation ToVideoInformation(this ViewReply reply)
    {
        var archive = reply.Arc;
        var identifier = new MediaIdentifier(archive.Aid.ToString(), archive.Title, archive.Pic.ToVideoCover());
        var communityInfo = new VideoCommunityInformation(archive.Aid.ToString(), archive.Stat.View, archive.Stat.Danmaku, archive.Stat.Like, archive.Stat.Fav, archive.Stat.Coin, archive.Stat.Reply, archive.Stat.Share);
        var publishTime = DateTimeOffset.FromUnixTimeSeconds(archive.Pubdate).ToLocalTime();
        var author = archive.Author.ToPublisherProfile();
        var desc = archive.Desc;
        var isOriginal = archive.Copyright == 1;
        var validStaff = reply.Staff?.Where(p => p is not null && p.Mid > 0).ToList();
        var collaborators = validStaff is { Count: > 0 }
            ? validStaff.Select(p => p.ToPublisherProfile()).ToList()
            : default;
        var createTime = DateTimeOffset.FromUnixTimeSeconds(archive.Ctime).ToLocalTime();
        var videoInfo = new VideoInformation(identifier, author, archive.Duration, reply.Bvid, publishTime, collaborators, communityInfo);
        if (validStaff is { Count: > 0 })
        {
            var collaboratorRelations = new Dictionary<string, UserRelationStatus>(StringComparer.Ordinal);
            foreach (var staff in validStaff)
            {
                var staffId = staff.Mid.ToString(CultureInfo.InvariantCulture);
                if (!collaboratorRelations.ContainsKey(staffId))
                {
                    collaboratorRelations.Add(
                        staffId,
                        staff.Attention == 1 ? UserRelationStatus.Following : UserRelationStatus.Unfollow);
                }
            }

            if (collaboratorRelations.Count > 0)
            {
                videoInfo.AddExtensionIfNotNull<IReadOnlyDictionary<string, UserRelationStatus>>(
                    VideoExtensionDataId.CollaboratorRelations,
                    collaboratorRelations);
            }
        }

        videoInfo.AddExtensionIfNotNull(VideoExtensionDataId.TagName, archive.Tag);
        videoInfo.AddExtensionIfNotNull(VideoExtensionDataId.Description, desc);
        videoInfo.AddExtensionIfNotNull(VideoExtensionDataId.MediaType, MediaType.Video);
        videoInfo.AddExtensionIfNotNull(VideoExtensionDataId.Cid, archive.FirstCid);
        videoInfo.AddExtensionIfNotNull(VideoExtensionDataId.CreateTime, createTime);
        videoInfo.AddExtensionIfNotNull(VideoExtensionDataId.IsOriginal, isOriginal);
        return videoInfo;
    }

    public static VideoInformation ToVideoInformation(this Relate relate)
    {
        var title = relate.Title;
        var identifier = new MediaIdentifier(relate.Aid.ToString(), title, relate.Pic.ToVideoCover());
        var desc = relate.Desc;
        var publisher = relate.Author.ToPublisherProfile();
        var communityInfo = new VideoCommunityInformation(relate.Aid.ToString(), relate.Stat.View, relate.Stat.Danmaku, relate.Stat.Like, relate.Stat.Fav, relate.Stat.Coin, relate.Stat.Reply, relate.Stat.Share);
        var info = new VideoInformation(identifier, publisher, relate.Duration, communityInformation: communityInfo);
        info.AddExtensionIfNotNull(VideoExtensionDataId.Description, desc);
        info.AddExtensionIfNotNull(VideoExtensionDataId.Cid, relate.Cid);
        info.AddExtensionIfNotNull(VideoExtensionDataId.MediaType, MediaType.Video);
        info.AddExtensionIfNotNull(VideoExtensionDataId.TagName, relate.TagName);
        return info;
    }

    public static VideoInformation ToVideoInformation(this Episode episode)
    {
        var id = episode.Aid.ToString();
        var cid = episode.Cid;
        var title = Regex.Replace(episode.Title, "<[^>]+>", string.Empty);
        var duration = episode.Page.Duration;
        var publisher = episode.Author.ToPublisherProfile();
        var communityInfo = new VideoCommunityInformation(id, episode.Stat.View, episode.Stat.Danmaku, episode.Stat.Like, episode.Stat.Fav, episode.Stat.Coin, episode.Stat.Reply, episode.Stat.Share);
        var cover = episode.Cover.ToVideoCover();
        var identifier = new MediaIdentifier(id, title, cover);
        var info = new VideoInformation(identifier, publisher, duration, communityInformation: communityInfo);
        info.AddExtensionIfNotNull(VideoExtensionDataId.Cid, cid);
        info.AddExtensionIfNotNull(VideoExtensionDataId.MediaType, MediaType.Video);
        return info;
    }

    public static VideoInformation ToVideoInformation(this VideoPageVideo video)
    {
        var title = video.title;
        var id = video.aid.ToString();
        var bvid = video.bvid;
        var duration = video.duration;
        var cover = video.pic.ToVideoCover();
        var publisher = video.owner.ToPublisherProfile();
        var collaborators = video.staff?.Where(p => p is not null && p.mid > 0).Select(p => p.ToPublisherProfile()).ToList();
        if (collaborators?.Count == 0)
        {
            collaborators = default;
        }

        var desc = video.desc;
        var publishTime = DateTimeOffset.FromUnixTimeSeconds(video.pubdate).ToLocalTime();
        var communityInfo = video.stat.ToVideoCommunityInformation();
        var identifier = new MediaIdentifier(id, title, cover);
        var info = new VideoInformation(identifier, publisher, duration, bvid, publishTime, collaborators, communityInfo);
        info.AddExtensionIfNotNull(VideoExtensionDataId.Description, desc);
        info.AddExtensionIfNotNull(VideoExtensionDataId.MediaType, MediaType.Video);
        info.AddExtensionIfNotNull(VideoExtensionDataId.Cid, video.cid);
        return info;
    }

    public static VideoInformation ToVideoInformation(this VideoEpisode episode)
    {
        var id = episode.aid.ToString();
        var cid = episode.cid.ToString();
        var title = Regex.Replace(episode.title, "<[^>]+>", string.Empty);
        var duration = episode.arc.duration;
        var communityInfo = episode.arc.stat.ToVideoCommunityInformation();
        var cover = episode.arc.pic?.ToVideoCover();
        var time = DateTimeOffset.FromUnixTimeSeconds(episode.arc.pubdate).ToLocalTime();
        var identifier = new MediaIdentifier(id, title, cover);
        var info = new VideoInformation(identifier, default, duration, publishTime: time, communityInformation: communityInfo);
        info.AddExtensionIfNotNull(VideoExtensionDataId.Cid, episode.cid);
        info.AddExtensionIfNotNull(VideoExtensionDataId.MediaType, MediaType.Video);
        return info;
    }

    public static VideoInformation ToVideoInformation(this VideoPageRelated video)
    {
        var id = video.aid.ToString();
        var title = video.title;
        var duration = video.duration;
        var cover = video.pic.ToVideoCover();
        var publishTime = DateTimeOffset.FromUnixTimeSeconds(video.pubdate).ToLocalTime();
        var publisher = video.owner.ToPublisherProfile();
        var communityInfo = video.stat.ToVideoCommunityInformation();
        var identifier = new MediaIdentifier(id, title, cover);
        var info = new VideoInformation(identifier, publisher, duration, video.bvid, publishTime, communityInformation: communityInfo);
        info.AddExtensionIfNotNull(VideoExtensionDataId.MediaType, MediaType.Video);
        info.AddExtensionIfNotNull(VideoExtensionDataId.Description, video.desc);
        info.AddExtensionIfNotNull(VideoExtensionDataId.Cid, video.cid);
        info.AddExtensionIfNotNull(VideoExtensionDataId.TagId, video.tid);
        info.AddExtensionIfNotNull(VideoExtensionDataId.TagName, video.tname);
        info.AddExtensionIfNotNull(VideoExtensionDataId.FirstFrame, video.first_frame);
        info.AddExtensionIfNotNull(VideoExtensionDataId.IsOriginal, video.copyright == 1);
        info.AddExtensionIfNotNull(VideoExtensionDataId.PublishLocation, video.pub_location);
        info.AddExtensionIfNotNull(VideoExtensionDataId.ShortLink, video.short_link_v2);
        return info;
    }

    public static VideoPart ToVideoPart(this ViewPage data)
    {
        var identifier = new MediaIdentifier(data.Page.Cid.ToString(), data.Page.Part, data.Page.FirstFrame?.ToVideoCover());
        var duration = data.Page.Duration;
        return new VideoPart(identifier, data.Page.Page_, Convert.ToInt32(duration));
    }

    public static VideoPart ToVideoPart(this VideoPagePart part)
    {
        var identifier = new MediaIdentifier(part.cid.ToString(), part.part, part.first_frame?.ToImage());
        var duration = part.duration;
        return new VideoPart(identifier, part.page, duration);
    }

    public static VideoCommunityInformation ToVideoCommunityInformation(this VideoStatusInfo statusInfo)
        => new VideoCommunityInformation(
            statusInfo.Aid.ToString(),
            statusInfo.PlayCount,
            statusInfo.DanmakuCount,
            statusInfo.LikeCount,
            favoriteCount: statusInfo.FavoriteCount,
            coinCount: statusInfo.CoinCount,
            commentCount: statusInfo.ReplyCount);

    public static InteractiveVideoSnapshot ToInteractiveVideoSnapshot(this Interaction interaction)
    {
        if (interaction is null)
        {
            return default;
        }

        var partId = interaction.HistoryNode?.Cid.ToString();
        var nodeId = interaction.HistoryNode?.NodeId.ToString();
        var graphVersion = interaction.GraphVersion.ToString();

        return new InteractiveVideoSnapshot(graphVersion, partId, nodeId);
    }

    public static Partition ToPartition(this VideoPartition partition)
    {
        var id = partition.Tid.ToString();
        var name = partition.Name;
        var logo = string.IsNullOrEmpty(partition.Logo) || !partition.Logo.StartsWith("http")
            ? null
            : partition.Logo.ToImage();
        var children = partition.Children?.Select(p => p.ToPartition()).ToList();
        if (children?.Count > 0)
        {
            children.ForEach(p => p.ParentId = id);
        }

        return new Partition(id, name, logo, children);
    }

    public static VideoSeason ToVideoSeason(this Section section)
    {
        var id = section.Id.ToString();
        var title = section.Title;
        var videos = section.Episodes.Select(p => p.ToVideoInformation()).ToList();
        return new VideoSeason(id, title, videos);
    }

    public static VideoSeason ToVideoSeason(this VideoPageSection section, Models.UgcSeason? parentSeason = null)
    {
        var id = section.id.ToString();
        var title = section.title;
        var videos = section.episodes.Select(p => p.ToVideoInformation()).ToList();
        return new VideoSeason(
            id,
            title,
            videos,
            collectionId: parentSeason is { id: > 0 } ? parentSeason.id.ToString() : null,
            collectionTitle: string.IsNullOrWhiteSpace(parentSeason?.title) ? null : parentSeason.title.Trim(),
            collectionIntro: string.IsNullOrWhiteSpace(parentSeason?.intro) ? null : parentSeason.intro.Trim(),
            collectionCover: string.IsNullOrWhiteSpace(parentSeason?.cover) ? null : parentSeason.cover.Trim(),
            collectionOwnerId: parentSeason is { mid: > 0 } ? parentSeason.mid.ToString() : null,
            totalEpisodeCount: parentSeason?.ep_count ?? 0);
    }

    public static PlayerProgress ToPlayerProgress(this ViewReply reply)
    {
        // 当历史记录为空，或者当前视频为交互视频时（交互视频按照节点记录历史），返回 null.
        if (reply.History == null || reply.Interaction != null)
        {
            return null;
        }

        var history = reply.History;
        var status = history.Progress switch
        {
            -1 => PlayerProgressStatus.Finish,
            <= 0 => PlayerProgressStatus.NotStarted,
            _ => PlayerProgressStatus.Playing,
        };

        var progress = status == PlayerProgressStatus.Playing ? history.Progress : 0;
        var id = history.Cid.ToString(CultureInfo.InvariantCulture);
        return new PlayerProgress(progress, status, id);
    }

    public static PlayerProgress ToPlayerProgress(this PlayerWbiResponse response)
    {
        var status = response.last_play_time switch
        {
            -1 => PlayerProgressStatus.Finish,
            <= 0 => PlayerProgressStatus.NotStarted,
            _ => PlayerProgressStatus.Playing,
        };

        var progress = status == PlayerProgressStatus.Playing ? response.last_play_time / 1000d : 0d;
        var id = response.last_play_cid.ToString(CultureInfo.InvariantCulture);
        return new PlayerProgress(progress, status, id);
    }

    public static VideoOperationInformation ToVideoOperationInformation(this ViewReply reply)
    {
        var reqUser = reply.ReqUser;
        var isLiked = reqUser.Like == 1;
        var isCoined = reqUser.Coin > 0;
        var isFavorited = reqUser.Favorite == 1;
        return new VideoOperationInformation(
            reply.Arc.Aid.ToString(),
            isLiked,
            isCoined,
            isFavorited,
            reqUser.Attention > 0);
    }

    public static VideoOperationInformation ToVideoOperationInformation(this ArchiveRelationResponse response, string aid)
    {
        return new VideoOperationInformation(
            aid,
            response.like,
            response.coin > 0,
            response.favorite,
            response.attention);
    }

    public static VideoPlayerView ToVideoPlayerView(this ViewReply reply, IList<VideoSeason>? seasons)
    {
        var vinfo = reply.ToVideoInformation();
        var userCommunity = reply.ToUserCommunityInformation();
        var parts = reply.Pages?.Select(p => p.ToVideoPart()).ToList();
        var interaction = reply.Interaction.ToInteractiveVideoSnapshot();
        var operation = reply.ToVideoOperationInformation();
        var recommends = reply.Relates?.Where(p => p.Goto == "av").Select(p => p.ToVideoInformation()).ToList();
        var history = reply.ToPlayerProgress();
        var tags = reply.Tag.Select(p => new BiliTag(p.Id.ToString(), p.Name)).ToList();
        var ratio = BasicExtensions.CalcVideoAspectRatio(Convert.ToInt32(reply.Arc.Dimension.Width), Convert.ToInt32(reply.Arc.Dimension.Height));
        var isInteraction = reply.Interaction != null;
        return new VideoPlayerView(vinfo, userCommunity, parts, seasons, recommends, tags, history, interaction, operation, ratio, isInteraction);
    }

    public static VideoPlayerView ToVideoPlayerView(this VideoPageResponse response, PlayerProgress? progress, VideoOperationInformation? operation)
    {
        var vinfo = response.View.ToVideoInformation();
        var userCommunity = response.Card.ToUserCommunityInformation();
        var parts = response.View.pages?.Select(p => p.ToVideoPart()).ToList();
        var ugcSeason = response.View.ugc_season;
        var seasons = ugcSeason?.sections?.Select(p => p.ToVideoSeason(ugcSeason)).ToList();
        var recommends = response.Related?.Select(p => p.ToVideoInformation()).ToList();
        var tags = response.Tags?.Select(p => new BiliTag(p.tag_id.ToString(), p.tag_name)).ToList();
        var ratio = BasicExtensions.CalcVideoAspectRatio(response.View.dimension.width, response.View.dimension.height);
        var isInteraction = response.View.rights.is_stein_gate == 1;
        return new VideoPlayerView(vinfo, userCommunity, parts, seasons, recommends, tags, progress, operation: operation, aspectRatio: ratio, isInteractionVideo: isInteraction);
    }

    public static DashMediaInformation ToDashMediaInformation(this PlayViewReply reply)
    {
        if (reply.VideoInfo is null)
        {
            return default;
        }

        var info = reply.VideoInfo;
        var videoStreams = info.StreamList?.ToList();
        var audioStreams = info.DashAudio?.ToList();
        var videos = new List<DashSegmentInformation>();
        var audios = new List<DashSegmentInformation>();
        var formats = new List<PlayerFormatInformation>();

        if (videoStreams is not null)
        {
            foreach (var video in videoStreams)
            {
                if (video.DashVideo is null)
                {
                    continue;
                }

                var seg = new DashSegmentInformation(
                    video.StreamInfo.Quality.ToString(),
                    video.DashVideo.BaseUrl,
                    default,
                    default,
                    video.DashVideo.Codecid.ToString(),
                    video.DashVideo.Width,
                    video.DashVideo.Height,
                    default,
                    default,
                    video.DashVideo.BackupUrl.ToList()) { FrameRate = video.DashVideo.FrameRate };
                var format = new PlayerFormatInformation(
                    Convert.ToInt32(video.StreamInfo.Quality),
                    video.StreamInfo.Description,
                    video.StreamInfo.NeedVip,
                    video.StreamInfo.NeedLogin);
                videos.Add(seg);
                formats.Add(format);
            }
        }

        if (audioStreams is not null)
        {
            foreach (var audio in audioStreams)
            {
                var seg = new DashSegmentInformation(
                    audio.Id.ToString(),
                    audio.BaseUrl,
                    default,
                    default,
                    audio.Codecid.ToString(),
                    default,
                    default,
                    default,
                    default,
                    audio.BackupUrl.ToList());

                audios.Add(seg);
            }
        }

        if (videos.Count == 0)
        {
            videos = default;
        }

        if (audios.Count == 0)
        {
            audios = default;
        }

        return new DashMediaInformation(videos, audios, formats)
        {
            AudioLoudness = info.Volume is { } volume ? new(
                volume.MeasuredI, volume.MeasuredLra, volume.MeasuredTp, volume.MeasuredThreshold,
                volume.TargetOffset, volume.TargetI, volume.TargetTp,
                ParseLoudnessTarget(volume.MultiSceneArgs.TryGetValue("normal_target_i", out var normal) ? normal : null),
                ParseLoudnessTarget(volume.MultiSceneArgs.TryGetValue("high_dynamic_target_i", out var highDynamic) ? highDynamic : null),
                ParseLoudnessTarget(volume.MultiSceneArgs.TryGetValue("undersized_target_i", out var undersized) ? undersized : null)) : null,
        };
    }

    public static DashMediaInformation ToDashMediaInformation(this PlayerInformation information, bool includeAudioLanguages = false, string? requestedLanguage = default)
    {
        var dash = information.VideoInformation;
        if (dash == null)
        {
            return default;
        }

        var videos = new List<DashSegmentInformation>();
        var audios = new List<DashSegmentInformation>();
        var formats = new List<PlayerFormatInformation>();
        var audioQualities = new List<AudioQualityInformation>();

        if (dash.Video?.Count > 0)
        {
            foreach (var video in dash.Video)
            {
                videos.Add(ToDashSegmentInformation(video));
            }
        }

        if (dash.Audio?.Count > 0)
        {
            foreach (var audio in dash.Audio)
            {
                var seg = ToDashSegmentInformation(audio);
                audios.Add(seg);
                audioQualities.Add(new AudioQualityInformation($"std:{seg.Id}", AudioQualityKind.Standard, needVip: audio.NeedVip ?? false, segment: seg));
            }
        }

        if (dash.Dolby?.Audio?.Count > 0)
        {
            foreach (var audio in dash.Dolby.Audio)
            {
                if (audio == null)
                {
                    continue;
                }

                var seg = ToDashSegmentInformation(audio);
                audioQualities.Add(new AudioQualityInformation($"dolby:{seg.Id}", AudioQualityKind.Dolby, needVip: audio.NeedVip ?? dash.Dolby.NeedVip ?? false, segment: seg));
            }
        }

        if (dash.Flac?.Audio is { } flacAudio)
        {
            var seg = ToDashSegmentInformation(flacAudio);
            audioQualities.Add(new AudioQualityInformation($"hires:{seg.Id}", AudioQualityKind.HiRes, needVip: flacAudio.NeedVip ?? dash.Flac.NeedVip ?? false, segment: seg));
        }

        // The original audio always comes first. Languages are listed only as the API names them;
        // nothing is derived from the streams.
        var audioLanguages = new List<AudioLanguageInformation> { new(AudioLanguageInformation.OriginalId) };
        var languageGroupTitle = default(string);
        if (includeAudioLanguages && information.Language is { Support: not false, Items: { } languageItems } languageInfo)
        {
            languageGroupTitle = string.IsNullOrWhiteSpace(languageInfo.ListTitle) ? default : languageInfo.ListTitle;
            var servedLanguage = AudioLanguageInformation.MatchesCode(requestedLanguage, information.CurrentLanguage) ? requestedLanguage : default;
            foreach (var language in languageItems)
            {
                if (string.IsNullOrWhiteSpace(language?.Language) || audioLanguages.Any(p => p.Id == language.Language))
                {
                    continue;
                }

                // The API has no AI flag of its own. Production type 2 is its AI dubbing ("AI 原声翻译"),
                // which the official web player marks with an AI tag.
                audioLanguages.Add(new AudioLanguageInformation(
                    language.Language,
                    language.Title,
                    isAI: language.ProductionType == 2,
                    needVip: language.NeedVip ?? false,
                    hasAudio: language.Language == servedLanguage,
                    productionType: language.ProductionType));
            }
        }

        if (information.SupportFormats?.Count > 0)
        {
            foreach (var format in information.SupportFormats)
            {
                var playerFormat = new PlayerFormatInformation(
                    format.Quality,
                    format.Description,
                    needVip: format.Quality >= 112,
                    needLogin: format.Quality >= 80);

                formats.Add(playerFormat);
            }
        }

        if (videos.Count == 0)
        {
            videos = default;
        }

        if (audios.Count == 0)
        {
            audios = default;
        }

        return new DashMediaInformation(
            videos,
            audios,
            formats,
            information.Duration,
            audioQualities.Count > 0 ? audioQualities : default,
            information.CurrentLanguage,
            audioLanguages,
            languageGroupTitle)
        {
            AudioLoudness = information.Volume is { } volume ? new(
                volume.MeasuredLoudness, volume.MeasuredLra, volume.MeasuredTruePeak, volume.MeasuredThreshold,
                volume.TargetOffset, volume.TargetLoudness, volume.TargetTruePeak,
                ParseLoudnessTarget(volume.MultiSceneArgs?.NormalTargetLoudness),
                ParseLoudnessTarget(volume.MultiSceneArgs?.HighDynamicTargetLoudness),
                ParseLoudnessTarget(volume.MultiSceneArgs?.UndersizedTargetLoudness)) : null,
        };
    }

    private static double? ParseLoudnessTarget(string? value)
        => double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var target)
            && !double.IsNaN(target) && !double.IsInfinity(target) ? target : null;

    private static DashSegmentInformation ToDashSegmentInformation(RestDashItem item)
        => new(
            item.Id.ToString(),
            item.BaseUrl ?? string.Empty,
            item.BandWidth,
            item.MimeType ?? string.Empty,
            item.Codecs ?? string.Empty,
            item.Width,
            item.Height,
            item.SegmentBase?.Initialization ?? string.Empty,
            item.SegmentBase?.IndexRange ?? string.Empty,
            item.BackupUrl,
            item.CodecId) { FrameRate = item.FrameRate };
}
