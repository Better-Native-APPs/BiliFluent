// Copyright (c) Richasy. All rights reserved.
// Licensed under the MIT License.

using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using Richasy.MpvKernel.Player.Models;
using Richasy.MpvKernel.Core;

namespace Richasy.MpvKernel.Player;

public sealed partial class MpvPlayer
{
    private const int ObservedPropertyRefreshTicks = 6;
    private IMpvMediaSourceResolver? _sourceResolver;
    private IMpvMediaHistoryResolver? _historyResolver;
    private IMpvMediaSubtitleResolver? _subtitleResolver;
    private readonly ILogger _logger;
    private readonly SynchronizationContext _uiContext;
#pragma warning disable CA2213 // The one cached disposal worker stops and disposes both timers after segment drain.
    private readonly System.Timers.Timer _statusTimer;
    private readonly System.Timers.Timer _historyTimer;
#pragma warning restore CA2213
    private long _statusRefreshTicks;
    private long _positionUpdateVersion;
    private long _lastAppliedStateSequence;
    private PlaybackPresentation _playbackPresentation;

    private MpvMediaSource? _cachedSource;
    private volatile bool _isDisposed;
    private bool _isTlsError;

    /// <summary>
    /// 轨道加载事件.
    /// </summary>
    public event EventHandler<MpvTrackUpdatedEventArgs> TrackUpdated;

    /// <summary>
    /// MPV 播放器的客户端实例.
    /// </summary>
    public MpvClient Client { get; }

    /// <summary>
    /// 播放器 ID.
    /// </summary>
    public string? Id => _cachedSource?.Id;

    /// <summary>
    /// 偏好的附加加载器.
    /// </summary>
    public string? PreferExtraLoader { get; set; }

    /// <summary>
    /// 内部加载过程，无关 UI.
    /// </summary>
    public bool IsInternalLoading { get; set; }

    /// <summary>
    /// 播放状态.
    /// </summary>
    public MpvPlayerState PlaybackState => _playbackPresentation.State;

    /// <summary>
    /// 是否正在播放.
    /// </summary>
    public bool IsPlaying => _playbackPresentation.IsPlaying;

    /// <summary>
    /// 是否正在初始加载媒体文件.
    /// </summary>
    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    /// <summary>
    /// 是否正在缓冲.
    /// </summary>
    public bool IsBuffering => _playbackPresentation.IsBuffering;

    /// <summary>
    /// 媒体播放是否已经停止.
    /// </summary>
    public bool IsStopped => _playbackPresentation.IsStopped;

    /// <summary>
    /// 播放音量.
    /// </summary>
    [ObservableProperty]
    public partial double Volume { get; private set; }

    /// <summary>
    /// 播放速率.
    /// </summary>
    [ObservableProperty]
    public partial double PlaybackRate { get; private set; }

    /// <summary>
    /// 当前播放时间.
    /// </summary>
    [ObservableProperty]
    public partial double Position { get; private set; }

    /// <summary>
    /// 媒体播放时长.
    /// </summary>
    [ObservableProperty]
    public partial double Duration { get; private set; }

    /// <summary>
    /// 是否为全屏.
    /// </summary>
    [ObservableProperty]
    public partial bool IsFullScreen { get; private set; }

    /// <summary>
    /// 是否为小窗置顶.
    /// </summary>
    [ObservableProperty]
    public partial bool IsCompactOverlay { get; private set; }

    /// <summary>
    /// 媒体标题.
    /// </summary>
    [ObservableProperty]
    public partial string? Title { get; set; }

    /// <summary>
    /// 播放流是否已经初始化.
    /// </summary>
    [ObservableProperty]
    public partial bool IsPlaybackInitialized { get; private set; }

    /// <summary>
    /// 缓存速度.
    /// </summary>
    [ObservableProperty]
    public partial long CacheSpeed { get; private set; }

    private readonly record struct PlaybackPresentation(MpvPlayerState State, bool IsAudioRecoveryResuming)
    {
        public bool IsPlaying => State == MpvPlayerState.Playing || IsAudioRecoveryResuming;
        public bool IsBuffering => State is MpvPlayerState.Buffering or MpvPlayerState.Seeking;
        public bool IsStopped => State is MpvPlayerState.Idle or MpvPlayerState.End;
    }
}
