// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.Toolkits;
using BiliCopilot.UI.ViewModels.Core;
using BiliCopilot.UI.ViewModels.Items;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Richasy.BiliKernel.Bili.Search;
using Richasy.WinUIKernel.Share.ViewModels;

namespace BiliCopilot.UI.ViewModels.Components;

/// <summary>
/// 搜索视图模型.
/// </summary>
public sealed partial class SearchBoxViewModel : ViewModelBase
{
    /// <summary>
    /// Initializes a new instance of the <see cref="SearchBoxViewModel"/> class.
    /// </summary>
    public SearchBoxViewModel(
        ISearchService searchService,
        ILogger<SearchBoxViewModel> logger)
    {
        _searchService = searchService;
        _logger = logger;
    }

    /// <summary>
    /// 设置附加搜索区域（用于在特殊页面进行局部搜索）.
    /// </summary>
    public void SetExtraRegion(string regionId, string regionName)
    {
        if (_extraRegionId != regionId)
        {
            TryCancelSuggest();
            Suggestion.Clear();
        }

        _extraRegionId = regionId;
        _extraRegionName = regionName;
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task ReloadSuggestionsAsync()
    {
        TryCancelSuggest();
        using var cancellation = new CancellationTokenSource();
        _cancellationTokenSource = cancellation;
        var keyword = Keyword;
        try
        {
            await Task.Delay(180, cancellation.Token);
            if (keyword != Keyword)
            {
                return;
            }

            if (!string.IsNullOrEmpty(_extraRegionId))
            {
                Suggestion.Clear();
                Suggestion.Add(new("global", ResourceToolkit.GetLocalizedString(Models.Constants.StringNames.WholePartitions)) { Keyword = keyword, SearchContent = keyword });
                Suggestion.Add(new(_extraRegionId, _extraRegionName) { Keyword = keyword, SearchContent = keyword });
            }
            else if (!string.IsNullOrWhiteSpace(keyword))
            {
                var suggests = await _searchService.GetSearchSuggestsAsync(keyword, cancellation.Token);
                if (cancellation.IsCancellationRequested || keyword != Keyword)
                {
                    return;
                }

                Suggestion.Clear();
                foreach (var item in suggests ?? [])
                {
                    Suggestion.Add(new(item));
                }
            }
            else if (SettingsToolkit.ReadLocalSetting(Models.Constants.SettingNames.ShowSearchRecommend, true))
            {
                if (_recommendItems.Count == 0)
                {
                    var recommends = await _searchService.GetSearchRecommendsAsync();
                    if (cancellation.IsCancellationRequested || keyword != Keyword)
                    {
                        return;
                    }

                    _recommendItems.AddRange(recommends);
                }

                Suggestion.Clear();
                foreach (var item in _recommendItems)
                {
                    Suggestion.Add(new(new Richasy.BiliKernel.Models.Search.SearchSuggestItem(item.Text, item.Keyword)));
                }
            }
            else
            {
                _recommendItems.Clear();
                Suggestion.Clear();
            }
        }
        catch (Exception ex)
        {
            if (!cancellation.IsCancellationRequested)
            {
                _logger.LogError(ex, "尝试加载搜索建议时出错.");
            }
        }
        finally
        {
            if (ReferenceEquals(_cancellationTokenSource, cancellation))
            {
                _cancellationTokenSource = null;
            }
        }
    }

    [RelayCommand]
    private async Task LoadHotSearchAsync()
    {
        if (HotSearchItems.Count > 0)
        {
            return;
        }

        IsHotSearchLoading = true;
        try
        {
            var hotSearches = await _searchService.GetTotalHotSearchAsync(30);
            foreach (var item in hotSearches)
            {
                HotSearchItems.Add(item);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "尝试加载热搜榜单时出错.");
        }

        IsHotSearchLoading = false;
    }

    [RelayCommand]
    private void TryCancelSuggest()
    {
        _cancellationTokenSource?.Cancel();
    }

    [RelayCommand]
    private void Search(SearchSuggestItemViewModel vm)
    {
        var keyword = vm.Keyword;
        if (string.IsNullOrEmpty(keyword))
        {
            return;
        }

        TryCancelSuggest();
        this.Get<NavigationViewModel>().SubmitSearch(keyword, inRegion: !string.IsNullOrEmpty(vm.RegionId) && vm.RegionId != "global");
    }
}
