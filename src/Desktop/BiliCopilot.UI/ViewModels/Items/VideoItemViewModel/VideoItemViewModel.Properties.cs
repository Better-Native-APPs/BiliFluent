// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.Models.Constants;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BiliCopilot.UI.ViewModels.Items;

/// <summary>
/// 视频项视图模型.
/// </summary>
public sealed partial class VideoItemViewModel
{
    /// <summary>
    /// 样式.
    /// </summary>
    public VideoCardStyle Style { get; }

    /// <summary>
    /// 标题.
    /// </summary>
    [ObservableProperty]
    public partial string? Title { get; set; }

    /// <summary>
    /// 副标题.
    /// </summary>
    public string? Subtitle { get; init; }

    /// <summary>
    /// 封面.
    /// </summary>
    [ObservableProperty]
    public partial Uri? Cover { get; set; }

    /// <summary>
    /// 作者.
    /// </summary>
    [ObservableProperty]
    public partial string? Author { get; set; }

    /// <summary>
    /// 视频时长.
    /// </summary>
    public string? Duration { get; init; }

    /// <summary>
    /// 发布时间.
    /// </summary>
    public string? PublishRelativeTime { get; init; }

    /// <summary>
    /// 作者头像.
    /// </summary>
    public Uri? Avatar { get; init; }

    /// <summary>
    /// 播放数.
    /// </summary>
    public double? PlayCount { get; init; }

    /// <summary>
    /// 弹幕数.
    /// </summary>
    public double? DanmakuCount { get; set; }

    /// <summary>
    /// 点赞数.
    /// </summary>
    public double? LikeCount { get; set; }

    /// <summary>
    /// 标签名称.
    /// </summary>
    public string? TagName { get; init; }

    /// <summary>
    /// 推荐理由.
    /// </summary>
    public string? RecommendReason { get; init; }

    /// <summary>
    /// 收集时间.
    /// </summary>
    public string? CollectTime { get; init; }

    /// <summary>
    /// 进度文本.
    /// </summary>
    public string? ProgressText { get; init; }

    /// <summary>
    /// Watched mark shown on the cover of a dynamic card. Null when the video has not been watched.
    /// It can arrive after the card is on screen, once the watch records are in.
    /// </summary>
    [ObservableProperty]
    public partial WatchMark? WatchMark { get; set; }

    /// <summary>
    /// 用户信息是否有效.
    /// </summary>
    public bool IsUserValid { get; init; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    /// <summary>
    /// 是否为收藏夹中已失效的视频.
    /// </summary>
    [ObservableProperty]
    public partial bool IsInvalidFavorite { get; set; }

    /// <summary>
    /// 是否正在还原该失效视频的元数据.
    /// </summary>
    [ObservableProperty]
    public partial bool IsRestoringInvalidFavorite { get; set; }

    /// <summary>
    /// 该失效视频是否已成功找回标题或封面.
    /// </summary>
    [ObservableProperty]
    public partial bool IsInvalidFavoriteRestored { get; set; }

    /// <summary>
    /// 失效状态徽标文本.
    /// </summary>
    [ObservableProperty]
    public partial string? InvalidFavoriteBadgeText { get; set; }

    /// <summary>
    /// 失效视频简介（用于悬浮提示补充展示）.
    /// </summary>
    [ObservableProperty]
    public partial string? InvalidFavoriteDescription { get; set; }

    /// <summary>
    /// 标题悬浮提示（普通卡片为标题，失效卡片附加 AV/BV 号与简介）.
    /// </summary>
    [ObservableProperty]
    public partial string? TitleToolTip { get; set; }

    /// <summary>
    /// 封面不透明度（普通卡片为 1.0，失效卡片为 0.62）.
    /// </summary>
    [ObservableProperty]
    public partial double CoverOpacity { get; set; } = 1.0;
}
