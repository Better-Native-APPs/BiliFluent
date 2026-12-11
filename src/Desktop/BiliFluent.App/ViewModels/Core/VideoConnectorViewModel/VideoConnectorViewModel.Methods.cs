// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.Models.Constants;
using BiliCopilot.UI.Toolkits;
using BiliCopilot.UI.ViewModels.Components;
using BiliCopilot.UI.ViewModels.Items;
using Humanizer;
using Richasy.BiliKernel.Bili.Authorization;
using Richasy.BiliKernel.Models.Media;
using System.Globalization;

namespace BiliCopilot.UI.ViewModels.Core;

public sealed partial class VideoConnectorViewModel
{
    private void InitializeView(VideoPlayerView view)
    {
        if (view is null)
        {
            return;
        }

        _view = view;
        Cover = view.Information.Identifier.Cover.SourceUri;
        Title = view.Information.Identifier.Title;
        AvId = view.Information.Identifier.Id;
        BvId = view.Information.BvId;
        var token = this.Get<IBiliTokenResolver>().GetToken();
        var currentUserId = token is { UserId: > 0 }
            ? token.UserId.ToString(CultureInfo.InvariantCulture)
            : null;
        IsMyVideo = !string.IsNullOrEmpty(currentUserId) && _view.Information.Publisher.User.Id == currentUserId;
        UpAvatar = view.Information.Publisher.User.Avatar?.Uri;
        UpName = view.Information.Publisher.User.Name;
        var relativeTime = DateTimeOffset.Now - view.Information.PublishTime > TimeSpan.FromDays(90) ? view.Information.PublishTime!.Value.ToString("yyyy-MM-dd HH:mm:ss") : view.Information.PublishTime.Humanize(default, new System.Globalization.CultureInfo("zh-CN"));
        PublishRelativeTime = string.Format(ResourceToolkit.GetLocalizedString(StringNames.AuthorPublishTime), relativeTime);
        var fansCount = view.OwnerCommunity?.FansCount;
        if (fansCount is > 0)
        {
            var fansText = string.Format(
                CultureInfo.CurrentCulture,
                ResourceToolkit.GetLocalizedString(StringNames.FansCountTemplate),
                AppToolkit.FormatCount(fansCount.Value));
            UpMetaText = $"{PublishRelativeTime} · {fansText}";
        }
        else
        {
            UpMetaText = PublishRelativeTime;
        }
        Description = NormalizeDescription(view.Information.GetExtensionIfNotNull<string>(VideoExtensionDataId.Description));
        IsFollow = VideoCollaboratorProjection.IsFollowedRelation(view.OwnerCommunity.Relation);
        InitializeCollaborators(view, currentUserId);
        IsInteractionVideo = view.IsInteractiveVideo;
        Tags = [.. view.Tags];
        InitializeCommunityInformation(view.Information.CommunityInformation);
        IsLiked = view.Operation.IsLiked;
        IsCoined = view.Operation.IsCoined;
        IsFavorited = view.Operation.IsFavorited;
        IsCoinAlsoLike = true;
    }

    private void InitializeCommunityInformation(VideoCommunityInformation info)
    {
        PlayCount = info.PlayCount ?? 0;
        DanmakuCount = info.DanmakuCount ?? 0;
        CommentCount = info.CommentCount ?? 0;
        LikeCount = info.LikeCount ?? 0;
        CoinCount = info.CoinCount ?? 0;
        FavoriteCount = info.FavoriteCount ?? 0;
    }

    private void InitializeSections()
    {
        var generation = _requestGeneration;
        var cancellationToken = _initializationCancellation;
        if (Sections?.Count > 0)
        {
            return;
        }

        if (_snapshot.Playlist is { Count: > 0 } playlist)
        {
            var playlistSection = new VideoPlayerPlaylistSectionDetailViewModel(this, playlist, AvId);
            PlaylistSection = playlistSection;
            var currentIndex = playlistSection.Items.FindIndex(p => p.IsSelected);
            PlaylistSectionHeader = currentIndex >= 0
                ? $"{playlistSection.Title} ({currentIndex + 1}/{playlistSection.Items.Count})"
                : $"{playlistSection.Title} ({playlistSection.Items.Count})";
        }
        else
        {
            PlaylistSection = default;
            PlaylistSectionHeader = default;
        }

        if (!IsInteractionVideo && _view.Parts is { Count: > 1 } parts && _part is not null)
        {
            var partSection = new VideoPlayerPartSectionDetailViewModel(parts, _part.Identifier.Id, p =>
            {
                if (!IsRequestCurrent(generation, cancellationToken) || Parent.IsConnecting || Parent.IsPlaybackClosing)
                {
                    return;
                }

                _snapshot.PreferPart = p;
                _snapshot.StartPosition = 0;
                Parent.InitializeCommand.Execute(_snapshot);
            });
            PartSection = partSection;
            var currentPartIndex = partSection.Parts.FindIndex(p => p.Identifier.Id == _part.Identifier.Id);
            PartSectionHeader = currentPartIndex >= 0
                ? $"{partSection.Title} ({currentPartIndex + 1}/{partSection.Parts.Count})"
                : $"{partSection.Title} ({partSection.Parts.Count})";
        }
        else
        {
            PartSection = default;
            PartSectionHeader = default;
        }

        if (_view.Seasons is { Count: > 0 } seasons)
        {
            var seasonSection = new VideoPlayerSeasonSectionDetailViewModel(this, seasons, AvId);
            SeasonSection = seasonSection;
            var seasonItems = seasonSection.Items;
            var seasonTitle = string.IsNullOrWhiteSpace(seasonSection.SelectedSeason?.Title)
                ? seasonSection.Title
                : $"{seasonSection.Title} · {seasonSection.SelectedSeason.Title}";
            if (seasonItems is { Count: > 0 })
            {
                var currentSeasonIndex = seasonItems.FindIndex(p => p.IsSelected);
                SeasonSectionHeader = currentSeasonIndex >= 0
                    ? $"{seasonTitle} ({currentSeasonIndex + 1}/{seasonItems.Count})"
                    : $"{seasonTitle} ({seasonItems.Count})";
            }
            else
            {
                SeasonSectionHeader = seasonTitle;
            }
        }
        else
        {
            SeasonSection = default;
            SeasonSectionHeader = default;
        }

        var hidden = PlayerSideSectionPolicy.Parse(SettingsToolkit.ReadLocalSetting(SettingNames.HiddenPlayerSideSections, 0));
        var sections = new List<IPlayerSectionDetailViewModel>();
        if (PlayerSideSectionPolicy.IsVisible(hidden, PlayerSideSection.Information))
        {
            sections.Add(new VideoPlayerInfoSectionDetailViewModel(this));
        }

        if (PlayerSideSectionPolicy.IsVisible(hidden, PlayerSideSection.Comments))
        {
            _comments.Initialize(AvId, Richasy.BiliKernel.Models.CommentTargetType.Video, Richasy.BiliKernel.Models.CommentSortType.Hot, cancellationToken);
            sections.Add(_comments);
        }

        if (PlayerSideSectionPolicy.IsVisible(hidden, PlayerSideSection.Related) && _view.Recommends is not null)
        {
            sections.Add(new VideoPlayerRecommendSectionDetailViewModel(this, _view.Recommends));
        }

        Sections = sections;
        if (sections.FirstOrDefault() is { } first)
        {
            SelectSection(first);
        }

        SectionInitialized?.Invoke(this, EventArgs.Empty);
    }

    private void ClearView()
    {
        _view = default;
        _part = default;
        Description = default;
        Tags = default;
        UpAvatar = default;
        UpName = default;
        PublishRelativeTime = default;
        UpMetaText = default;
        IsFollow = false;
        IsJointSubmission = false;
        Collaborators = default;
        CollaboratorCountText = default;
        PlayCount = 0;
        DanmakuCount = 0;
        CommentCount = 0;
        LikeCount = 0;
        CoinCount = 0;
        FavoriteCount = 0;
        OnlineCountText = default;
        IsLiked = false;
        IsCoined = false;
        IsFavorited = false;
        IsCoinAlsoLike = true;
        AvId = default;
        BvId = default;
        FavoriteFolders = default;
        PartSection = default;
        SeasonSection = default;
        PlaylistSection = default;
        PartSectionHeader = default;
        SeasonSectionHeader = default;
        PlaylistSectionHeader = default;
        SelectedSection = default;
        Sections = null;
        SectionInitialized?.Invoke(this, EventArgs.Empty);
    }

    private void InitializeCollaborators(VideoPlayerView view, string? currentUserId)
    {
        var defaultPrimaryRole = ResourceToolkit.GetLocalizedString(StringNames.CollaboratorDefaultRole);
        var entries = VideoCollaboratorProjection.Build(view, currentUserId, defaultPrimaryRole);
        if (entries.Count >= 2)
        {
            Collaborators = entries
                .Select(entry => new VideoCollaboratorItemViewModel(entry, OpenCollaboratorSpace, ToggleCollaboratorFollowAsync))
                .ToList();
            IsJointSubmission = true;
            CollaboratorCountText = string.Format(
                CultureInfo.CurrentCulture,
                ResourceToolkit.GetLocalizedString(StringNames.JointSubmissionCountTemplate),
                Collaborators.Count);
        }
        else
        {
            Collaborators = default;
            IsJointSubmission = false;
            CollaboratorCountText = default;
        }
    }

    private static string NormalizeDescription(string? rawDescription)
        => string.IsNullOrWhiteSpace(rawDescription) || rawDescription.Trim() == "-"
            ? string.Empty
            : rawDescription.Trim();

    private string GetWebLink()
    {
        var bvid = string.IsNullOrWhiteSpace(BvId) ? _view?.Information?.BvId : BvId;
        if (!string.IsNullOrWhiteSpace(bvid))
        {
            return $"https://www.bilibili.com/video/{bvid.Trim()}";
        }

        return $"https://www.bilibili.com/video/av{_view.Information.Identifier.Id}";
    }
}
