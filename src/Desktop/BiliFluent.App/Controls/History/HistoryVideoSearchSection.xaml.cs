// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.Services.WatchRecords;

namespace BiliCopilot.UI.Controls.History;

/// <summary>
/// 历史记录视频搜索部分.
/// </summary>
public sealed partial class HistoryVideoSearchSection : HistoryPageControlBase
{
    private WatchRecordIndex? _watchRecords;

    /// <summary>
    /// Initializes a new instance of the <see cref="HistoryVideoSearchSection"/> class.
    /// </summary>
    public HistoryVideoSearchSection() => InitializeComponent();

    /// <inheritdoc/>
    protected override void OnControlLoaded()
    {
        if (ViewModel is not null)
        {
            ViewModel.SearchUpdated -= OnSearchUpdatedAsync;
            ViewModel.SearchUpdated += OnSearchUpdatedAsync;
            ViewModel.RefreshSearchWatchMarks();
            _ = View.DelayCheckItemsAsync();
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
            ViewModel.SearchUpdated -= OnSearchUpdatedAsync;
        }

        if (_watchRecords is not null)
        {
            _watchRecords.Changed -= OnWatchRecordsChanged;
            _watchRecords = null;
        }
    }

    private void OnWatchRecordsChanged(string? aid)
        => ViewModel?.RefreshSearchWatchMarks(aid);

    private async void OnSearchUpdatedAsync(object? sender, EventArgs e)
    {
        await View.DelayCheckItemsAsync();
    }
}
