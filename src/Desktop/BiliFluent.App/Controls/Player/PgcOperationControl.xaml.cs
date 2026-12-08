// Copyright (c) Bili Copilot. All rights reserved.

namespace BiliCopilot.UI.Controls.Player;

/// <summary>
/// PGC 播放器页面操作控件.
/// </summary>
public sealed partial class PgcOperationControl : PgcPlayerControlBase
{
    /// <summary>
    /// Initializes a new instance of the <see cref="PgcOperationControl"/> class.
    /// </summary>
    public PgcOperationControl() => InitializeComponent();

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
