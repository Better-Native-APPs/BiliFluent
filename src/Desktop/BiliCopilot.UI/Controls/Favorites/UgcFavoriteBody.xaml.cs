// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.Services.WatchRecords;
using BiliCopilot.UI.ViewModels.Components;

namespace BiliCopilot.UI.Controls.Favorites;

/// <summary>
/// UGC收藏主体.
/// </summary>
public sealed partial class UgcFavoriteBody : UgcFavoriteControlBase
{
    private WatchRecordIndex? _watchRecords;

    /// <summary>
    /// Initializes a new instance of the <see cref="UgcFavoriteBody"/> class.
    /// </summary>
    public UgcFavoriteBody() => InitializeComponent();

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
        _ = _watchRecords.SyncAsync(feedStart: true);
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
    protected override void OnViewModelChanged(UgcSeasonFavoriteSectionDetailViewModel? oldValue, UgcSeasonFavoriteSectionDetailViewModel? newValue)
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
        if (_watchRecords is not null)
        {
            _ = _watchRecords.SyncAsync(feedStart: true);
        }

        _ = View.DelayCheckItemsAsync();
    }

    private void OnWatchRecordsChanged(string? aid)
        => ViewModel?.RefreshWatchMarks(aid);

    private async void OnVideoListUpdatedAsync(object? sender, EventArgs e)
    {
        await View.DelayCheckItemsAsync();
    }
}
