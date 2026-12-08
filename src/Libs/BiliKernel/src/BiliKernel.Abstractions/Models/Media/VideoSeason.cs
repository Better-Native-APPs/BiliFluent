// Copyright (c) Richasy. All rights reserved.
// Licensed under the MIT License.

namespace Richasy.BiliKernel.Models.Media;

/// <summary>
/// 视频合集.
/// </summary>
public sealed class VideoSeason(
    string id,
    string title,
    IList<VideoInformation> videos,
    string? collectionId = null,
    string? collectionTitle = null,
    string? collectionIntro = null,
    string? collectionCover = null,
    string? collectionOwnerId = null,
    int totalEpisodeCount = 0)
{

    /// <summary>
    /// 合集分节 ID.
    /// </summary>
    public string Id { get; } = id;

    /// <summary>
    /// 分节标题（如“正片”“番外”）.
    /// </summary>
    public string Title { get; } = title;

    /// <summary>
    /// 视频列表.
    /// </summary>
    public IList<VideoInformation> Videos { get; } = videos;

    /// <summary>
    /// 所属合集 ID（ugc_season.id）.
    /// </summary>
    public string? CollectionId { get; } = collectionId;

    /// <summary>
    /// 所属合集名称（ugc_season.title）.
    /// </summary>
    public string? CollectionTitle { get; } = collectionTitle;

    /// <summary>
    /// 所属合集简介（ugc_season.intro）.
    /// </summary>
    public string? CollectionIntro { get; } = collectionIntro;

    /// <summary>
    /// 所属合集封面（ugc_season.cover）.
    /// </summary>
    public string? CollectionCover { get; } = collectionCover;

    /// <summary>
    /// 所属合集创作者 UID（ugc_season.mid）.
    /// </summary>
    public string? CollectionOwnerId { get; } = collectionOwnerId;

    /// <summary>
    /// 所属合集总集数（ugc_season.ep_count）.
    /// </summary>
    public int TotalEpisodeCount { get; } = totalEpisodeCount;

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is VideoSeason season && Id == season.Id;

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(Id);
}
