// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.Models.Constants;
using BiliCopilot.UI.Toolkits;
using BiliCopilot.UI.ViewModels.Items;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Richasy.WinUIKernel.Share.Base;
using Richasy.WinUIKernel.Share.Toolkits;

namespace BiliCopilot.UI.Controls.Components;

/// <summary>
/// 文章卡片展示.
/// </summary>
public abstract class ArticleCardPresenter : LayoutUserControlBase<ArticleItemViewModel>;

/// <summary>
/// 文章卡片控件.
/// </summary>
public sealed partial class ArticleCardControl : LayoutControlBase<ArticleItemViewModel>
{
    private ButtonBase _rootCard;

    /// <summary>
    /// Initializes a new instance of the <see cref="ArticleCardControl"/> class.
    /// </summary>
    public ArticleCardControl() => DefaultStyleKey = typeof(ArticleCardControl);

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
    protected override void OnViewModelChanged(ArticleItemViewModel? oldValue, ArticleItemViewModel? newValue)
    {
        ContextFlyout?.Hide();
        ContextFlyout = null;

        BindCard(newValue);
    }

    private void BindCard(ArticleItemViewModel? item)
    {
        if (_rootCard is null)
        {
            return;
        }

        _rootCard.Command = item?.OpenReaderCommand;
        if (item is null)
        {
            CardAutomation.Set(_rootCard);
            return;
        }

        CardAutomation.Set(_rootCard,
            CardAccessibilityFormatter.Id("ArticleCard", item.Data.Identifier.Id, item.Title, item.Data.Publisher?.Id),
            CardAccessibilityFormatter.ArticleName(item.Title, item.Author, item.Data.CommunityInformation?.ViewCount, item.LikeCount));
    }

    private static MenuFlyoutItem CreateOpenInBroswerItem()
    {
        return new MenuFlyoutItem()
        {
            Text = ResourceToolkit.GetLocalizedString(StringNames.OpenInBrowser),
            Icon = new FluentIcons.WinUI.SymbolIcon { Symbol = FluentIcons.Common.Symbol.Globe },
            Tag = nameof(ViewModel.OpenInBroswerCommand),
        };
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
        menuFlyout.Items.Add(CreateOpenInBroswerItem());
        menuFlyout.Items.Add(CreateEnterUserSpaceItem());
        menuFlyout.Items.Add(CreatePinItem());
        if (ViewModel.Style == ArticleCardStyle.History)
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
                case nameof(ViewModel.OpenInBroswerCommand):
                    item.Command = ViewModel.OpenInBroswerCommand;
                    break;
                case nameof(ViewModel.ShowUserSpaceCommand):
                    item.Command = ViewModel.ShowUserSpaceCommand;
                    break;
                case nameof(ViewModel.PinCommand):
                    item.Command = ViewModel.PinCommand;
                    break;
                case nameof(ViewModel.RemoveHistoryCommand):
                    item.Command = ViewModel.RemoveHistoryCommand;
                    break;
                default:
                    break;
            }
        }
    }
}
