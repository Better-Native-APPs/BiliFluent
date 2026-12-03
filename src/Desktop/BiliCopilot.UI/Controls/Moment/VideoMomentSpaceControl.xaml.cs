// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.ViewModels.Components;

namespace BiliCopilot.UI.Controls.Moment;

/// <summary>
/// 视频动态空间控件.
/// </summary>
public sealed partial class VideoMomentSpaceControl : UserMomentDetailControlBase
{
    /// <summary>
    /// Initializes a new instance of the <see cref="VideoMomentSpaceControl"/> class.
    /// </summary>
    public VideoMomentSpaceControl() => InitializeComponent();

    /// <inheritdoc/>
    protected override void OnControlLoaded()
    {
        if (ViewModel is not null)
        {
            ViewModel.ListUpdated -= OnListUpdatedAsync;
            ViewModel.ListUpdated += OnListUpdatedAsync;
            _ = View.DelayCheckItemsAsync();
        }
    }

    /// <inheritdoc/>
    protected override void OnControlUnloaded()
    {
        if (ViewModel is not null)
        {
            ViewModel.ListUpdated -= OnListUpdatedAsync;
        }
    }

    /// <inheritdoc/>
    protected override void OnViewModelChanged(UserMomentDetailViewModel? oldValue, UserMomentDetailViewModel? newValue)
    {
        if (oldValue is not null)
        {
            oldValue.ListUpdated -= OnListUpdatedAsync;
        }

        if (newValue is null)
        {
            return;
        }

        View?.ResetScrollPosition();
        newValue.ListUpdated -= OnListUpdatedAsync;
        newValue.ListUpdated += OnListUpdatedAsync;
        _ = View?.DelayCheckItemsAsync();
    }

    private async void OnListUpdatedAsync(object? sender, EventArgs e)
    {
        await View.DelayCheckItemsAsync();
    }
}
