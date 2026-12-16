// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.Models.Constants;
using BiliCopilot.UI.Toolkits;
using BiliCopilot.UI.ViewModels.Items;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Richasy.BiliKernel.Models.Media;
using Richasy.WinUIKernel.Share.Base;
using Richasy.WinUIKernel.Share.Toolkits;

namespace BiliCopilot.UI.Controls.Components;

/// <summary>
/// 直播卡片控件基类.
/// </summary>
public abstract class LiveCardPresenter : LayoutUserControlBase<LiveItemViewModel>;

/// <summary>
/// 直播卡片控件.
/// </summary>
public sealed partial class LiveCardControl : LayoutControlBase<LiveItemViewModel>
{
    private ButtonBase _rootCard;

    /// <summary>
    /// Initializes a new instance of the <see cref="LiveCardControl"/> class.
    /// </summary>
    public LiveCardControl() => DefaultStyleKey = typeof(LiveCardControl);

    /// <inheritdoc/>
    protected override void OnApplyTemplate()
    {
        _rootCard = GetTemplateChild("RootCard") as ButtonBase;
        BindCard(ViewModel);
    }

    /// <inheritdoc/>
    protected override void OnControlLoaded()
        => ContextRequested += OnContextRequested;

    /// <inheritdoc/>
    protected override void OnControlUnloaded()
        => ContextRequested -= OnContextRequested;

    /// <inheritdoc/>
    protected override void OnViewModelChanged(LiveItemViewModel? oldValue, LiveItemViewModel? newValue)
    {
        ContextFlyout?.Hide();
        ContextFlyout = null;

        BindCard(newValue);
    }

    private void BindCard(LiveItemViewModel? item)
    {
        if (_rootCard is null)
        {
            return;
        }

        _rootCard.Command = item?.PlayCommand;
        if (item is null)
        {
            CardAutomation.Set(_rootCard);
            return;
        }

        var category = string.IsNullOrWhiteSpace(item.TagName) ? item.Subtitle : item.TagName;
        var viewers = item.Data.ExtensionData?.ContainsKey(LiveExtensionDataId.ViewerCount) is true ? item.ViewerCount : null;
        CardAutomation.Set(_rootCard,
            CardAccessibilityFormatter.Id("LiveCard", item.Data.Identifier.Id, item.Data.User?.Id, item.Title),
            CardAccessibilityFormatter.LiveName(item.Title, item.Author, category, viewers),
            CardAccessibilityFormatter.LiveStatus(item.IsLiving));
    }

    private static MenuFlyoutItem CreateEnterUserSpaceItem()
    {
        return new MenuFlyoutItem()
        {
            Text = ResourceToolkit.GetLocalizedString(StringNames.EnterUserSpace),
            Icon = new FluentIcons.WinUI.SymbolIcon { Symbol = FluentIcons.Common.Symbol.Person },
            Tag = nameof(ViewModel.ShowUserSpaceCommand),
        };
    }

    private static MenuFlyoutItem CreatePinItem()
    {
        return new MenuFlyoutItem()
        {
            Text = ResourceToolkit.GetLocalizedString(StringNames.FixContent),
            Icon = new FluentIcons.WinUI.SymbolIcon { Symbol = FluentIcons.Common.Symbol.Pin },
            Tag = nameof(ViewModel.PinCommand),
        };
    }

    private MenuFlyoutItem CreateRemoveHistoryItem()
    {
        return new MenuFlyoutItem()
        {
            Text = ResourceToolkit.GetLocalizedString(StringNames.Remove),
            Icon = new FluentIcons.WinUI.SymbolIcon { Symbol = FluentIcons.Common.Symbol.Delete, Foreground = this.Get<IResourceToolkit>().GetThemeBrush("SystemFillColorCriticalBrush") },
            Tag = nameof(ViewModel.RemoveHistoryCommand),
        };
    }

    private void OnContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        if (ViewModel is null)
        {
            return;
        }

        if (CardContextFlyout.NeedsCreation(this))
        {
            CreateContextFlyout();
        }

        RelocateCommands();
        CardContextFlyout.Show(this, args);
    }

    private void CreateContextFlyout()
    {
        var menuFlyout = CardContextFlyout.Create(this);
        menuFlyout.Items.Add(CreateEnterUserSpaceItem());
        menuFlyout.Items.Add(CreatePinItem());

        if (ViewModel?.Style == LiveCardStyle.History)
        {
            menuFlyout.Items.Add(CreateRemoveHistoryItem());
        }

        ContextFlyout = menuFlyout;
    }

    private void RelocateCommands()
    {
        if (ContextFlyout is not MenuFlyout flyout)
        {
            return;
        }

        foreach (var item in flyout.Items.OfType<MenuFlyoutItem>())
        {
            switch (item.Tag.ToString())
            {
                case nameof(ViewModel.ShowUserSpaceCommand):
                    item.Command = ViewModel.ShowUserSpaceCommand;
                    break;
                case nameof(ViewModel.RemoveHistoryCommand):
                    item.Command = ViewModel.RemoveHistoryCommand;
                    break;
                case nameof(ViewModel.PinCommand):
                    item.Command = ViewModel.PinCommand;
                    break;
            }
        }
    }
}
