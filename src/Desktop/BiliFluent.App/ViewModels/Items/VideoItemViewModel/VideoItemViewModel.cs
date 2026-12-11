// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.Models;
using BiliCopilot.UI.Models.Constants;
using BiliCopilot.UI.Pages.Overlay;
using BiliCopilot.UI.Services.Favorites;
using BiliCopilot.UI.Services.WatchRecords;
using BiliCopilot.UI.Toolkits;
using BiliCopilot.UI.ViewModels.Core;
using CommunityToolkit.Mvvm.Input;
using Humanizer;
using Microsoft.Extensions.Logging;
using Richasy.BiliKernel.Bili.User;
using Richasy.BiliKernel.Models.Media;
using Richasy.WinUIKernel.Share.Base;
using Richasy.WinUIKernel.Share.ViewModels;
using System.Globalization;
using Windows.ApplicationModel.DataTransfer;
using Windows.Globalization;
using WinRT;

namespace BiliCopilot.UI.ViewModels.Items;

/// <summary>
/// 视频项视图模型.
/// </summary>
[GeneratedBindableCustomProperty]
public sealed partial class VideoItemViewModel : ViewModelBase<VideoInformation>
{
    private static readonly CultureInfo ZhCnCulture = CultureInfo.GetCultureInfo("zh-CN");
    private static readonly Lazy<CultureInfo> PrimaryLanguageCulture = new(static () =>
    {
        var languages = ApplicationLanguages.Languages;
        return languages.Count > 0 ? CultureInfo.GetCultureInfo(languages[0]) : CultureInfo.CurrentUICulture;
    });

    private readonly Action<VideoItemViewModel>? _removeAction;
    private readonly VideoFavoriteFolder? _favFolder;
    private readonly Action<VideoItemViewModel>? _playAction;
    private readonly int _favPageNumber;
    private InvalidFavoriteMetadata? _restoredMetadata;

    /// <summary>
    /// Initializes a new instance of the <see cref="VideoItemViewModel"/> class.
    /// </summary>
    public VideoItemViewModel(
        VideoInformation info,
        VideoCardStyle style,
        Action<VideoItemViewModel> removeAction = default,
        VideoFavoriteFolder? favFolder = default,
        Action<VideoItemViewModel>? playAction = default,
        int favPageNumber = 0,
        bool startAsRestoring = false)
        : base(info)
    {
        _removeAction = removeAction;
        _favFolder = favFolder;
        _playAction = playAction;
        _favPageNumber = favPageNumber;
        Style = style;
        Title = info.Identifier.Title ?? string.Empty;
        Cover = info.Identifier.Cover?.Uri;
        Author = info.Publisher?.User?.Name;
        Avatar = info.Publisher?.User?.Avatar?.Uri;
        Duration = info.Duration is > 0
            ? AppToolkit.FormatDuration(TimeSpan.FromSeconds(info.Duration.Value))
            : null;
        PublishRelativeTime = info.PublishTime?.Humanize(culture: PrimaryLanguageCulture.Value);
        PlayCount = info.CommunityInformation?.PlayCount;
        DanmakuCount = info.CommunityInformation?.DanmakuCount;
        LikeCount = info.CommunityInformation?.LikeCount;
        TagName = info.GetExtensionIfNotNull<string?>(VideoExtensionDataId.TagName);
        RecommendReason = info.GetExtensionIfNotNull<string?>(VideoExtensionDataId.RecommendReason);
        Subtitle = info.GetExtensionIfNotNull<string?>(VideoExtensionDataId.Subtitle);
        var collectTime = info.GetExtensionIfNotNull<DateTimeOffset?>(VideoExtensionDataId.CollectTime);
        if (collectTime.HasValue && collectTime.Value != default)
        {
            CollectTime = collectTime.Value.Humanize(default, ZhCnCulture);
        }

        IsUserValid = info.Publisher?.User is not null;
        var progress = info.GetExtensionIfNotNull<int?>(VideoExtensionDataId.Progress);
        if (progress is > 0)
        {
            ProgressText = AppToolkit.FormatDuration(TimeSpan.FromSeconds(progress.Value));
        }

        CardMetaText = style switch
        {
            VideoCardStyle.Recommend or VideoCardStyle.Rank or VideoCardStyle.Partition or VideoCardStyle.Search => TagName,
            VideoCardStyle.Hot => Subtitle,
            VideoCardStyle.History when !string.IsNullOrWhiteSpace(CollectTime) => $"{CollectTime} {ResourceToolkit.GetLocalizedString(StringNames.Play)}",
            _ => null,
        };
        CardBottomRightText = style is VideoCardStyle.Rank or VideoCardStyle.Partition or VideoCardStyle.Search or VideoCardStyle.Favorite
            ? PublishRelativeTime
            : null;
        PlayerSecondaryText = style == VideoCardStyle.PlayerSeason
            ? (!string.IsNullOrWhiteSpace(PublishRelativeTime) ? PublishRelativeTime : Author)
            : (!string.IsNullOrWhiteSpace(Author) ? Author : PublishRelativeTime);

        IsInvalidFavorite = style == VideoCardStyle.Favorite
            && info.GetExtensionIfNotNull<bool>(VideoExtensionDataId.IsInvalidFavorite);
        if (IsInvalidFavorite)
        {
            InvalidFavoriteDescription = InvalidFavoriteRestoreParser.NormalizeDescription(
                info.GetExtensionIfNotNull<string?>(VideoExtensionDataId.Description));
            if (startAsRestoring)
            {
                IsRestoringInvalidFavorite = true;
            }
        }
        else if (style is VideoCardStyle.ViewLater or VideoCardStyle.History or VideoCardStyle.Favorite)
        {
            WatchMark = VideoWatchMarkHelper.Resolve(info, VideoWatchMarkHelper.TryGetIndex());
        }

        UpdateInvalidFavoriteVisualState();
        TitleToolTip = BuildTitleToolTip();
    }

    internal int FavPageNumber => _favPageNumber;

    internal void RefreshWatchMark(WatchRecordIndex? index = null)
    {
        if (IsInvalidFavorite)
        {
            WatchMark = null;
            return;
        }

        WatchMark = VideoWatchMarkHelper.Resolve(Data, index ?? VideoWatchMarkHelper.TryGetIndex());
    }

    internal void SetInvalidFavoriteRestoring(bool isRestoring)
    {
        if (!IsInvalidFavorite)
        {
            return;
        }

        IsRestoringInvalidFavorite = isRestoring;
    }

    internal bool ApplyInvalidFavoriteMetadata(InvalidFavoriteMetadata? metadata)
    {
        if (!IsInvalidFavorite)
        {
            return false;
        }

        if (metadata is not null && metadata.HasRestoredContent)
        {
            _restoredMetadata = metadata;
            if (!string.IsNullOrWhiteSpace(metadata.Title))
            {
                Title = metadata.Title;
            }

            if (metadata.CoverUri is not null)
            {
                Cover = metadata.CoverUri;
            }

            if (!string.IsNullOrWhiteSpace(metadata.Author))
            {
                Author = metadata.Author;
            }

            if (!string.IsNullOrWhiteSpace(metadata.Description))
            {
                InvalidFavoriteDescription = metadata.Description;
            }

            IsInvalidFavoriteRestored = !string.IsNullOrWhiteSpace(metadata.Title) || metadata.CoverUri is not null;
        }

        IsRestoringInvalidFavorite = false;
        TitleToolTip = BuildTitleToolTip();
        return IsInvalidFavoriteRestored;
    }

    partial void OnAuthorChanged(string? value)
    {
        OnPropertyChanged(nameof(DisplayAuthor));
        OnPropertyChanged(nameof(ShowAuthorRow));
    }

    partial void OnIsInvalidFavoriteChanged(bool value)
        => UpdateInvalidFavoriteVisualState();

    partial void OnIsRestoringInvalidFavoriteChanged(bool value)
        => UpdateInvalidFavoriteVisualState();

    private void UpdateInvalidFavoriteVisualState()
    {
        OnPropertyChanged(nameof(ShowInvalidFavoriteVisual));
        CoverOpacity = ShowInvalidFavoriteVisual ? 0.60 : 1.0;
        TitleOpacity = ShowInvalidFavoriteVisual ? 0.56 : 1.0;
        if (IsInvalidFavorite && WatchMark is not null)
        {
            WatchMark = null;
        }
    }

    [RelayCommand]
    private void Play()
    {
        if (IsInvalidFavorite)
        {
            this.Get<AppViewModel>().ShowMainWindowTipCommand.Execute((ResourceToolkit.GetLocalizedString(StringNames.InvalidFavoriteCannotPlayTip), InfoType.Warning));
            return;
        }

        if (_playAction is not null)
        {
            _playAction(this);
            return;
        }

        this.Get<AppViewModel>().OpenPlayerCommand.Execute(CreatePlaybackSnapshot(isPrivate: false));
    }

    [RelayCommand]
    private void PlayInPrivate()
    {
        if (IsInvalidFavorite)
        {
            this.Get<AppViewModel>().ShowMainWindowTipCommand.Execute((ResourceToolkit.GetLocalizedString(StringNames.InvalidFavoriteCannotPlayTip), InfoType.Warning));
            return;
        }

        if (_playAction is not null)
        {
            _playAction(this);
            return;
        }

        this.Get<AppViewModel>().OpenPlayerCommand.Execute(CreatePlaybackSnapshot(isPrivate: true));
    }

    [RelayCommand]
    private Task OpenInNewWindowAsync()
        => this.Get<AppViewModel>().OpenIndependentPlayerAsync(CreatePlaybackSnapshot(isPrivate: false));

    private MediaSnapshot CreatePlaybackSnapshot(bool isPrivate)
    {
        var snapshot = new MediaSnapshot(Data, isPrivate);
        var progress = Data.GetExtensionIfNotNull<int?>(VideoExtensionDataId.Progress);
        if (Style == VideoCardStyle.History && progress is > 0
            && (Data.Duration is not > 0 || progress < Data.Duration))
        {
            snapshot.SetHistoryStartPosition(progress);
        }

        return snapshot;
    }

    [RelayCommand]
    private void ShowUserSpace()
    {
        if (Data.Publisher?.User is not null)
        {
            this.Get<NavigationViewModel>().NavigateToOver(typeof(UserSpacePage), Data.Publisher.User);
        }
    }

    [RelayCommand]
    private async Task AddToViewLaterAsync()
    {
        try
        {
            await this.Get<IViewLaterService>().AddAsync(Data.Identifier.Id);
            this.Get<AppViewModel>().ShowMainWindowTipCommand.Execute((ResourceToolkit.GetLocalizedString(StringNames.AddViewLaterSucceed), InfoType.Success));
        }
        catch (Exception ex)
        {
            this.Get<ILogger<VideoItemViewModel>>().LogError(ex, "添加稍后再看失败");
            this.Get<AppViewModel>().ShowMainWindowTipCommand.Execute((ResourceToolkit.GetLocalizedString(StringNames.AddViewLaterFailed), InfoType.Error));
        }
    }

    [RelayCommand]
    private async Task RemoveViewLaterAsync()
    {
        try
        {
            await this.Get<IViewLaterService>().RemoveAsync([Data.Identifier.Id]);
            _removeAction?.Invoke(this);
        }
        catch (Exception ex)
        {
            this.Get<ILogger<VideoItemViewModel>>().LogError(ex, "移除稍后再看视频失败");
            this.Get<AppViewModel>().ShowMainWindowTipCommand.Execute((ResourceToolkit.GetLocalizedString(StringNames.FailedToRemoveVideoFromViewLater), InfoType.Error));
        }
    }

    [RelayCommand]
    private async Task RemoveHistoryAsync()
    {
        try
        {
            await this.Get<IViewHistoryService>().RemoveVideoHistoryItemAsync(Data);
            _removeAction?.Invoke(this);
        }
        catch (Exception ex)
        {
            this.Get<ILogger<VideoItemViewModel>>().LogError(ex, "移除历史记录视频失败");
            this.Get<AppViewModel>().ShowMainWindowTipCommand.Execute((ResourceToolkit.GetLocalizedString(StringNames.FailedToRemoveVideoFromHistory), InfoType.Error));
        }
    }

    [RelayCommand]
    private async Task RemoveFavoriteAsync()
    {
        try
        {
            await this.Get<IFavoriteService>().RemoveVideoAsync(_favFolder, Data.Identifier);
            _removeAction?.Invoke(this);
        }
        catch (Exception ex)
        {
            this.Get<ILogger<VideoItemViewModel>>().LogError(ex, "移除收藏视频失败");
            this.Get<AppViewModel>().ShowMainWindowTipCommand.Execute((ResourceToolkit.GetLocalizedString(StringNames.FailedToRemoveVideoFromFavorite), InfoType.Error));
        }
    }

    [RelayCommand]
    private async Task OpenInBroswerAsync()
        => await Windows.System.Launcher.LaunchUriAsync(GetWebUri()).AsTask();

    [RelayCommand]
    private void CopyUri()
    {
        var dp = new DataPackage();
        dp.SetText(GetWebUri().ToString());
        dp.SetWebLink(GetWebUri());
        Clipboard.SetContent(dp);
        this.Get<AppViewModel>().ShowMainWindowTipCommand.Execute((ResourceToolkit.GetLocalizedString(StringNames.Copied), InfoType.Success));
    }

    [RelayCommand]
    private void Pin()
    {
        var pinItem = new PinItem(Data.Identifier.Id, Data.Identifier.Title, Data.Identifier.Cover.Uri.ToString(), PinContentType.Video);
        this.Get<PinnerViewModel>().AddItemCommand.Execute(pinItem);
    }

    [RelayCommand]
    private void CopyAvCode()
    {
        var avCode = InvalidFavoriteRestoreParser.TryNormalizePositiveAid(Data.Identifier.Id, out var aid)
            ? $"av{aid}"
            : $"av{Data.Identifier.Id}";
        var dp = new DataPackage();
        dp.SetText(avCode);
        Clipboard.SetContent(dp);
        this.Get<AppViewModel>().ShowMainWindowTipCommand.Execute((ResourceToolkit.GetLocalizedString(StringNames.Copied), InfoType.Success));
    }

    [RelayCommand]
    private void CopyInvalidVideoInfo()
    {
        var metadata = _restoredMetadata ?? new InvalidFavoriteMetadata
        {
            Aid = Data.Identifier.Id,
            BvId = Data.BvId,
            Title = InvalidFavoriteRestoreParser.NormalizeTitle(Title),
            CoverUri = Cover,
            Author = InvalidFavoriteRestoreParser.NormalizeAuthor(Author),
            Description = InvalidFavoriteDescription,
            Source = InvalidFavoriteSource.None,
            ArchiveUri = InvalidFavoriteRestoreParser.BuildArchiveUri(Data.Identifier.Id),
        };

        var formatted = InvalidFavoriteRestoreParser.FormatClipboardInfo(metadata, Title, Author);
        var dp = new DataPackage();
        dp.SetText(formatted);
        Clipboard.SetContent(dp);
        this.Get<AppViewModel>().ShowMainWindowTipCommand.Execute((ResourceToolkit.GetLocalizedString(StringNames.Copied), InfoType.Success));
    }

    [RelayCommand]
    private async Task OpenInBiliPlusAsync()
    {
        var archiveUri = _restoredMetadata?.ArchiveUri
            ?? InvalidFavoriteRestoreParser.BuildArchiveUri(Data.Identifier.Id);
        if (archiveUri is not null)
        {
            await Windows.System.Launcher.LaunchUriAsync(archiveUri).AsTask();
        }
    }

    [RelayCommand]
    private async Task RetryRestoreInvalidFavoriteAsync()
    {
        if (!IsInvalidFavorite || IsRestoringInvalidFavorite)
        {
            return;
        }

        SetInvalidFavoriteRestoring(true);
        try
        {
            var metadata = await this.Get<IInvalidFavoriteRestoreService>()
                .RestoreSingleAsync(_favFolder, _favPageNumber, Data, forceRefresh: true);
            var restored = ApplyInvalidFavoriteMetadata(metadata);
            this.Get<AppViewModel>().ShowMainWindowTipCommand.Execute(restored
                ? (ResourceToolkit.GetLocalizedString(StringNames.InvalidFavoriteRestoreSuccessTip), InfoType.Success)
                : (ResourceToolkit.GetLocalizedString(StringNames.InvalidFavoriteRestoreNotFoundTip), InfoType.Information));
        }
        catch (Exception ex)
        {
            this.Get<ILogger<VideoItemViewModel>>().LogWarning(ex, "手动查询失效收藏视频信息失败");
            ApplyInvalidFavoriteMetadata(null);
            this.Get<AppViewModel>().ShowMainWindowTipCommand.Execute((ResourceToolkit.GetLocalizedString(StringNames.InvalidFavoriteRestoreNotFoundTip), InfoType.Warning));
        }
    }

    private string BuildTitleToolTip()
    {
        if (!IsInvalidFavorite)
        {
            return Title;
        }

        var sb = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(Title))
        {
            sb.AppendLine(Title.Trim());
        }

        var idParts = new List<string>(2);
        if (InvalidFavoriteRestoreParser.TryNormalizePositiveAid(Data.Identifier.Id, out var aid))
        {
            idParts.Add($"av{aid}");
        }

        var bvid = _restoredMetadata?.BvId ?? Data.BvId;
        if (!string.IsNullOrWhiteSpace(bvid))
        {
            idParts.Add(bvid.Trim());
        }

        if (idParts.Count > 0)
        {
            sb.AppendLine(string.Join(" · ", idParts));
        }

        if (!string.IsNullOrWhiteSpace(InvalidFavoriteDescription))
        {
            sb.Append(InvalidFavoriteDescription.Trim());
        }

        var result = sb.ToString().Trim();
        return string.IsNullOrEmpty(result) ? Title : result;
    }

    private Uri GetWebUri()
    {
        var shortLink = Data.GetExtensionIfNotNull<string>(VideoExtensionDataId.ShortLink);
        return string.IsNullOrEmpty(shortLink) ? new Uri($"https://www.bilibili.com/video/av{Data.Identifier.Id}") : new Uri(shortLink);
    }
}
