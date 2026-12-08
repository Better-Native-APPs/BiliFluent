// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.ViewModels.Items;
using Richasy.BiliKernel.Models.Media;

namespace BiliCopilot.UI.Services.WatchRecords;

/// <summary>
/// Resolves and refreshes <see cref="WatchMark"/> values for <see cref="VideoItemViewModel"/> items
/// using both card-level progress extensions and <see cref="WatchRecordIndex"/>.
/// </summary>
internal static class VideoWatchMarkHelper
{
    /// <summary>
    /// Gets the singleton <see cref="WatchRecordIndex"/> when DI services are initialized.
    /// </summary>
    public static WatchRecordIndex? TryGetIndex()
        => GlobalDependencies.Services?.GetService<WatchRecordIndex>();

    /// <summary>
    /// Extracts watch progress carried directly by a <see cref="VideoInformation"/> instance
    /// (from <see cref="VideoExtensionDataId.WatchProgress"/> or <see cref="VideoExtensionDataId.Progress"/>).
    /// </summary>
    public static VideoWatchProgress? ExtractCardProgress(VideoInformation? info)
    {
        if (info is null)
        {
            return null;
        }

        var watchProgress = info.GetExtensionIfNotNull<VideoWatchProgress>(VideoExtensionDataId.WatchProgress);
        if (watchProgress is not null)
        {
            return watchProgress;
        }

        var progress = info.GetExtensionIfNotNull<int?>(VideoExtensionDataId.Progress);
        if (progress is null or 0)
        {
            return null;
        }

        return VideoWatchProgress.FromHistory(progress.Value, info.Duration ?? 0);
    }

    /// <summary>
    /// Resolves the <see cref="WatchMark"/> for a video by merging the index record (if any) with the card's own progress.
    /// </summary>
    public static WatchMark? Resolve(VideoInformation? info, WatchRecordIndex? index = null)
    {
        if (info is null)
        {
            return null;
        }

        var fromCard = ExtractCardProgress(info);
        var resolved = index is not null
            ? index.Resolve(info.Identifier.Id, fromCard)
            : fromCard;
        return WatchMark.Create(resolved);
    }

    /// <summary>
    /// Refreshes watch marks on matching video items (or all items when <paramref name="aid"/> is null).
    /// </summary>
    public static void RefreshWatchMarks(IEnumerable<VideoItemViewModel> items, WatchRecordIndex index, string? aid)
    {
        foreach (var item in items)
        {
            if (aid is null || string.Equals(item.Data.Identifier.Id, aid, StringComparison.Ordinal))
            {
                item.RefreshWatchMark(index);
            }
        }
    }
}
