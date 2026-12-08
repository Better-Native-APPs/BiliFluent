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
    private const double MaxContentWidth = 880d;
    private const double WideHorizontalPadding = 48d;
    private const double NarrowHorizontalPadding = 32d;

    // Host association only. The composer owns SponsorSettingsViewModel.Bind/Unbind and the coordinator.
    private SponsorSettingsViewModel? _sponsorSettings;
    private bool _pageLoaded;
    private SettingsCategory _activeCategory = SettingsCategory.AppearanceAndNavigation;
    private bool _isSyncingCategory;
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
            new(SettingsCategory.AppearanceAndNavigation, () => ThemeSetting),
            new(SettingsCategory.AppearanceAndNavigation, () => LayoutSetting),
            new(SettingsCategory.AppearanceAndNavigation, () => NavigationSetting),
            new(SettingsCategory.AppearanceAndNavigation, () => RecommendationFeedSetting),
            new(SettingsCategory.AppearanceAndNavigation, () => SearchRecommendSetting),
            new(SettingsCategory.PlaybackAndQuality, () => PlayerControlSetting),
            new(SettingsCategory.PlaybackAndQuality, () => PlayerBehaviorSetting),
            new(SettingsCategory.PlaybackAndQuality, () => MpvExtraSetting),
            new(SettingsCategory.PlaybackAndQuality, () => ScreenshotSetting),
            new(SettingsCategory.SponsorBlock, () => SponsorSettings, IsSponsorEntry: true),
            new(SettingsCategory.NotificationsAndSystem, () => NotificationSetting),
            new(SettingsCategory.NotificationsAndSystem, () => InvalidFavoriteRestoreSetting),
            new(SettingsCategory.NotificationsAndSystem, () => AppLinkSetting),
            new(SettingsCategory.CacheAndLogging, () => CacheSetting),
            new(SettingsCategory.CacheAndLogging, () => LoggerSetting),
            new(SettingsCategory.AboutAndUpdates, () => AboutSetting),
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
        UpdateContentWidth(ContentScrollViewer?.ActualWidth ?? 0d);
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

    private void OnContentScrollViewerSizeChanged(object sender, SizeChangedEventArgs e)
        => UpdateContentWidth(e.NewSize.Width);

    private void UpdateResponsiveState(double width)
    {
        if (width <= 0)
        {
            return;
        }

        var isWide = width >= WideBreakpointWidth;
        var stateName = isWide ? nameof(WideState) : nameof(NarrowState);
        _ = VisualStateManager.GoToState(this, stateName, false);
        UpdateContentWidth(ContentScrollViewer?.ActualWidth ?? 0d, isWide ? WideHorizontalPadding : NarrowHorizontalPadding);
    }

    private void UpdateContentWidth(double viewportWidth, double? explicitHorizontalPadding = null)
    {
        if (viewportWidth <= 0 || ContentStack is null)
        {
            return;
        }

        var horizontalPadding = explicitHorizontalPadding
            ?? (ContentViewportHost is not null
                ? ContentViewportHost.Padding.Left + ContentViewportHost.Padding.Right
                : WideHorizontalPadding);
        var targetWidth = Math.Max(0d, Math.Min(MaxContentWidth, Math.Floor(viewportWidth - horizontalPadding)));
        if (double.IsNaN(ContentStack.Width) || Math.Abs(ContentStack.Width - targetWidth) > 0.5d)
        {
            ContentStack.Width = targetWidth;
        }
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
        SyncCategorySelection();
        RefreshVisibleContent();
        ContentScrollViewer?.ChangeView(null, 0, null, true);
    }

    private void SyncCategorySelection()
    {
        _isSyncingCategory = true;
        try
        {
            if (CategoryListView is not null)
            {
                CategoryListView.SelectedItem = GetNavItem(_activeCategory);
            }

            if (CategorySelectorBar is not null)
            {
                CategorySelectorBar.SelectedItem = GetBarItem(_activeCategory);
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
        var sponsorViewModel = _pageLoaded ? _sponsorSettings : null;

        foreach (var group in _groupHeaders)
        {
            group.Header.Visibility = group.Category == _activeCategory
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        foreach (var entry in _settingEntries)
        {
            if (entry.IsSponsorEntry)
            {
                var showSponsor = sponsorViewModel is not null
                    && _activeCategory == SettingsCategory.SponsorBlock;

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

            var isVisible = entry.Category == _activeCategory;
            var control = entry.GetControl();
            if (control is not null)
            {
                control.Visibility = isVisible ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        ContentHeaderText.Text = GetCategoryTitle(_activeCategory);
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
