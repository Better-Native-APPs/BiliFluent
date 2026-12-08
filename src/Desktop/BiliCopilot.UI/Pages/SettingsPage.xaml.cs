// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.Models.Constants;
using BiliCopilot.UI.SponsorBlock.Integration;
using BiliCopilot.UI.SponsorBlock.ViewModels;
using BiliCopilot.UI.Toolkits;
using BiliCopilot.UI.ViewModels.View;
using Richasy.WinUIKernel.Share.Base;

namespace BiliCopilot.UI.Pages;

/// <summary>
/// 设置页面.
/// </summary>
public sealed partial class SettingsPage : SettingsPageBase
{
    private const double WideBreakpointWidth = 760d;

    // Host association only. The composer owns SponsorSettingsViewModel.Bind/Unbind and the coordinator.
    private SponsorSettingsViewModel? _sponsorSettings;
    private bool _pageLoaded;
    private SettingsCategory _activeCategory = SettingsCategory.AppearanceAndNavigation;
    private string _searchQuery = string.Empty;
    private bool _isSyncingCategory;
    private bool _isSyncingSearchText;
    private readonly SettingItemEntry[] _settingEntries;
    private readonly CategoryGroupHeaderEntry[] _groupHeaders;

    /// <summary>
    /// Initializes a new instance of the <see cref="SettingsPage"/> class.
    /// </summary>
    public SettingsPage()
    {
        InitializeComponent();

        _groupHeaders =
        [
            new(SettingsCategory.AppearanceAndNavigation, AppearanceLayoutHeader),
            new(SettingsCategory.AppearanceAndNavigation, FeedSearchHeader),
            new(SettingsCategory.PlaybackAndQuality, PlaybackBehaviorHeader),
            new(SettingsCategory.PlaybackAndQuality, MpvScreenshotHeader),
            new(SettingsCategory.NotificationsAndSystem, NotificationsFavoritesHeader),
            new(SettingsCategory.NotificationsAndSystem, SystemIntegrationHeader),
            new(SettingsCategory.CacheAndLogging, CacheHeader),
            new(SettingsCategory.CacheAndLogging, LoggingHeader),
        ];

        _settingEntries =
        [
            new(
                SettingsCategory.AppearanceAndNavigation,
                () => ThemeSetting,
                "主题 颜色 外观 深色 浅色 暗黑 亮色 跟随系统 夜间 模式 theme appearance color dark light system mica"),
            new(
                SettingsCategory.AppearanceAndNavigation,
                () => LayoutSetting,
                "布局 顶部导航 导航栏 顶栏 界面 排版 layout top nav navigation bar header visibility"),
            new(
                SettingsCategory.AppearanceAndNavigation,
                () => NavigationSetting,
                "侧边栏 侧栏 导航 导航栏 自定义 入口 热门 动态 分区 直播 番剧 影视 专栏 隐藏 显示 navigation sidebar menu popular moment video live anime cinema article"),
            new(
                SettingsCategory.AppearanceAndNavigation,
                () => RecommendationFeedSetting,
                "推荐 首页 推荐流 网页版 手机 移动端 App 来源 信息流 recommend recommendation feed home web app"),
            new(
                SettingsCategory.AppearanceAndNavigation,
                () => SearchRecommendSetting,
                "搜索 热搜 推荐 联想 建议 热门搜索 search recommend hot suggestion"),
            new(
                SettingsCategory.PlaybackAndQuality,
                () => PlayerControlSetting,
                "播放控制 播放器 编码 编解码 H264 H265 HEVC AV1 快进 快退 步进 秒 倍速 临时倍速 长按倍速 全局倍速 共享倍速 底部进度条 进度条 互动弹幕 指令弹幕 弹幕卡片 快捷键 player control codec hevc av1 seek step forward backward speed rate playback progress bar command danmaku interactive"),
            new(
                SettingsCategory.PlaybackAndQuality,
                () => PlayerBehaviorSetting,
                "播放行为 播放器 隐藏主窗口 单窗口 集成 解码 硬解 软解 自定义 mpv.conf 配置文件 画质 清晰度 默认清晰度 自动 4K UHD HD 全屏 小窗 迷你窗口 播放模式 连播 自动播放 下一个 提示 播放列表 结束 禁用P2P P2P CDN 节点 player behavior hide main window decode hardware software custom mpv.conf quality resolution 4k uhd hd display mode fullscreen compact autoplay next playlist p2p"),
            new(
                SettingsCategory.PlaybackAndQuality,
                () => MpvExtraSetting,
                "mpv 附加 高级 渲染 显卡 GPU 显存 D3D11 Vulkan 适配器 音频独占 WASAPI 声道 立体声 单声道 内置配置 高质量 快速 自动 精确跳转 hr-seek 缓冲 缓存 前向缓冲 后向缓冲 预读 磁盘缓存 缓存目录 最大音量 音量 libmpv dll 路径 mpv extra advanced gpu adapter d3d11 vulkan audio exclusive channel stereo mono profile high quality fast hr-seek demuxer cache buffer back bytes readahead disk volume libmpv"),
            new(
                SettingsCategory.PlaybackAndQuality,
                () => ScreenshotSetting,
                "截图 截屏 保存 目录 文件夹 路径 复制 剪贴板 打开图片 截图后 screenshot capture folder directory path clipboard copy open image"),
            new(
                SettingsCategory.SponsorBlock,
                () => SponsorSettings,
                "空降 空降助手 跳过 赞助 广告 恰饭 片头 片尾 预告 互动提醒 三连 静音 仅标注 片段 白名单 UP主 内容过滤 推广 评论 动态 节点 服务器 隐私 统计 贡献 备份 导出 导入 sponsor sponsorblock skip segment ad intro outro interaction mute whitelist filter privacy server backup",
                IsSponsorEntry: true),
            new(
                SettingsCategory.NotificationsAndSystem,
                () => NotificationSetting,
                "通知 消息 推送 动态通知 视频动态 后台任务 后台检查 轮询 间隔 频率 分钟 小时 省电模式 节能 暂停 系统权限 通知权限 Windows设置 notification toast video moment dynamic background task interval battery saver energy permission windows settings"),
            new(
                SettingsCategory.NotificationsAndSystem,
                () => InvalidFavoriteRestoreSetting,
                "收藏 收藏夹 失效 失效视频 还原 恢复 已失效 封面 标题 UP主 favorite invalid deleted restore recover metadata"),
            new(
                SettingsCategory.NotificationsAndSystem,
                () => AppLinkSetting,
                "链接 协议 关联 默认应用 bilibili:// URL 网页 唤起 系统默认应用 app link protocol association default apps uri scheme bilibili"),
            new(
                SettingsCategory.CacheAndLogging,
                () => CacheSetting,
                "缓存 临时缓存 清理 清除 空间 占用 封面 图片 专栏 临时文件 TemporaryFolder cache clear clean storage image cover temp"),
            new(
                SettingsCategory.CacheAndLogging,
                () => LoggerSetting,
                "日志 记录 日志级别 应用日志 MPV日志 调试 排障 诊断 性能采样 卡顿 播放卡顿 掉帧 curl display-sync 打开日志文件夹 Error Warn Info Debug Verb log logger level app mpv diagnostics performance sampling stutter curl display-sync folder"),
            new(
                SettingsCategory.AboutAndUpdates,
                () => AboutSetting,
                "关于 版本 更新 自动更新 检查更新 AppInstaller MSIX 原生更新 开源 协议 仓库 GitHub 版权 致谢 上游 about version update auto update check updates appinstaller msix github repository license open source"),
        ];

        SizeChanged += OnSettingsPageSizeChanged;
        SyncCategorySelection();
        RefreshVisibleContent();
    }

    private enum SettingsCategory
    {
        AppearanceAndNavigation,
        PlaybackAndQuality,
        SponsorBlock,
        NotificationsAndSystem,
        CacheAndLogging,
        AboutAndUpdates,
    }

    private sealed record SettingItemEntry(
        SettingsCategory Category,
        Func<FrameworkElement?> GetControl,
        string Keywords,
        bool IsSponsorEntry = false);

    private sealed record CategoryGroupHeaderEntry(
        SettingsCategory Category,
        FrameworkElement Header);

    /// <summary>
    /// Shows the SponsorBlock settings group for a view model that the composer has already bound.
    /// Call on the UI thread. Never creates, loads or closes a coordinator.
    /// </summary>
    /// <returns><see langword="false"/> when called off the UI thread.</returns>
    internal bool BindSponsorSettings(SponsorSettingsViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        if (DispatcherQueue?.HasThreadAccess != true) return false;
        _sponsorSettings = viewModel;
        ApplySponsorSettings();
        return true;
    }

    /// <summary>
    /// Forgets the association and hides the group. Does not call <c>Unbind</c> on the view model.
    /// </summary>
    internal void UnbindSponsorSettings()
    {
        _sponsorSettings = null;
        ApplySponsorSettings();
    }

    /// <inheritdoc/>
    protected override void OnPageLoaded()
    {
        _pageLoaded = true;
        UpdateResponsiveState(ActualWidth);
        ApplySponsorSettings();
        // Associate this exact page with the app's single runtime (it calls BindSponsorSettings when ready).
        ResolveSponsorRuntime()?.BindSettingsPage(this);
        ViewModel.InitializeCommand.Execute(default);
    }

    /// <inheritdoc/>
    protected override void OnPageUnloaded()
    {
        // Unload drops only the view association (the section's own subscriptions); the
        // registration survives so a cached page that reloads shows the same view model again.
        _pageLoaded = false;
        ApplySponsorSettings();
        // Page association only: never unbinds/disposes the global settings view model or coordinator.
        ResolveSponsorRuntime()?.UnbindSettingsPage(this);
    }

    private static string GetCategoryTitle(SettingsCategory category)
        => category switch
        {
            SettingsCategory.AppearanceAndNavigation => ResourceToolkit.GetLocalizedString(StringNames.SettingsCategoryAppearanceAndNavigation),
            SettingsCategory.PlaybackAndQuality => ResourceToolkit.GetLocalizedString(StringNames.SettingsCategoryPlaybackAndQuality),
            SettingsCategory.SponsorBlock => ResourceToolkit.GetLocalizedString(StringNames.SettingsCategorySponsorBlock),
            SettingsCategory.NotificationsAndSystem => ResourceToolkit.GetLocalizedString(StringNames.SettingsCategoryNotificationsAndSystem),
            SettingsCategory.CacheAndLogging => ResourceToolkit.GetLocalizedString(StringNames.SettingsCategoryCacheAndLogging),
            SettingsCategory.AboutAndUpdates => ResourceToolkit.GetLocalizedString(StringNames.SettingsCategoryAboutAndUpdates),
            _ => ResourceToolkit.GetLocalizedString(StringNames.Settings),
        };

    private static bool TryParseCategory(object? tag, out SettingsCategory category)
    {
        if (tag is string text && Enum.TryParse(text, ignoreCase: false, out category))
        {
            return true;
        }

        category = SettingsCategory.AppearanceAndNavigation;
        return false;
    }

    private static bool MatchesQuery(string keywords, string[] tokens)
    {
        foreach (var token in tokens)
        {
            if (keywords.IndexOf(token, StringComparison.OrdinalIgnoreCase) < 0)
            {
                return false;
            }
        }

        return true;
    }

    // The existing DI singleton (registered by the app composition). No fallback runtime is created:
    // without one the SponsorBlock group simply stays hidden.
    private SponsorRuntime? ResolveSponsorRuntime()
    {
        try
        {
            return this.Get<SponsorRuntime>();
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private void ApplySponsorSettings()
    {
        var viewModel = _pageLoaded ? _sponsorSettings : null;
        var isAvailable = viewModel is not null;
        var navVisibility = isAvailable ? Visibility.Visible : Visibility.Collapsed;

        if (SponsorCategoryNavItem is not null)
        {
            SponsorCategoryNavItem.Visibility = navVisibility;
        }

        if (SponsorCategoryBarItem is not null)
        {
            SponsorCategoryBarItem.Visibility = navVisibility;
        }

        if (!isAvailable && _activeCategory == SettingsCategory.SponsorBlock)
        {
            _activeCategory = SettingsCategory.AppearanceAndNavigation;
        }

        if (!isAvailable && SponsorSettings is not null)
        {
            if (SponsorSettings.ViewModel is not null)
            {
                SponsorSettings.ViewModel = null;
            }

            SponsorSettings.Visibility = Visibility.Collapsed;
        }

        SyncCategorySelection();
        RefreshVisibleContent();
    }

    private void OnSettingsPageSizeChanged(object sender, SizeChangedEventArgs e)
        => UpdateResponsiveState(e.NewSize.Width);

    private void UpdateResponsiveState(double width)
    {
        if (width <= 0)
        {
            return;
        }

        var stateName = width >= WideBreakpointWidth ? nameof(WideState) : nameof(NarrowState);
        _ = VisualStateManager.GoToState(this, stateName, false);
    }

    private void OnCategoryListSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isSyncingCategory)
        {
            return;
        }

        if (CategoryListView.SelectedItem is ListViewItem item && TryParseCategory(item.Tag, out var category))
        {
            ActivateCategory(category);
        }
    }

    private void OnCategorySelectorBarSelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (_isSyncingCategory)
        {
            return;
        }

        if (sender.SelectedItem is SelectorBarItem item && TryParseCategory(item.Tag, out var category))
        {
            ActivateCategory(category);
        }
    }

    private void ActivateCategory(SettingsCategory category)
    {
        if (category == SettingsCategory.SponsorBlock && !IsSponsorAvailable())
        {
            category = SettingsCategory.AppearanceAndNavigation;
        }

        _activeCategory = category;

        if (!string.IsNullOrEmpty(_searchQuery))
        {
            _searchQuery = string.Empty;
            SyncSearchBoxes(string.Empty);
        }

        SyncCategorySelection();
        RefreshVisibleContent();
        ContentScrollViewer?.ChangeView(null, 0, null, true);
    }

    private void OnSearchBoxTextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (_isSyncingSearchText)
        {
            return;
        }

        ApplySearchQuery(sender.Text);
    }

    private void OnSearchBoxQuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        ApplySearchQuery(args.QueryText);
    }

    private void ApplySearchQuery(string? rawQuery)
    {
        var text = rawQuery ?? string.Empty;
        _searchQuery = text;
        SyncSearchBoxes(text);
        SyncCategorySelection();
        RefreshVisibleContent();
        ContentScrollViewer?.ChangeView(null, 0, null, true);
    }

    private void SyncSearchBoxes(string text)
    {
        _isSyncingSearchText = true;
        try
        {
            if (WideSearchBox is not null && WideSearchBox.Text != text)
            {
                WideSearchBox.Text = text;
            }

            if (NarrowSearchBox is not null && NarrowSearchBox.Text != text)
            {
                NarrowSearchBox.Text = text;
            }
        }
        finally
        {
            _isSyncingSearchText = false;
        }
    }

    private void SyncCategorySelection()
    {
        _isSyncingCategory = true;
        try
        {
            var isSearching = !string.IsNullOrWhiteSpace(_searchQuery);
            if (CategoryListView is not null)
            {
                CategoryListView.SelectedItem = isSearching ? null : GetNavItem(_activeCategory);
            }

            if (CategorySelectorBar is not null)
            {
                CategorySelectorBar.SelectedItem = isSearching ? null : GetBarItem(_activeCategory);
            }
        }
        finally
        {
            _isSyncingCategory = false;
        }
    }

    private ListViewItem GetNavItem(SettingsCategory category)
        => category switch
        {
            SettingsCategory.PlaybackAndQuality => PlaybackCategoryNavItem,
            SettingsCategory.SponsorBlock => SponsorCategoryNavItem,
            SettingsCategory.NotificationsAndSystem => NotificationsCategoryNavItem,
            SettingsCategory.CacheAndLogging => CacheCategoryNavItem,
            SettingsCategory.AboutAndUpdates => AboutCategoryNavItem,
            _ => AppearanceCategoryNavItem,
        };

    private SelectorBarItem GetBarItem(SettingsCategory category)
        => category switch
        {
            SettingsCategory.PlaybackAndQuality => PlaybackCategoryBarItem,
            SettingsCategory.SponsorBlock => SponsorCategoryBarItem,
            SettingsCategory.NotificationsAndSystem => NotificationsCategoryBarItem,
            SettingsCategory.CacheAndLogging => CacheCategoryBarItem,
            SettingsCategory.AboutAndUpdates => AboutCategoryBarItem,
            _ => AppearanceCategoryBarItem,
        };

    private bool IsSponsorAvailable()
        => _pageLoaded && _sponsorSettings is not null;

    private void RefreshVisibleContent()
    {
        var trimmedQuery = _searchQuery.Trim();
        var isSearching = trimmedQuery.Length > 0;
        var tokens = isSearching
            ? trimmedQuery.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            : [];
        var sponsorViewModel = _pageLoaded ? _sponsorSettings : null;

        foreach (var group in _groupHeaders)
        {
            group.Header.Visibility = !isSearching && group.Category == _activeCategory
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        var matchCount = 0;
        foreach (var entry in _settingEntries)
        {
            if (entry.IsSponsorEntry)
            {
                var showSponsor = sponsorViewModel is not null
                    && (isSearching ? MatchesQuery(entry.Keywords, tokens) : _activeCategory == SettingsCategory.SponsorBlock);

                if (showSponsor)
                {
                    if (SponsorSettings is null)
                    {
                        _ = FindName(nameof(SponsorSettings));
                    }

                    if (SponsorSettings is not null)
                    {
                        if (!ReferenceEquals(SponsorSettings.ViewModel, sponsorViewModel))
                        {
                            SponsorSettings.ViewModel = sponsorViewModel;
                        }

                        SponsorSettings.Visibility = Visibility.Visible;
                        matchCount++;
                    }
                }
                else if (SponsorSettings is not null)
                {
                    if (sponsorViewModel is null && SponsorSettings.ViewModel is not null)
                    {
                        SponsorSettings.ViewModel = null;
                    }

                    SponsorSettings.Visibility = Visibility.Collapsed;
                }

                continue;
            }

            var isVisible = isSearching
                ? MatchesQuery(entry.Keywords, tokens)
                : entry.Category == _activeCategory;

            var control = entry.GetControl();
            if (control is not null)
            {
                control.Visibility = isVisible ? Visibility.Visible : Visibility.Collapsed;
            }

            if (isVisible)
            {
                matchCount++;
            }
        }

        if (isSearching)
        {
            ContentHeaderText.Text = ResourceToolkit.GetLocalizedString(StringNames.SettingsSearchResultsHeader);
            SearchResultCountText.Text = string.Format(
                ResourceToolkit.GetLocalizedString(StringNames.SettingsSearchResultsCount),
                matchCount);
            SearchResultCountBadge.Visibility = matchCount > 0 ? Visibility.Visible : Visibility.Collapsed;
            EmptySearchTitleText.Text = string.Format(
                ResourceToolkit.GetLocalizedString(StringNames.SettingsSearchEmptyTitle),
                trimmedQuery);
            EmptySearchPanel.Visibility = matchCount == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        else
        {
            ContentHeaderText.Text = GetCategoryTitle(_activeCategory);
            SearchResultCountBadge.Visibility = Visibility.Collapsed;
            EmptySearchPanel.Visibility = Visibility.Collapsed;
        }
    }
}

/// <summary>
/// 设置页面基类.
/// </summary>
public abstract class SettingsPageBase : LayoutPageBase<SettingsPageViewModel>
{
    /// <summary>
    /// Initializes a new instance of the <see cref="SettingsPageBase"/> class.
    /// </summary>
    protected SettingsPageBase() => ViewModel = this.Get<SettingsPageViewModel>();
}
