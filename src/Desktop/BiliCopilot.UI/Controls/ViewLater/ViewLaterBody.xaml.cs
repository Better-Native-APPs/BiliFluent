// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.Services.WatchRecords;

namespace BiliCopilot.UI.Controls.ViewLater;

/// <summary>
/// 稍后再看主体.
/// </summary>
public sealed partial class ViewLaterBody : ViewLaterPageControlBase
{
    private WatchRecordIndex? _watchRecords;

    /// <summary>
    /// Initializes a new instance of the <see cref="ViewLaterBody"/> class.
    /// </summary>
    public ViewLaterBody() => InitializeComponent();

    /// <inheritdoc/>
    protected override void OnControlLoaded()
    {
        ViewModel.ListUpdated -= OnVideoListUpdatedAsync;
        ViewModel.ListUpdated += OnVideoListUpdatedAsync;

        _watchRecords = this.Get<WatchRecordIndex>();
        _watchRecords.Changed -= OnWatchRecordsChanged;
        _watchRecords.Changed += OnWatchRecordsChanged;
        ViewModel.RefreshWatchMarks();
        ViewModel.SyncWatchRecords(feedStart: true);
    }

    /// <inheritdoc/>
    protected override void OnControlUnloaded()
    {
        ViewModel.ListUpdated -= OnVideoListUpdatedAsync;

        if (_watchRecords is not null)
        {
            _watchRecords.Changed -= OnWatchRecordsChanged;
            _watchRecords = null;
        }
    }

    private void OnWatchRecordsChanged(string? aid)
        => ViewModel.RefreshWatchMarks(aid);

    private async void OnVideoListUpdatedAsync(object? sender, EventArgs e)
    {
        await View.DelayCheckItemsAsync();
    }
}
