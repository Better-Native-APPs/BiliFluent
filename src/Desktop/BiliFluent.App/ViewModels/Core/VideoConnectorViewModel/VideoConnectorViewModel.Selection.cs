// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.Models.Constants;
using BiliCopilot.UI.Toolkits;
using BiliCopilot.UI.ViewModels.Components;

namespace BiliCopilot.UI.ViewModels.Core;

public sealed partial class VideoConnectorViewModel
{
    private object? FindPrevVideo()
    {
        // 1. 先检查分P列表中是否有上一个视频.
        if (PartSection is { Parts: { Count: > 0 } parts })
        {
            var index = parts.IndexOf(_part);
            if (index > 0)
            {
                return parts[index - 1];
            }
        }

        // 2. 检查播放列表中是否有上一个视频.
        if (_snapshot.Playlist is not null)
        {
            var index = _snapshot.Playlist.Select(p => p.Video).ToList().IndexOf(_snapshot.Video);
            if (index > 0)
            {
                return _snapshot.Playlist[index - 1].Video;
            }

            if (SettingsToolkit.ReadLocalSetting(SettingNames.EndWithPlaylist, true))
            {
                return default;
            }
        }

        // 3. 检查合集中是否有上一个视频.
        if (SeasonSection is { Items: { Count: > 0 } seasonItems })
        {
            var selectedItem = seasonItems.Find(p => p.IsSelected);
            var index = selectedItem is not null ? seasonItems.IndexOf(selectedItem) : -1;
            if (index > 0)
            {
                return seasonItems[index - 1].Data;
            }
        }

        return default;
    }

    private object? FindNextVideo()
    {
        // 1. 先检查分P列表中是否有下一个视频.
        if (PartSection is { Parts: { Count: > 0 } parts })
        {
            var index = parts.IndexOf(_part);
            if (index >= 0 && index < parts.Count - 1)
            {
                return parts[index + 1];
            }
        }

        // 2. 检查播放列表中是否有下一个视频.
        if (_snapshot.Playlist is not null)
        {
            var index = _snapshot.Playlist.ConvertAll(p => p.Video).IndexOf(_snapshot.Video);
            if (index < _snapshot.Playlist.Count - 1)
            {
                return _snapshot.Playlist[index + 1].Video;
            }

            if (SettingsToolkit.ReadLocalSetting(SettingNames.EndWithPlaylist, true))
            {
                return default;
            }
        }

        // 3. 检查合集中是否有下一个视频.
        if (SeasonSection is { Items: { Count: > 0 } seasonItems })
        {
            var selectedItem = seasonItems.Find(p => p.IsSelected);
            var index = selectedItem is not null ? seasonItems.IndexOf(selectedItem) : -1;
            if (index >= 0 && index < seasonItems.Count - 1)
            {
                return seasonItems[index + 1].Data;
            }
        }

        // 4. 检查推荐视频中是否有下一个视频.
        var isAutoPlayRecommendVideo = SettingsToolkit.ReadLocalSetting(SettingNames.AutoPlayNextRecommendVideo, false);
        var hidden = PlayerSideSectionPolicy.Parse(SettingsToolkit.ReadLocalSetting(SettingNames.HiddenPlayerSideSections, 0));
        if (PlayerSideSectionPolicy.CanAutoPlayRelated(hidden, isAutoPlayRecommendVideo)
            && Sections?.OfType<VideoPlayerRecommendSectionDetailViewModel>().FirstOrDefault() is { } recommendSection)
        {
            return recommendSection.Items.FirstOrDefault()?.Data;
        }

        return default;
    }
}
