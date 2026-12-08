// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.Services.WatchRecords;
using BiliCopilot.UI.ViewModels.Components;
using Richasy.WinUIKernel.Share.Base;

namespace BiliCopilot.UI.Controls.History;

/// <summary>
/// 视频历史记录区域.
/// </summary>
public sealed partial class VideoHistorySection : VideoHistorySectionBase
{
    private WatchRecordIndex? _watchRecords;

    /// <summary>
    /// Initializes a new instance of the <see cref="VideoHistorySection"/> class.
    /// </summary>
    public VideoHistorySection() => InitializeComponent();

    /// <inheritdoc/>
    protected override void OnControlLoaded()
    {
        if (ViewModel is not null)
        {
            ViewModel.ListUpdated -= OnVideoListUpdatedAsync;
            ViewModel.ListUpdated += OnVideoListUpdatedAsync;
            ViewModel.RefreshWatchMarks();
        }

        _watchRecords = this.Get<WatchRecordIndex>();
        _watchRecords.Changed -= OnWatchRecordsChanged;
        _watchRecords.Changed += OnWatchRecordsChanged;
    }

    /// <inheritdoc/>
    protected override void OnControlUnloaded()
    {
        if (ViewModel is not null)
        {
            ViewModel.ListUpdated -= OnVideoListUpdatedAsync;
        }

        if (_watchRecords is not null)
        {
            _watchRecords.Changed -= OnWatchRecordsChanged;
            _watchRecords = null;
        }
    }

    /// <inheritdoc/>
    protected override void OnViewModelChanged(VideoHistorySectionDetailViewModel? oldValue, VideoHistorySectionDetailViewModel? newValue)
    {
        if (oldValue is not null)
        {
            oldValue.ListUpdated -= OnVideoListUpdatedAsync;
        }

        if (newValue is null)
        {
            return;
        }

        View.ResetScrollPosition();
        newValue.ListUpdated -= OnVideoListUpdatedAsync;
        newValue.ListUpdated += OnVideoListUpdatedAsync;
        newValue.RefreshWatchMarks();
        _ = View.DelayCheckItemsAsync();
    }

    private void OnWatchRecordsChanged(string? aid)
        => ViewModel?.RefreshWatchMarks(aid);

    private async void OnVideoListUpdatedAsync(object? sender, EventArgs e)
    {
        await View.DelayCheckItemsAsync();
    }
}

/// <summary>
/// 视频历史记录区域基类.
/// </summary>
public abstract class VideoHistorySectionBase : LayoutUserControlBase<VideoHistorySectionDetailViewModel>
{
}
