// Copyright (c) Bili Copilot. All rights reserved.

namespace BiliCopilot.UI.Models.Constants;

/// <summary>
/// 偏好视频质量类型.
/// </summary>
public enum PreferQualityType
{
    /// <summary>
    /// 最高画质. 与 <see cref="Auto"/> 的选择相同，仅为兼容已保存的设置而保留，设置页不再列出.
    /// </summary>
    High = 0,

    /// <summary>
    /// 4K 优先.
    /// </summary>
    UHD = 1,

    /// <summary>
    /// 高清（1080P）优先.
    /// </summary>
    HD = 2,

    /// <summary>
    /// 自动（每次播放都选当前账号能播的最高清晰度）.
    /// </summary>
    Auto = 3,

    /// <summary>8K 超高清.</summary>
    UHD8K = 127,

    /// <summary>杜比视界.</summary>
    DolbyVision = 126,

    /// <summary>HDR 真彩.</summary>
    HDR = 125,

    /// <summary>1080P 高帧率.</summary>
    HD1080P60 = 116,

    /// <summary>1080P 高码率.</summary>
    HD1080PPlus = 112,

    /// <summary>720P 高帧率.</summary>
    HD720P60 = 74,

    /// <summary>720P 高清.</summary>
    HD720P = 64,

    /// <summary>480P 清晰.</summary>
    SD480P = 32,

    /// <summary>360P 流畅.</summary>
    SD360P = 16,

    /// <summary>240P 极速.</summary>
    SD240P = 6,
}
