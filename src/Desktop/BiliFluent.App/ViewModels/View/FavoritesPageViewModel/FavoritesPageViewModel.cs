// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.Pages.Overlay;
using BiliCopilot.UI.Toolkits;
using BiliCopilot.UI.ViewModels.Components;
using BiliCopilot.UI.ViewModels.Items;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Richasy.BiliKernel.Bili.User;
using Richasy.BiliKernel.Models;

namespace BiliCopilot.UI.ViewModels.View;

/// <summary>
/// 收藏页面视图模型.
/// </summary>
public sealed partial class FavoritesPageViewModel : LayoutPageViewModelBase
{
    /// <summary>
    /// Initializes a new instance of the <see cref="FavoritesPageViewModel"/> class.
    /// </summary>
    public FavoritesPageViewModel(
        IFavoriteService service,
        ILogger<FavoritesPageViewModel> logger)
    {
        _service = service;
        _logger = logger;
    }

    /// <inheritdoc/>
    protected override string GetPageKey() => nameof(FavoritesPage);

    [RelayCommand]
    private async Task InitializeAsync()
    {
        if (IsLoading)
        {
            return;
        }

        if (Sections.Count > 0)
        {
            RestoreSelection();
            if (CurrentSection is VideoFavoriteSectionDetailViewModel currentVideoSection)
            {
                currentVideoSection.EnsurePendingInvalidRestores();
            }

            SectionInitialized?.Invoke(this, EventArgs.Empty);
            return;
        }

        IsLoading = true;
        Sections.Add(new PgcFavoriteSectionDetailViewModel(PgcFavoriteType.Anime, _service));
        Sections.Add(new PgcFavoriteSectionDetailViewModel(PgcFavoriteType.Cinema, _service));
        await InitializeVideoFoldersAsync();
        IsLoading = false;
        RestoreSelection();
        SectionInitialized?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        if (IsLoading)
        {
            return;
        }

        foreach (var videoSection in Sections.OfType<VideoFavoriteSectionDetailViewModel>())
        {
            videoSection.CancelPendingRestore();
        }

        CurrentSection = null;
        Sections.Clear();
        await InitializeAsync();
    }

    [RelayCommand]
    private void SelectSection(IFavoriteSectionDetailViewModel vm)
        => ApplySelection(vm, remember: true);

    private void ApplySelection(IFavoriteSectionDetailViewModel? vm, bool remember = false)
    {
        if (vm is null || vm == CurrentSection)
        {
            return;
        }

        if (CurrentSection is VideoFavoriteSectionDetailViewModel previousVideoSection)
        {
            previousVideoSection.CancelPendingRestore();
        }

        if (remember)
        {
            SettingsToolkit.WriteLocalSetting(Models.Constants.SettingNames.LastSelectedFavoriteSection, GetSectionKey(vm));
        }

        CurrentSection = vm;
        CurrentSection.TryFirstLoadCommand.Execute(default);
    }

    private static string GetSectionKey(IFavoriteSectionDetailViewModel vm) => vm switch
    {
        PgcFavoriteSectionDetailViewModel pgc => $"pgc_{pgc.Type}",
        VideoFavoriteSectionDetailViewModel video => $"video_{video.Data.Id}",
        UgcSeasonFavoriteSectionDetailViewModel ugc => $"ugc_{ugc.Data.Id}",
        _ => string.Empty,
    };

    private void RestoreSelection()
    {
        var key = RequestedSection is { } requested
            ? $"pgc_{requested}"
            : SettingsToolkit.ReadLocalSetting(Models.Constants.SettingNames.LastSelectedFavoriteSection, string.Empty);
        RequestedSection = null;
        var section = Sections.FirstOrDefault(p => GetSectionKey(p) == key)
            ?? Sections.OfType<VideoFavoriteSectionDetailViewModel>().FirstOrDefault()
            ?? (HasVideoFolderLoadError ? null : Sections.FirstOrDefault());
        ApplySelection(section);
    }

    private async Task InitializeVideoFoldersAsync()
    {
        HasVideoFolderLoadError = false;
        try
        {
            var (groups, defaultGroup) = await _service.GetVideoFavoriteGroupsAsync();
            var defaultGroupVM = new VideoFavoriteSectionDetailViewModel(defaultGroup.Folder, _service);
            defaultGroupVM.InjectFirstPageData(defaultGroup);
            var videoSections = new List<IFavoriteSectionDetailViewModel> { defaultGroupVM };

            foreach (var group in groups)
            {
                foreach (var folder in group.Folders ?? [])
                {
                    var folderVM = folder.IsUgcSeason == true
                        ? (IFavoriteSectionDetailViewModel)new UgcSeasonFavoriteSectionDetailViewModel(folder, _service)
                        : new VideoFavoriteSectionDetailViewModel(folder, _service);
                    videoSections.Add(folderVM);
                }
            }

            foreach (var section in videoSections)
            {
                Sections.Add(section);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "初始化视频收藏夹失败");
            HasVideoFolderLoadError = true;
        }
    }
}
