// Copyright (c) Bili Copilot. All rights reserved.

namespace BiliCopilot.UI.Controls.Player;

/// <summary>
/// 视频操作栏（点赞 / 投币 / 收藏，联动长按点赞一键三连蓄力与脉冲动效）.
/// </summary>
public sealed partial class VideoOperationControl : VideoPlayerControlBase
{
    /// <summary>
    /// Initializes a new instance of the <see cref="VideoOperationControl"/> class.
    /// </summary>
    public VideoOperationControl() => InitializeComponent();

    private void OnTripleChargeChanged(object? sender, double progress)
    {
        var isCharging = progress > 0d;
        CoinActionButton.IsTripleCharging = isCharging;
        CoinActionButton.TripleChargeProgress = progress;
        FavoriteActionButton.IsTripleCharging = isCharging;
        FavoriteActionButton.TripleChargeProgress = progress;
    }

    private void OnTripleCompleted(object? sender, EventArgs e)
    {
        CoinActionButton.PlayTriplePulse();
        FavoriteActionButton.PlayTriplePulse();
    }
}
