// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.Controls.Player.StoreIsland;
using BiliCopilot.UI.ViewModels.Core;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Richasy.WinUIKernel.Share.Base;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows.Input;

namespace BiliCopilot.UI.Controls.Player;

/// <summary>
/// 点赞按钮（支持短按点赞与鼠标/触控长按一键三连）.
/// </summary>
public sealed partial class LikeButton : LayoutUserControlBase
{
    private const double HoldStartMilliseconds = 350d;
    private const double HoldChargeMilliseconds = 1100d;

    /// <summary>
    /// <see cref="IsLiked"/> 的依赖属性.
    /// </summary>
    public static readonly DependencyProperty IsLikedProperty =
        DependencyProperty.Register(nameof(IsLiked), typeof(bool), typeof(LikeButton), new PropertyMetadata(default));

    /// <summary>
    /// <see cref="Tip"/> 的依赖属性.
    /// </summary>
    public static readonly DependencyProperty TipProperty =
        DependencyProperty.Register(nameof(Tip), typeof(string), typeof(LikeButton), new PropertyMetadata(default));

    /// <summary>
    /// <see cref="Command"/> 的依赖属性.
    /// </summary>
    public static readonly DependencyProperty CommandProperty =
        DependencyProperty.Register(nameof(Command), typeof(ICommand), typeof(LikeButton), new PropertyMetadata(default));

    /// <summary>
    /// <see cref="TripleCommand"/> 的依赖属性.
    /// </summary>
    public static readonly DependencyProperty TripleCommandProperty =
        DependencyProperty.Register(nameof(TripleCommand), typeof(ICommand), typeof(LikeButton), new PropertyMetadata(default, OnTripleCommandChanged));

    /// <summary>
    /// <see cref="TripleChargeProgress"/> 的依赖属性.
    /// </summary>
    public static readonly DependencyProperty TripleChargeProgressProperty =
        DependencyProperty.Register(nameof(TripleChargeProgress), typeof(double), typeof(LikeButton), new PropertyMetadata(0d));

    /// <summary>
    /// <see cref="IsTripleCharging"/> 的依赖属性.
    /// </summary>
    public static readonly DependencyProperty IsTripleChargingProperty =
        DependencyProperty.Register(nameof(IsTripleCharging), typeof(bool), typeof(LikeButton), new PropertyMetadata(false));

    private readonly DispatcherTimer _holdTimer;
    private readonly PointerEventHandler _pointerPressedHandler;
    private readonly PointerEventHandler _pointerReleasedHandler;
    private readonly PointerEventHandler _pointerCanceledHandler;
    private readonly PointerEventHandler _pointerCaptureLostHandler;
    private uint? _activePointerId;
    private long _pressStartedTimestamp;
    private bool _chargingStarted;
    private bool _suppressNextClick;

    /// <summary>
    /// Initializes a new instance of the <see cref="LikeButton"/> class.
    /// </summary>
    public LikeButton()
    {
        InitializeComponent();
        _holdTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _holdTimer.Tick += OnHoldTimerTick;

        _pointerPressedHandler = OnButtonPointerPressed;
        _pointerReleasedHandler = OnButtonPointerEnded;
        _pointerCanceledHandler = OnButtonPointerEnded;
        _pointerCaptureLostHandler = OnButtonPointerEnded;

        Btn.AddHandler(UIElement.PointerPressedEvent, _pointerPressedHandler, true);
        Btn.AddHandler(UIElement.PointerReleasedEvent, _pointerReleasedHandler, true);
        Btn.AddHandler(UIElement.PointerCanceledEvent, _pointerCanceledHandler, true);
        Btn.AddHandler(UIElement.PointerCaptureLostEvent, _pointerCaptureLostHandler, true);
    }

    /// <summary>
    /// 长按蓄力进度变更（0 表示未蓄力或已取消，1..100 表示蓄力百分比）.
    /// </summary>
    public event EventHandler<double>? TripleChargeChanged;

    /// <summary>
    /// 长按蓄力满额触发一键三连.
    /// </summary>
    public event EventHandler? TripleCompleted;

    /// <summary>
    /// 是否已点赞.
    /// </summary>
    public bool IsLiked
    {
        get => (bool)GetValue(IsLikedProperty);
        set => SetValue(IsLikedProperty, value);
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
    /// 一键三连命令.
    /// </summary>
    public ICommand TripleCommand
    {
        get => (ICommand)GetValue(TripleCommandProperty);
        set => SetValue(TripleCommandProperty, value);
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

    /// <inheritdoc/>
    protected override void OnControlUnloaded()
        => CancelHold(suppressClick: false);

    private static void OnTripleCommandChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((LikeButton)d).CancelHold(suppressClick: false);

    private void OnButtonPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (TripleCommand is null)
        {
            return;
        }

        if (e.Pointer.PointerDeviceType == PointerDeviceType.Mouse)
        {
            var point = e.GetCurrentPoint(Btn);
            if (!point.Properties.IsLeftButtonPressed)
            {
                return;
            }
        }

        _activePointerId = e.Pointer.PointerId;
        _pressStartedTimestamp = Stopwatch.GetTimestamp();
        _chargingStarted = false;
        _suppressNextClick = false;
        _holdTimer.Start();
    }

    private void OnButtonPointerEnded(object sender, PointerRoutedEventArgs e)
    {
        if (_activePointerId != e.Pointer.PointerId)
        {
            return;
        }

        CancelHold(suppressClick: _chargingStarted);
    }

    private void OnHoldTimerTick(object? sender, object e)
    {
        if (_activePointerId is null || !IsLoaded)
        {
            CancelHold(suppressClick: false);
            return;
        }

        var elapsedMs = Stopwatch.GetElapsedTime(_pressStartedTimestamp).TotalMilliseconds;
        if (elapsedMs < HoldStartMilliseconds)
        {
            return;
        }

        _chargingStarted = true;
        var progress = Math.Clamp((elapsedMs - HoldStartMilliseconds) / HoldChargeMilliseconds * 100d, 1d, 100d);
        IsTripleCharging = true;
        TripleChargeProgress = progress;
        TripleChargeChanged?.Invoke(this, progress);

        if (progress >= 100d)
        {
            CompleteTripleHold();
        }
    }

    private void CompleteTripleHold()
    {
        CancelHold(suppressClick: true);
        if (TripleCommand is { } triple && triple.CanExecute(null))
        {
            triple.Execute(null);
        }

        PlayTriplePulse();
        TripleCompleted?.Invoke(this, EventArgs.Empty);
    }

    private void CancelHold(bool suppressClick)
    {
        var wasCharging = _chargingStarted || IsTripleCharging;
        _holdTimer.Stop();
        _activePointerId = null;
        _chargingStarted = false;
        if (suppressClick)
        {
            _suppressNextClick = true;
        }

        if (wasCharging)
        {
            IsTripleCharging = false;
            TripleChargeProgress = 0d;
            TripleChargeChanged?.Invoke(this, 0d);
        }
    }

    private void OnLikeButtonClick(object sender, RoutedEventArgs e)
    {
        // Keep visual state owned by IsLiked; ToggleButton flips IsChecked before Click runs.
        Btn.IsChecked = IsLiked;
        if (_suppressNextClick)
        {
            _suppressNextClick = false;
            return;
        }

        if (Command is { } command && command.CanExecute(null))
        {
            command.Execute(null);
        }
    }
}

/// <summary>Tracks the owner, media and commands captured by one like/coin/favorite tip opening.</summary>
internal sealed class ActionTipTicketState
{
    private Ticket? _current;

    internal sealed class Ticket(object owner, long generation, ICommand?[] commands)
    {
        internal readonly object Owner = owner;
        internal readonly long Generation = generation;
        internal readonly ICommand?[] Commands = commands;
        internal bool Retired;
    }

    internal Ticket? Current => _current;

    internal Ticket Begin(object owner, long generation, ICommand?[] commands)
    {
        Retire();
        var ticket = new Ticket(owner, generation, (ICommand?[])commands.Clone());
        _current = ticket;
        return ticket;
    }

    internal Ticket? Retire()
    {
        var ticket = _current;
        _current = null;
        if (ticket is not null) ticket.Retired = true;
        return ticket;
    }

    /// <summary>The ticket is still the open one, for the same owner/media, and no bound command was replaced.</summary>
    internal bool IsCurrent(Ticket? ticket, object? owner, long generation, ICommand?[] liveCommands)
    {
        if (ticket is null || ticket.Retired || !ReferenceEquals(ticket, _current)
            || !ReferenceEquals(ticket.Owner, owner) || ticket.Generation != generation
            || liveCommands.Length != ticket.Commands.Length) return false;
        for (var i = 0; i < liveCommands.Length; i++)
        {
            if (!ReferenceEquals(liveCommands[i], ticket.Commands[i])) return false;
        }

        return true;
    }

    /// <summary>Runs the captured command, rechecking ownership after CanExecute callbacks.</summary>
    internal static bool TryExecute(Ticket ticket, int index, object? parameter, Func<bool> isCurrent)
    {
        if (index < 0 || index >= ticket.Commands.Length || !isCurrent()) return false;
        var command = ticket.Commands[index];
        if (command is null || !command.CanExecute(parameter) || !isCurrent()) return false;
        command.Execute(parameter);
        return true;
    }

    /// <summary>Checks whether execution cleanup still belongs to the captured opening.</summary>
    internal static bool IsSameOpening(Ticket? currentTicket, Ticket capturedTicket, object? currentClaim, object? capturedClaim)
        => capturedClaim is not null && !capturedTicket.Retired
            && ReferenceEquals(currentTicket, capturedTicket) && ReferenceEquals(currentClaim, capturedClaim);

    /// <summary>Executes and closes only the captured opening, including after reentrant callbacks.</summary>
    internal static void ExecuteAndCloseOpening(Func<Ticket?> currentTicket, Func<object?> currentClaim, int index,
        object? parameter, Func<Ticket, bool> isCurrent, Action close)
    {
        if (currentTicket() is not { } ticket)
        {
            close();
            return;
        }

        var claim = currentClaim();
        try { TryExecute(ticket, index, parameter, () => isCurrent(ticket)); }
        finally
        {
            if (IsSameOpening(currentTicket(), ticket, currentClaim(), claim)) close();
        }
    }
}

/// <summary>A windowed action tip whose owner-bound popup claim blocks player input until close.</summary>
internal sealed class PlayerActionTip
{
    private readonly FrameworkElement _host;
    private readonly TeachingTip _tip;
    private readonly Func<ICommand?[]> _liveCommands;
    private readonly ActionTipTicketState _tickets = new();
    private IslandPopupClaims _claims = new();
    private IslandPopupClaims.Claim? _claim;
    private PlayerViewModel? _player;
    private PropertyChangedEventHandler? _playerChanged;
    private long _epoch;

    internal PlayerActionTip(FrameworkElement host, TeachingTip tip, Func<ICommand?[]> liveCommands)
    {
        _host = host;
        _tip = tip;
        _liveCommands = liveCommands;
        host.Unloaded += (_, _) => Close();
        host.Loaded += (_, _) =>
        {
            // An unloaded tip may never raise Closed; drop only its already-released close barrier.
            if (_claim is null && _claims.Get(_tip) is null && _claims.IsClosing(_tip) && !_tip.IsOpen) _claims = new();
        };
    }

    internal bool TryOpen()
    {
        if (_tip.IsOpen || _claim is not null || !_host.IsLoaded) return false;
        // A previous opening's close is still pending (light-dismiss/animation): it keeps its own claim until Closed.
        if (_claims.Get(_tip) is not null || _claims.IsClosing(_tip)) return false;
        if (FindOwner(_host) is not { } found || found.Player.IsPlaybackClosing) return false;
        var (owner, player) = found;

        var ticket = _tickets.Begin(owner, player.MediaGeneration, _liveCommands());
        var claim = _claims.Open(_tip, player, ++_epoch, OnClaimClosed);
        if (claim is null)
        {
            _tickets.Retire();
            return false;
        }

        _claim = claim;
        _player = player;
        _playerChanged = (sender, args) =>
        {
            if (!ReferenceEquals(sender, player)) return;
            if (args.PropertyName is null or "" or nameof(PlayerViewModel.MediaGeneration) or nameof(PlayerViewModel.Presentation)
                or nameof(PlayerViewModel.IsPlaybackClosing) or nameof(PlayerViewModel.Connector)) Close();
        };
        player.PropertyChanged += _playerChanged;

        // Publishing the popup flag can synchronously notify and rebind; open only if still current.
        if (!IsCurrent(ticket))
        {
            Close();
            return false;
        }

        _tip.IsOpen = true;
        return true;
    }

    /// <summary>Runs the captured command at <paramref name="index"/> and closes only its opening.</summary>
    internal void ExecuteAndClose(int index, object? parameter)
        => ActionTipTicketState.ExecuteAndCloseOpening(() => _tickets.Current, () => _claim, index, parameter, IsCurrent, Close);

    /// <summary>Close only this tip's current opening; a later opening is never affected by an older close.</summary>
    internal void Close()
    {
        var claim = _claim;
        Detach();
        if (claim is not null) _claims.Cancel();
        else if (_tip.IsOpen) _tip.IsOpen = false;
    }

    private bool IsCurrent(ActionTipTicketState.Ticket ticket)
    {
        var claim = _claim;
        if (claim is null || !_host.IsLoaded || FindOwner(_host) is not { } found
            || !ReferenceEquals(found.Player, _player) || found.Player.IsPlaybackClosing) return false;
        return _claims.IsCurrent(claim, found.Player, _epoch)
            && _tickets.IsCurrent(ticket, found.Owner, found.Player.MediaGeneration, _liveCommands());
    }

    private void OnClaimClosed(IslandPopupClaims.Claim claim)
    {
        // Light-dismiss or user close of exactly this opening; a late Closed of an older opening does not match.
        if (ReferenceEquals(claim, _claim)) Detach();
    }

    private void Detach()
    {
        _claim = null;
        _tickets.Retire();
        if (_player is not null && _playerChanged is not null) _player.PropertyChanged -= _playerChanged;
        _player = null;
        _playerChanged = null;
    }

    /// <summary>The operation section's connector and its player; the tip has no other owner source.</summary>
    internal static (object Owner, PlayerViewModel Player)? FindOwner(DependencyObject element)
    {
        for (var node = VisualTreeHelper.GetParent(element); node is not null; node = VisualTreeHelper.GetParent(node))
        {
            if (node is VideoPlayerControlBase { ViewModel: { } video }) return video.Parent is { } player ? (video, player) : null;
            if (node is PgcPlayerControlBase { ViewModel: { } pgc }) return pgc.Parent is { } pgcPlayer ? (pgc, pgcPlayer) : null;
        }

        return null;
    }
}
