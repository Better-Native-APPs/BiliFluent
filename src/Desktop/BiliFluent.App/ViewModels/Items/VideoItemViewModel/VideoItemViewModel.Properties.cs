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
    public partial string Title { get; set; } = string.Empty;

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
    /// 是否展示已失效视觉样式（仅当失效且不在还原加载骨架态时为 true）.
    /// </summary>
    public bool ShowInvalidFavoriteVisual => IsInvalidFavorite && !IsRestoringInvalidFavorite;

    /// <summary>
    /// 失效视频简介（用于悬浮提示补充展示）.
    /// </summary>
    [ObservableProperty]
    public partial string? InvalidFavoriteDescription { get; set; }

    /// <summary>
    /// 标题悬浮提示（普通卡片为标题，失效卡片附加 AV/BV 号与简介）.
    /// </summary>
    [ObservableProperty]
    public partial string TitleToolTip { get; set; } = string.Empty;

    /// <summary>
    /// 封面不透明度（普通或加载中卡片为 1.0，展示失效状态时为 0.60 配合阴影蒙版）.
    /// </summary>
    [ObservableProperty]
    public partial double CoverOpacity { get; set; } = 1.0;

    /// <summary>
    /// 标题不透明度（普通或加载中卡片为 1.0，展示失效状态时为 0.56）.
    /// </summary>
    [ObservableProperty]
    public partial double TitleOpacity { get; set; } = 1.0;

    /// <summary>
    /// 卡片作者行展示名称（分区视频在 Author 为空时回退至 Subtitle）.
    /// </summary>
    public string? DisplayAuthor => !string.IsNullOrWhiteSpace(Author)
        ? Author
        : (Style == VideoCardStyle.Partition ? Subtitle : null);

    /// <summary>
    /// 作者行是否展示 16px 内嵌头像.
    /// </summary>
    public bool HasInlineAvatar => Avatar is not null;

    /// <summary>
    /// 作者行是否可点击进入 UP 主空间.
    /// </summary>
    public bool CanOpenUserSpace => IsUserValid;

    /// <summary>
    /// 标准网格卡片作者行右侧补充信息（分区标签、热门时间、历史观看时间等）.
    /// </summary>
    public string? CardMetaText { get; init; }

    /// <summary>
    /// 标准网格卡片底部右侧信息（发布相对时间）.
    /// </summary>
    public string? CardBottomRightText { get; init; }

    /// <summary>
    /// 播放器侧栏行卡片副信息（作者名或合集发布时间）.
    /// </summary>
    public string? PlayerSecondaryText { get; init; }

    /// <summary>
    /// 标准网格卡片是否显示作者/元信息行.
    /// </summary>
    public bool ShowAuthorRow => !string.IsNullOrWhiteSpace(DisplayAuthor) || !string.IsNullOrWhiteSpace(CardMetaText);
}
