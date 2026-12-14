// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.Models;
using BiliCopilot.UI.Models.Constants;
using BiliCopilot.UI.Platform.Settings;
using BiliCopilot.UI.Toolkits;
using BiliCopilot.UI.ViewModels.Components;
using BiliCopilot.UI.ViewModels.Items;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Richasy.BiliKernel.Bili.Authorization;
using Richasy.BiliKernel.Bili.Media;
using Richasy.BiliKernel.Bili.User;
using Richasy.BiliKernel.Models;
using Richasy.BiliKernel.Models.Media;
using Richasy.MpvKernel.Player;
using Richasy.WinUIKernel.Share.ViewModels;
using System.Globalization;

namespace BiliCopilot.UI.ViewModels.Core;

public sealed partial class VideoConnectorViewModel(
    PlayerViewModel parent,
    IPlayerService playerService,
    IRelationshipService relationshipService,
    IFavoriteService favoriteService,
    IViewLaterService viewLaterService,
    IBiliTokenResolver tokenResolver,
    AppViewModel app,
    NavigationViewModel navigation,
    PinnerViewModel pinner,
    ILogger<VideoConnectorViewModel> logger,
    ILogger<VideoItemViewModel> videoItemLogger,
    IAppSettingsService appSettings,
    Func<CommentMainViewModel> createComments) : ViewModelBase, IPlayerConnectorViewModel
{
    private readonly CommentMainViewModel _comments = createComments();
    private long _requestGeneration;
    private CancellationToken _initializationCancellation;
    private bool _requestsInvalidated = true;

    public async Task InitializeAsync(MediaSnapshot snapshot, IMpvMediaSourceResolver sourceResolver, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        InvalidateRequests();
        var generation = _requestGeneration;
        _initializationCancellation = cancellationToken;
        _requestsInvalidated = false;
        _snapshot = snapshot;
        ClearView();
        IsLoading = true;
        try
        {
            await LoadItemDetailAsync(snapshot, generation, cancellationToken);
            ThrowIfRequestInvalid(generation, cancellationToken);

            var prev = FindPrevVideo();
            var next = FindNextVideo();
            var prevName = prev is VideoPart part ? part.Identifier.Title : prev is VideoInformation video ? video.Identifier.Title : default;
            var nextName = next is VideoPart part2 ? part2.Identifier.Title : next is VideoInformation video2 ? video2.Identifier.Title : default;
            var initArgs = new PlaylistInitializedEventArgs(prev != null, next != null, prevName, nextName);
            PlaylistInitialized?.Invoke(this, initArgs);
        }
        finally
        {
            if (generation == _requestGeneration)
            {
                IsLoading = false;
            }
        }
    }

    /// <summary>Synchronously detach pending media/comment results. Call on the UI thread.</summary>
    public void InvalidateRequests()
    {
        _requestsInvalidated = true;
        _requestGeneration++;
        _comments.InvalidateRequests();
        IsLoading = false;
    }

    private bool IsRequestCurrent(long generation, CancellationToken cancellationToken)
        => !_requestsInvalidated && generation == _requestGeneration && !cancellationToken.IsCancellationRequested && !Parent.IsPlaybackClosing;

    private void ThrowIfRequestInvalid(long generation, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsRequestCurrent(generation, cancellationToken))
        {
            throw new OperationCanceledException("The media request was superseded.", cancellationToken);
        }
    }

    public async Task PlayNextAsync()
    {
        if (IsLoading || Parent.IsConnecting || Parent.IsPlaybackClosing || !IsRequestCurrent(_requestGeneration, _initializationCancellation))
        {
            return;
        }

        var next = FindNextVideo();
        if (next is null)
        {
            return;
        }

        if (next is VideoPart part)
        {
            _snapshot.PreferPart = part;
            _snapshot.StartPosition = 0;
            await Parent.InitializeAsync(_snapshot);
            return;
        }
        else if (next is VideoInformation video)
        {
            await Parent.InitializeAsync(new MediaSnapshot(video, IsPrivatePlay) { Playlist = _snapshot.Playlist, Type = BiliMediaType.Video });
        }

    }

    public async Task PlayPreviousAsync()
    {
        if (IsLoading || Parent.IsConnecting || Parent.IsPlaybackClosing || !IsRequestCurrent(_requestGeneration, _initializationCancellation))
        {
            return;
        }

        var next = FindPrevVideo();
        if (next is null)
        {
            return;
        }

        if (next is VideoPart part)
        {
            _snapshot.PreferPart = part;
            _snapshot.StartPosition = 0;
            await Parent.InitializeAsync(_snapshot);
            return;
        }
        else if (next is VideoInformation video)
        {
            await Parent.InitializeAsync(new MediaSnapshot(video, IsPrivatePlay) { Playlist = _snapshot.Playlist, Type = BiliMediaType.Video });
        }

    }

    internal async Task<bool> PlayNextInLoopAsync()
    {
        if (IsLoading || Parent.IsConnecting || !IsRequestCurrent(_requestGeneration, _initializationCancellation))
            return false;

        var parts = PartSection?.Parts;
        var partIndex = parts?.IndexOf(_part) ?? -1;
        if (partIndex >= 0 && partIndex + 1 < parts!.Count)
        {
            _snapshot.PreferPart = parts[partIndex + 1];
            _snapshot.StartPosition = 0;
            await Parent.InitializeAsync(_snapshot);
            return true;
        }

        var playlist = _snapshot.Playlist;
        var playlistIndex = playlist?.FindIndex(item => item.Video?.Identifier.Id == AvId) ?? -1;
        var seasonItems = SeasonSection?.Items;
        var seasonIndex = seasonItems?.FindIndex(item => item.IsSelected) ?? -1;
        var next = playlistIndex >= 0 && playlist!.Count > 1 ? playlist[(playlistIndex + 1) % playlist.Count].Video
            : seasonIndex >= 0 && seasonItems!.Count > 1 ? seasonItems[(seasonIndex + 1) % seasonItems.Count].Data
            : null;
        if (next is not null)
        {
            var launch = new MediaSnapshot(next, IsPrivatePlay) { Playlist = playlist, PreferPartNumber = 1, StartPosition = 0 };
            await Parent.InitializeAsync(launch);
            return true;
        }

        if (parts is not { Count: > 1 }) return false;
        _snapshot.PreferPart = parts[0];
        _snapshot.StartPosition = 0;
        await Parent.InitializeAsync(_snapshot);
        return true;
    }

    [RelayCommand]
    private void OpenPanel()
        => RequestOpenExtraPanel?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private void SelectSection(IPlayerSectionDetailViewModel section)
    {
        if (!IsRequestCurrent(_requestGeneration, _initializationCancellation) || section is null || section == SelectedSection || Sections?.Contains(section) != true)
        {
            return;
        }

        SelectedSection = section;
        SelectedSection.TryFirstLoadCommand.Execute(default);
    }

    private void PlayItem(PlaylistMediaViewModel vm)
    {
        if (!IsRequestCurrent(_requestGeneration, _initializationCancellation) || vm.Data.Video.Identifier.Id == _snapshot.Video.Identifier.Id)
        {
            return;
        }

        NewMediaRequest?.Invoke(this, vm.Data);
    }

    private async Task LoadItemDetailAsync(MediaSnapshot snapshot, long generation, CancellationToken cancellationToken)
    {
        try
        {
            var view = await playerService.GetVideoPageDetailAsync(snapshot.Video.Identifier, cancellationToken);
            ThrowIfRequestInvalid(generation, cancellationToken);

            _view = view;
            _part = view.IsInteractiveVideo
                ? view.Parts?.FirstOrDefault()
                : FindInitialPart(snapshot.PreferPart?.Identifier.Id, snapshot.PreferPart is null ? snapshot.PreferPartNumber : null);
            UpdateProperties();
            ThrowIfRequestInvalid(generation, cancellationToken);
            InitializeView(_view);
            ThrowIfRequestInvalid(generation, cancellationToken);
            InitializeSections();
            if (_part is { } part)
            {
                _ = UpdateOnlineCountAsync(view.Information.Identifier.Id, part.Identifier.Id, generation, cancellationToken);
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            ThrowIfRequestInvalid(generation, cancellationToken);
            logger.LogError(ex, "获取视频信息失败");
            throw;
        }
    }

    private async Task UpdateOnlineCountAsync(string aid, string cid, long generation, CancellationToken cancellationToken)
    {
        try
        {
            var viewer = await playerService.GetOnlineViewerAsync(aid, cid, cancellationToken);
            if (viewer.Count > 0 && IsRequestCurrent(generation, cancellationToken))
            {
                OnlineCountText = string.Format(CultureInfo.CurrentCulture,
                    ResourceToolkit.GetLocalizedString(StringNames.OnlineViewerCountTemplate), AppToolkit.FormatCount(viewer.Count));
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Online viewer count unavailable ({ex.GetType().Name}).");
        }
    }

    private VideoPart? FindInitialPart(string? initialPartId = default, int? initialPartNumber = default)
    {
        if (_view.Parts?.Count == 1)
        {
            return _view.Parts[0];
        }

        VideoPart? part = default;
        if (!string.IsNullOrEmpty(initialPartId))
        {
            part = _view.Parts.FirstOrDefault(p => p.Identifier.Id == initialPartId);
        }
        else if (initialPartNumber is > 0 && _view.Parts is { Count: > 0 } parts && initialPartNumber <= parts.Count)
        {
            part = parts[initialPartNumber.Value - 1];
        }

        if (part == null)
        {
            var historyPartId = _view.Progress is { Status: not PlayerProgressStatus.NotStarted } progress ? progress.Cid : null;
            var autoLoadHistory = appSettings.ReadLocalSetting(SettingNames.AutoLoadHistory, true);
            if (!string.IsNullOrEmpty(historyPartId) && (autoLoadHistory || _snapshot.IsHistoryStartPosition))
            {
                part = _view.Parts.FirstOrDefault(p => p.Identifier.Id == historyPartId);
            }

            if (part is null && _snapshot.IsHistoryStartPosition
                && _snapshot.Video.GetExtensionIfNotNull<long>(VideoExtensionDataId.Cid) is > 0 and var cardCid)
            {
                var cid = cardCid.ToString(CultureInfo.InvariantCulture);
                part = _view.Parts.FirstOrDefault(p => p.Identifier.Id == cid);
            }
        }

        return part ?? _view.Parts.FirstOrDefault();
    }

    private void UpdateProperties()
    {
        Title = _view.Information.Identifier.Title;
        var normalizedDescription = NormalizeDescription(_view.Information.GetExtensionIfNotNull<string>(VideoExtensionDataId.Description));
        Subtitle = string.IsNullOrEmpty(normalizedDescription) ? _view.Information.Publisher.User.Name : normalizedDescription;
        Description = normalizedDescription;
        Cover = _view.Information.Identifier.Cover?.Uri;
        var collection = _view.Seasons?.FirstOrDefault(season =>
            season.Videos.Any(video => video.Identifier.Id == _view.Information.Identifier.Id));
        var args = SystemMediaMetadataFormatter.CreateVideo(Title, _view.Information.Publisher.User.Name, Cover,
            _view.Information.GetExtensionIfNotNull<string>(VideoExtensionDataId.TagName),
            collection?.CollectionTitle ?? collection?.Title, _part?.Identifier.Title,
            _view.Parts?.Count > 1 ? _part?.Index : null);
        PropertiesUpdated?.Invoke(this, args);
    }
}
