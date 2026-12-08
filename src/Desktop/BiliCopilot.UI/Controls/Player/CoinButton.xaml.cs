// Copyright (c) Bili Copilot. All rights reserved.

using Richasy.WinUIKernel.Share.Base;
using System.Windows.Input;

namespace BiliCopilot.UI.Controls.Player;

/// <summary>
/// 投币按钮.
/// </summary>
public sealed partial class CoinButton : LayoutUserControlBase
{
    /// <summary>
    /// <see cref="IsCoined"/> 的依赖属性.
    /// </summary>
    public static readonly DependencyProperty IsCoinedProperty =
        DependencyProperty.Register(nameof(IsCoined), typeof(bool), typeof(CoinButton), new PropertyMetadata(default));

    /// <summary>
    /// <see cref="Tip"/> 的依赖属性.
    /// </summary>
    public static readonly DependencyProperty TipProperty =
        DependencyProperty.Register(nameof(Tip), typeof(string), typeof(CoinButton), new PropertyMetadata(default));

    /// <summary>
    /// <see cref="Command"/> 的依赖属性.
    /// </summary>
    public static readonly DependencyProperty CommandProperty =
        DependencyProperty.Register(nameof(Command), typeof(ICommand), typeof(CoinButton), new PropertyMetadata(default, OnTipCommandChanged));

    /// <summary>
    /// <see cref="AlsoLike"/> 的依赖属性.
    /// </summary>
    public static readonly DependencyProperty AlsoLikeProperty =
        DependencyProperty.Register(nameof(AlsoLike), typeof(bool), typeof(CoinButton), new PropertyMetadata(default));

    /// <summary>
    /// <see cref="TripleChargeProgress"/> 的依赖属性.
    /// </summary>
    public static readonly DependencyProperty TripleChargeProgressProperty =
        DependencyProperty.Register(nameof(TripleChargeProgress), typeof(double), typeof(CoinButton), new PropertyMetadata(0d));

    /// <summary>
    /// <see cref="IsTripleCharging"/> 的依赖属性.
    /// </summary>
    public static readonly DependencyProperty IsTripleChargingProperty =
        DependencyProperty.Register(nameof(IsTripleCharging), typeof(bool), typeof(CoinButton), new PropertyMetadata(false));

    private readonly PlayerActionTip _coinTip;

    /// <summary>
    /// Initializes a new instance of the <see cref="CoinButton"/> class.
    /// </summary>
    public CoinButton()
    {
        InitializeComponent();
        _coinTip = new PlayerActionTip(this, CoinTip, () => new ICommand?[] { Command });
    }

    /// <summary>
    /// 是否已投币.
    /// </summary>
    public bool IsCoined
    {
        get => (bool)GetValue(IsCoinedProperty);
        set => SetValue(IsCoinedProperty, value);
    }

    /// <summary>
    /// 提示文本.
    /// </summary>
    public string Tip
    {
        get => (string)GetValue(TipProperty);
        set => SetValue(TipProperty, value);
    }

    /// <summary>
    /// 命令.
    /// </summary>
    public ICommand Command
    {
        get => (ICommand)GetValue(CommandProperty);
        set => SetValue(CommandProperty, value);
    }

    /// <summary>
    /// 同时点赞.
    /// </summary>
    public bool AlsoLike
    {
        get => (bool)GetValue(AlsoLikeProperty);
        set => SetValue(AlsoLikeProperty, value);
    }

    /// <summary>
    /// 三连蓄力进度（0–100）.
    /// </summary>
    public double TripleChargeProgress
    {
        get => (double)GetValue(TripleChargeProgressProperty);
        set => SetValue(TripleChargeProgressProperty, value);
    }

    /// <summary>
    /// 是否正在蓄力三连.
    /// </summary>
    public bool IsTripleCharging
    {
        get => (bool)GetValue(IsTripleChargingProperty);
        set => SetValue(IsTripleChargingProperty, value);
    }

    /// <summary>
    /// 播放三连完成弹性脉冲动效.
    /// </summary>
    public void PlayTriplePulse()
    {
        TriplePulseStoryboard.Stop();
        TriplePulseStoryboard.Begin();
    }

    private void OnCoinButtonClick(object sender, RoutedEventArgs e)
    {
        if (IsCoined)
        {
            return;
        }

        _coinTip.TryOpen();
    }

    private void OnChecked(object sender, RoutedEventArgs e)
    {
        if (!IsCoined)
        {
            Btn.IsChecked = false;
        }
    }

    private void OnUnchecked(object sender, RoutedEventArgs e)
    {
        if (IsCoined)
        {
            Btn.IsChecked = true;
        }
    }

    // A rebound connector replaces the command: the tip opened for the old one closes instead of running the new one.
    private static void OnTipCommandChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((CoinButton)d)._coinTip?.Close();

    private void OnOneCoinButtonClick(TeachingTip sender, object args)
        => _coinTip.ExecuteAndClose(0, 1);

    private void OnTwoCoinButtonClick(TeachingTip sender, object args)
        => _coinTip.ExecuteAndClose(0, 2);
}
