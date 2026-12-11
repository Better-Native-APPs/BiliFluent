// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.Models;
using BiliCopilot.UI.Models.Constants;
using BiliCopilot.UI.Pages.Overlay;
using BiliCopilot.UI.Toolkits;
using BiliCopilot.UI.ViewModels.Items;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Richasy.BiliKernel.Bili.Media;
using Richasy.BiliKernel.Bili.User;
using Richasy.BiliKernel.Models.Media;
using Richasy.BiliKernel.Models.User;
using Richasy.WinUIKernel.Share.Base;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Streams;
using Windows.System;
using WinUIEx;

namespace BiliCopilot.UI.ViewModels.Core;

public sealed partial class VideoConnectorViewModel
{
    [RelayCommand]
    private async Task ToggleFollowAsync()
    {
        var generation = _requestGeneration;
        var cancellationToken = _initializationCancellation;
        if (!IsRequestCurrent(generation, cancellationToken))
        {
            return;
        }

        try
        {
            var service = this.Get<IRelationshipService>();
            if (IsFollow)
            {
                await service.UnfollowUserAsync(_view.Information.Publisher.User.Id, cancellationToken);
                if (!IsRequestCurrent(generation, cancellationToken))
                {
                    return;
                }

                IsFollow = false;
                SyncPrimaryCollaboratorFollowState(false);
            }
            else
            {
                await service.FollowUserAsync(_view.Information.Publisher.User.Id, cancellationToken);
                if (!IsRequestCurrent(generation, cancellationToken))
                {
                    return;
                }

                IsFollow = true;
                SyncPrimaryCollaboratorFollowState(true);
            }
        }
        catch (Exception ex)
        {
            this.Get<ILogger<VideoConnectorViewModel>>().LogError(ex, "尝试关注/取消关注 UP 主时失败.");
        }
    }

    private async Task ToggleCollaboratorFollowAsync(VideoCollaboratorItemViewModel collaborator)
    {
        var generation = _requestGeneration;
        var cancellationToken = _initializationCancellation;
        if (!IsRequestCurrent(generation, cancellationToken)
            || collaborator is null
            || !collaborator.IsFollowButtonShown
            || string.IsNullOrWhiteSpace(collaborator.UserId))
        {
            return;
        }

        try
        {
            var service = this.Get<IRelationshipService>();
            var targetState = !collaborator.IsFollow;
            if (targetState)
            {
                await service.FollowUserAsync(collaborator.UserId, cancellationToken);
            }
            else
            {
                await service.UnfollowUserAsync(collaborator.UserId, cancellationToken);
            }

            if (!IsRequestCurrent(generation, cancellationToken))
            {
                return;
            }

            collaborator.IsFollow = targetState;
            if (collaborator.IsPrimary)
            {
                IsFollow = targetState;
            }
        }
        catch (Exception ex)
        {
            this.Get<ILogger<VideoConnectorViewModel>>().LogError(ex, "Failed to toggle collaborator follow state.");
        }
    }

    private void SyncPrimaryCollaboratorFollowState(bool isFollow)
    {
        var primary = Collaborators?.FirstOrDefault(p => p.IsPrimary);
        if (primary is not null)
        {
            primary.IsFollow = isFollow;
        }
    }

    private void OpenCollaboratorSpace(UserProfile profile)
    {
        if (profile is null || string.IsNullOrWhiteSpace(profile.Id))
        {
            return;
        }

        this.Get<NavigationViewModel>().NavigateToOver(typeof(UserSpacePage), profile);
    }

    [RelayCommand]
    private async Task ToggleLikeAsync()
    {
        var generation = _requestGeneration;
        var cancellationToken = _initializationCancellation;
        if (!IsRequestCurrent(generation, cancellationToken))
        {
            return;
        }

        try
        {
            var state = !IsLiked;
            await this.Get<IPlayerService>().ToggleVideoLikeAsync(_view.Information.Identifier.Id, state, cancellationToken);
            if (!IsRequestCurrent(generation, cancellationToken))
            {
                return;
            }

            UpdateLikeState(state);
        }
        catch (Exception ex)
        {
            this.Get<ILogger<VideoConnectorViewModel>>().LogError(ex, "尝试点赞/取消点赞视频时失败.");
        }
    }

    [RelayCommand]
    private async Task CoinAsync(int count = 1)
    {
        var generation = _requestGeneration;
        var cancellationToken = _initializationCancellation;
        if (!IsRequestCurrent(generation, cancellationToken) || count <= 0)
        {
            return;
        }

        try
        {
            var alsoLike = IsCoinAlsoLike;
            await this.Get<IPlayerService>().CoinVideoAsync(_view.Information.Identifier.Id, count, alsoLike, cancellationToken);
            if (!IsRequestCurrent(generation, cancellationToken))
            {
                return;
            }

            UpdateCoinState(count);
            if (alsoLike)
            {
                UpdateLikeState(true);
            }
        }
        catch (Exception ex)
        {
            this.Get<ILogger<VideoConnectorViewModel>>().LogError(ex, "尝试投币/取消投币视频时失败.");
        }
    }

    [RelayCommand]
    private async Task TripleAsync()
    {
        var generation = _requestGeneration;
        var cancellationToken = _initializationCancellation;
        if (!IsRequestCurrent(generation, cancellationToken))
        {
            return;
        }

        try
        {
            await this.Get<IPlayerService>().TripleVideoAsync(_view.Information.Identifier.Id, cancellationToken);
            if (!IsRequestCurrent(generation, cancellationToken))
            {
                return;
            }

            UpdateLikeState(true);
            UpdateCoinState(_view.Information.GetExtensionIfNotNull<bool>(VideoExtensionDataId.IsOriginal) ? 2 : 1);
            UpdateFavoriteState(true);
        }
        catch (Exception ex)
        {
            this.Get<ILogger<VideoConnectorViewModel>>().LogError(ex, "尝试一键三连视频时失败.");
        }
    }

    [RelayCommand]
    private async Task InitializeFavoritesAsync()
    {
        var generation = _requestGeneration;
        var cancellationToken = _initializationCancellation;
        if (!IsRequestCurrent(generation, cancellationToken) || FavoriteFolders is not null)
        {
            return;
        }

        try
        {
            var (folders, ids) = await this.Get<IFavoriteService>().GetPlayingVideoFavoriteFoldersAsync(_view.Information.Identifier.Id, cancellationToken);
            if (!IsRequestCurrent(generation, cancellationToken))
            {
                return;
            }

            FavoriteFolders = folders.Select(p => new PlayerFavoriteFolderViewModel(p, ids.Contains(p.Id))).ToList();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            this.Get<ILogger<VideoConnectorViewModel>>().LogError(ex, "尝试获取收藏夹列表时失败.");
        }
    }

    [RelayCommand]
    private async Task FavoriteAsync()
    {
        var generation = _requestGeneration;
        var cancellationToken = _initializationCancellation;
        if (!IsRequestCurrent(generation, cancellationToken) || FavoriteFolders is null)
        {
            return;
        }

        var selectedFolders = FavoriteFolders?.Where(p => p.IsSelected).Select(p => p.Data.Id).ToList();
        var unselectedFolders = FavoriteFolders?.Where(p => !p.IsSelected).Select(p => p.Data.Id).ToList();
        try
        {
            await this.Get<IPlayerService>().FavoriteVideoAsync(_view.Information.Identifier.Id, selectedFolders, unselectedFolders, cancellationToken);
            if (!IsRequestCurrent(generation, cancellationToken))
            {
                return;
            }

            UpdateFavoriteState(selectedFolders.Count != 0);
            FavoriteFolders = default;
        }
        catch (Exception ex)
        {
            this.Get<ILogger<VideoConnectorViewModel>>().LogError(ex, "尝试收藏视频时失败.");
        }
    }

    private void UpdateLikeState(bool value)
    {
        LikeCount = AdjustCommunityCount(LikeCount, IsLiked, value);
        IsLiked = value;
    }

    private void UpdateCoinState(int count)
    {
        CoinCount = AdjustCommunityCount(CoinCount, IsCoined, true, count);
        IsCoined = true;
    }

    private void UpdateFavoriteState(bool value)
    {
        FavoriteCount = AdjustCommunityCount(FavoriteCount, IsFavorited, value);
        IsFavorited = value;
    }

    internal static double AdjustCommunityCount(double count, bool previous, bool current, int amount = 1)
        => Math.Max(0, count + (previous == current ? 0 : current ? amount : -amount));

    [RelayCommand]
    private void CopyVideoUrl()
    {
        var url = GetWebLink();
        var dp = new DataPackage();
        dp.SetText(url);
        dp.SetWebLink(new Uri(url));
        Clipboard.SetContent(dp);
        this.Get<AppViewModel>().ShowTipCommand.Execute((ResourceToolkit.GetLocalizedString(StringNames.Copied), InfoType.Success));
    }

    [RelayCommand]
    private async Task AddToViewLaterAsync()
    {
        var generation = _requestGeneration;
        var cancellationToken = _initializationCancellation;
        if (!IsRequestCurrent(generation, cancellationToken))
        {
            return;
        }

        try
        {
            await this.Get<IViewLaterService>().AddAsync(_view.Information.Identifier.Id, cancellationToken);
            if (!IsRequestCurrent(generation, cancellationToken))
            {
                return;
            }

            this.Get<AppViewModel>().ShowTipCommand.Execute((ResourceToolkit.GetLocalizedString(StringNames.AddViewLaterSucceed), InfoType.Success));
        }
        catch (Exception ex)
        {
            if (!IsRequestCurrent(generation, cancellationToken))
            {
                return;
            }

            this.Get<ILogger<VideoItemViewModel>>().LogError(ex, "添加稍后再看失败");
            this.Get<AppViewModel>().ShowTipCommand.Execute((ResourceToolkit.GetLocalizedString(StringNames.AddViewLaterFailed), InfoType.Error));
        }
    }

    [RelayCommand]
    private void ShareVideoUrl()
    {
        var handle = this.Get<AppViewModel>().ActivatedWindow.GetWindowHandle();
        var transferManager = DataTransferManagerInterop.GetForWindow(handle);
        transferManager.DataRequested += OnTransferDataRequested;
        DataTransferManagerInterop.ShowShareUIForWindow(handle);

        void OnTransferDataRequested(DataTransferManager sender, DataRequestedEventArgs args)
        {
            var url = GetWebLink();
            var dp = new DataPackage();
            dp.SetText(url);
            dp.SetWebLink(new Uri(url));
            dp.Properties.Title = Title;
            dp.Properties.Description = Description;
            dp.Properties.Thumbnail = RandomAccessStreamReference.CreateFromUri(_view.Information.Identifier.Cover.Uri);
            args.Request.Data = dp;
            sender.DataRequested -= OnTransferDataRequested;
        }
    }

    [RelayCommand]
    private Task OpenInBrowserAsync()
        => Launcher.LaunchUriAsync(new Uri(GetWebLink())).AsTask();

    [RelayCommand]
    private void OpenUserSpace()
    {
        var profile = _view.Information.Publisher.User;
        this.Get<NavigationViewModel>().NavigateToOver(typeof(UserSpacePage), profile);
    }

    internal void OpenCollectionInUserSpace(Richasy.BiliKernel.Models.Media.VideoSeason? season, string? displayTitle)
    {
        var ownerProfile = _view?.Information.Publisher?.User;
        var ownerId = !string.IsNullOrWhiteSpace(season?.CollectionOwnerId)
            ? season.CollectionOwnerId
            : ownerProfile?.Id;
        if (string.IsNullOrWhiteSpace(ownerId))
        {
            if (ownerProfile is not null)
            {
                this.Get<NavigationViewModel>().NavigateToOver(typeof(UserSpacePage), ownerProfile);
            }

            return;
        }

        var profile = ownerProfile is not null && string.Equals(ownerProfile.Id, ownerId, StringComparison.Ordinal)
            ? ownerProfile
            : new UserProfile(ownerId, UpName ?? string.Empty, default);

        Services.UserSpace.UserSpaceCollection? targetCollection = null;
        if (!string.IsNullOrWhiteSpace(season?.CollectionId))
        {
            Uri.TryCreate(season.CollectionCover, UriKind.Absolute, out var coverUri);
            var totalCount = season.TotalEpisodeCount > 0 ? (long?)season.TotalEpisodeCount : season.Videos?.Count;
            targetCollection = new Services.UserSpace.UserSpaceCollection(
                Services.UserSpace.UserCollectionKind.Season,
                season.CollectionId,
                ownerId,
                string.IsNullOrWhiteSpace(displayTitle) ? season.CollectionTitle : displayTitle,
                coverUri,
                totalCount);
        }

        var request = new Services.UserSpace.UserSpaceNavigationRequest(
            profile,
            Services.UserSpace.UserSpaceTab.Collections,
            targetCollection);
        this.Get<NavigationViewModel>().NavigateToOver(typeof(UserSpacePage), request);
    }

    [RelayCommand]
    private void Pin()
    {
        var pinItem = new PinItem(_view.Information.Identifier.Id, _view.Information.Identifier.Title, _view.Information.Identifier.Cover.Uri.ToString(), PinContentType.Video);
        this.Get<PinnerViewModel>().AddItemCommand.Execute(pinItem);
    }

    [RelayCommand]
    private void CopyTitle()
    {
        var dp = new DataPackage();
        dp.SetText(Title);
        Clipboard.SetContent(dp);
        this.Get<AppViewModel>().ShowTipCommand.Execute((ResourceToolkit.GetLocalizedString(StringNames.Copied), InfoType.Success));
    }

    [RelayCommand]
    private void CopyBvId()
    {
        var id = !string.IsNullOrWhiteSpace(BvId) ? BvId.Trim() : $"av{AvId}";
        if (string.IsNullOrWhiteSpace(id))
        {
            return;
        }

        var dp = new DataPackage();
        dp.SetText(id);
        Clipboard.SetContent(dp);
        this.Get<AppViewModel>().ShowTipCommand.Execute((ResourceToolkit.GetLocalizedString(StringNames.Copied), InfoType.Success));
    }

    [RelayCommand]
    private void Refresh()
    {
        if (!IsRequestCurrent(_requestGeneration, _initializationCancellation)
            || Parent.IsConnecting
            || Parent.IsPlaybackClosing
            || _snapshot is null)
        {
            return;
        }

        if (Parent.Player?.Position is > 0)
        {
            _snapshot.StartPosition = (int)Parent.Player.Position;
        }

        Parent.InitializeCommand.Execute(_snapshot);
    }
}
