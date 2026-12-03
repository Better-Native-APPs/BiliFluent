// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.Models;
using BiliCopilot.UI.Models.Constants;
using BiliCopilot.UI.Services.Favorites;
using BiliCopilot.UI.Toolkits;
using BiliCopilot.UI.ViewModels.Core;
using BiliCopilot.UI.ViewModels.Items;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using Richasy.BiliKernel.Bili.User;
using Richasy.BiliKernel.Models.Media;
using Richasy.WinUIKernel.Share.Base;
using Richasy.WinUIKernel.Share.ViewModels;

namespace BiliCopilot.UI.ViewModels.Components;

/// <summary>
/// 视频收藏分区详情视图模型.
/// </summary>
public sealed partial class VideoFavoriteSectionDetailViewModel : ViewModelBase<VideoFavoriteFolder>, IFavoriteSectionDetailViewModel
{
    /// <summary>
    /// Initializes a new instance of the <see cref="VideoFavoriteSectionDetailViewModel"/> class.
    /// </summary>
    public VideoFavoriteSectionDetailViewModel(
        VideoFavoriteFolder data,
        IFavoriteService service)
        : base(data)
    {
        _service = service;
        _logger = this.Get<ILogger<VideoFavoriteSectionDetailViewModel>>();
    }

    internal void InjectFirstPageData(VideoFavoriteFolderDetail detail)
    {
        _pageNumber = 1;
        TotalCount = detail.TotalCount;
        var validVideos = new List<VideoInformation>();
        var invalidTargets = new List<VideoItemViewModel>();
        foreach (var item in detail.Videos)
        {
            var vm = new VideoItemViewModel(item, VideoCardStyle.Favorite, removeAction: RemoveVideo, favFolder: Data, favPageNumber: 1);
            Items.Add(vm);
            if (vm.IsInvalidFavorite)
            {
                invalidTargets.Add(vm);
            }
            else
            {
                validVideos.Add(item);
            }
        }

        IsEmpty = Items.Count == 0;
        ProcessLoadedPageMetadata(1, validVideos, invalidTargets);
    }

    internal void CancelPendingRestore()
    {
        var previous = Interlocked.Exchange(ref _restoreCts, null);
        if (previous is not null)
        {
            try
            {
                previous.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
            finally
            {
                previous.Dispose();
            }
        }
    }

    [RelayCommand]
    private async Task TryFirstLoadAsync()
    {
        if (Items.Count > 0 || _preventLoadMore)
        {
            return;
        }

        await LoadItemsAsync();
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        CancelPendingRestore();
        IsEmpty = false;
        Items.Clear();
        _preventLoadMore = false;
        _pageNumber = 0;
        await LoadItemsAsync();
    }

    [RelayCommand]
    private async Task LoadItemsAsync()
    {
        if (IsEmpty || IsLoading || _preventLoadMore)
        {
            return;
        }

        try
        {
            IsLoading = true;
            var requestedPage = _pageNumber + 1;
            var (detail, nextPn) = await _service.GetVideoFavoriteFolderDetailAsync(Data, _pageNumber);
            _preventLoadMore = detail is null || detail.Videos is null || nextPn is null;
            _pageNumber = nextPn ?? 0;
            TotalCount = detail.TotalCount;
            if (!_preventLoadMore || detail.Videos?.Count > 0)
            {
                var validVideos = new List<VideoInformation>();
                var invalidTargets = new List<VideoItemViewModel>();
                foreach (var item in detail.Videos)
                {
                    var vm = new VideoItemViewModel(item, VideoCardStyle.Favorite, removeAction: RemoveVideo, favFolder: Data, favPageNumber: requestedPage);
                    Items.Add(vm);
                    if (vm.IsInvalidFavorite)
                    {
                        invalidTargets.Add(vm);
                    }
                    else
                    {
                        validVideos.Add(item);
                    }
                }

                ListUpdated?.Invoke(this, EventArgs.Empty);
                ProcessLoadedPageMetadata(requestedPage, validVideos, invalidTargets);
            }
        }
        catch (Exception ex)
        {
            _preventLoadMore = false;
            _logger.LogError(ex, $"获取视频收藏列表时出错.");
        }
        finally
        {
            IsEmpty = Items.Count == 0;
            IsLoading = false;
        }
    }

    [RelayCommand]
    private void PlayCurrentList()
    {
        var validItems = Items.Where(p => !p.IsInvalidFavorite).ToList();
        if (validItems.Count == 0)
        {
            if (Items.Count > 0)
            {
                this.Get<AppViewModel>().ShowTipCommand.Execute((ResourceToolkit.GetLocalizedString(StringNames.NoValidFavoriteVideosToPlay), InfoType.Warning));
            }

            return;
        }

        var playlist = validItems.ConvertAll(p => new MediaSnapshot(p.Data));
        var snapshot = new MediaSnapshot(validItems[0].Data);
        if (playlist.Count > 1)
        {
            snapshot.Playlist = playlist;
        }

        this.Get<AppViewModel>().OpenPlayerCommand.Execute(snapshot);
    }

    private void RemoveVideo(VideoItemViewModel vm)
    {
        Items.Remove(vm);
        IsEmpty = Items.Count == 0;
        ListUpdated?.Invoke(this, EventArgs.Empty);
    }

    private void ProcessLoadedPageMetadata(
        int pageNumber,
        List<VideoInformation> validVideos,
        List<VideoItemViewModel> invalidTargets)
    {
        if (!SettingsToolkit.ReadLocalSetting(SettingNames.RestoreInvalidFavoriteVideos, false))
        {
            return;
        }

        var restoreService = this.Get<IInvalidFavoriteRestoreService>();
        if (validVideos.Count > 0)
        {
            restoreService.RecordValidFavorites(validVideos);
        }

        if (invalidTargets.Count == 0)
        {
            return;
        }

        CancelPendingRestore();
        var cts = new CancellationTokenSource();
        _restoreCts = cts;

        foreach (var target in invalidTargets)
        {
            target.SetInvalidFavoriteRestoring(true);
        }

        _ = RestoreInvalidFavoritesAsync(restoreService, pageNumber, invalidTargets, cts);
    }

    private async Task RestoreInvalidFavoritesAsync(
        IInvalidFavoriteRestoreService restoreService,
        int pageNumber,
        IReadOnlyList<VideoItemViewModel> targets,
        CancellationTokenSource cts)
    {
        var dispatcher = this.Get<DispatcherQueue>();
        var token = cts.Token;
        IReadOnlyDictionary<string, InvalidFavoriteMetadata>? restoredMap = null;
        try
        {
            var videos = targets.Select(t => t.Data).ToList();
            restoredMap = await restoreService
                .RestoreBatchAsync(Data, pageNumber, videos, forceRefresh: false, token)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "后台还原失效收藏视频信息时发生异常");
        }
        finally
        {
            dispatcher.TryEnqueue(() =>
            {
                foreach (var target in targets)
                {
                    if (!token.IsCancellationRequested
                        && restoredMap is not null
                        && InvalidFavoriteRestoreParser.TryNormalizePositiveAid(target.Data.Identifier.Id, out var aid)
                        && restoredMap.TryGetValue(aid, out var metadata))
                    {
                        target.ApplyInvalidFavoriteMetadata(metadata);
                    }
                    else if (target.IsRestoringInvalidFavorite)
                    {
                        target.SetInvalidFavoriteRestoring(false);
                    }
                }
            });

            if (ReferenceEquals(Interlocked.CompareExchange(ref _restoreCts, null, cts), cts))
            {
                cts.Dispose();
            }
        }
    }
}
