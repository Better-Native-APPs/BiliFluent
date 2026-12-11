// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.Models.Constants;
using BiliCopilot.UI.Toolkits;
using BiliCopilot.UI.ViewModels.Items;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Richasy.WinUIKernel.Share.Base;

namespace BiliCopilot.UI.Controls.Components;

/// <summary>
/// 动态卡片展示器.
/// </summary>
public abstract class MomentCardPresenter : LayoutUserControlBase<MomentItemViewModel>;

/// <summary>
/// 动态卡片控件.
/// </summary>
public sealed partial class MomentCardControl : LayoutControlBase<MomentItemViewModel>
{
    private ButtonBase _rootCard;
    private MomentItemViewModel? _observed;

    /// <summary>
    /// Initializes a new instance of the <see cref="MomentCardControl"/> class.
    /// </summary>
    public MomentCardControl()
    {
        DefaultStyleKey = typeof(MomentCardControl);
        AddHandler(PointerPressedEvent, new PointerEventHandler(OnPointerPressed), true);
    }

    private void OnPointerPressed(object sender, PointerRoutedEventArgs args)
    {
        if (CardMiddleClick.IsMiddlePress(args) && ViewModel is { Style: MomentCardStyle.Video, HasPlayableMedia: true } item)
        {
            CardMiddleClick.Execute(args, item.OpenInNewWindowCommand, item.AddToViewLaterCommand, item.OpenInBroswerCommand);
        }
    }

    /// <inheritdoc/>
    protected override void OnApplyTemplate()
    {
        _rootCard = GetTemplateChild("RootCard") as ButtonBase;
        if (ViewModel is not null)
        {
            if (_rootCard is not null)
            {
                _rootCard.Command = ViewModel.ActivateCommand;
                AutomationProperties.SetName(_rootCard, GetCardName(ViewModel));
                AutomationProperties.SetItemStatus(_rootCard, GetCardStatus(ViewModel));
            }
        }
    }

    /// <inheritdoc/>
    protected override void OnControlLoaded()
    {
        ContextRequested += OnContextRequested;
        Observe(ViewModel);
    }

    /// <inheritdoc/>
    protected override void OnControlUnloaded()
    {
        ContextRequested -= OnContextRequested;
        Observe(null);
    }

    /// <inheritdoc/>
    protected override void OnViewModelChanged(MomentItemViewModel? oldValue, MomentItemViewModel? newValue)
    {
        ContextFlyout?.Hide();
        ContextFlyout = null;

        if (_rootCard is not null)
        {
            _rootCard.Command = newValue?.ActivateCommand;
            AutomationProperties.SetName(_rootCard, GetCardName(newValue));
            AutomationProperties.SetItemStatus(_rootCard, GetCardStatus(newValue));
        }

        if (IsLoaded)
        {
            Observe(newValue);
        }
    }

    // The mark can arrive after the card is shown, so the status follows it while the card is loaded.
    private void Observe(MomentItemViewModel? item)
    {
        if (!ReferenceEquals(_observed, item))
        {
            if (_observed is not null)
            {
                _observed.PropertyChanged -= OnItemPropertyChanged;
            }

            _observed = item;
            if (item is not null)
            {
                item.PropertyChanged += OnItemPropertyChanged;
            }
        }

        if (item is not null && _rootCard is not null)
        {
            AutomationProperties.SetItemStatus(_rootCard, GetCardStatus(item));
        }
    }

    private void OnItemPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MomentItemViewModel.WatchMark) && _rootCard is not null)
        {
            AutomationProperties.SetItemStatus(_rootCard, GetCardStatus(_observed));
        }
    }

    private static string GetCardName(MomentItemViewModel? item)
        => string.IsNullOrEmpty(item?.VideoTitle) ? item?.Author ?? string.Empty : item.VideoTitle;

    // The watched mark on the cover is not hit-testable, so the card reports it as its status.
    private static string GetCardStatus(MomentItemViewModel? item)
        => item?.WatchMark?.Text ?? string.Empty;

    private static MenuFlyoutItem CreatePrivatePlayItem()
    {
        return new MenuFlyoutItem()
        {
            Text = ResourceToolkit.GetLocalizedString(StringNames.PlayInPrivate),
            Icon = new FluentIcons.WinUI.SymbolIcon { Symbol = FluentIcons.Common.Symbol.EyeOff },
            Tag = nameof(ViewModel.PlayInPrivateCommand),
        };
    }

    private static MenuFlyoutItem CreateUserSpaceItem()
    {
        return new MenuFlyoutItem()
        {
            Text = ResourceToolkit.GetLocalizedString(StringNames.EnterUserSpace),
            Icon = new FluentIcons.WinUI.SymbolIcon { Symbol = FluentIcons.Common.Symbol.Person },
            Tag = nameof(ViewModel.ShowUserSpaceCommand),
        };
    }

    private static MenuFlyoutItem CreateAddViewLaterItem()
    {
        return new MenuFlyoutItem()
        {
            Text = ResourceToolkit.GetLocalizedString(StringNames.AddToViewLater),
            Icon = new FluentIcons.WinUI.SymbolIcon { Symbol = FluentIcons.Common.Symbol.CalendarAdd },
            Tag = nameof(ViewModel.AddToViewLaterCommand),
        };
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

    private static MenuFlyoutItem CreateCopyUriItem()
    {
        return new MenuFlyoutItem()
        {
            Text = ResourceToolkit.GetLocalizedString(StringNames.CopyVideoUrl),
            Icon = new FluentIcons.WinUI.SymbolIcon { Symbol = FluentIcons.Common.Symbol.Copy },
            Tag = nameof(ViewModel.CopyUrlCommand),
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
        if (ViewModel.Style == MomentCardStyle.Video)
        {
            if (ViewModel.HasPlayableMedia)
            {
                menuFlyout.Items.Add(CardMiddleClick.CreateOpenInNewWindowItem(nameof(ViewModel.OpenInNewWindowCommand)));
            }

            menuFlyout.Items.Add(CreatePrivatePlayItem());
            menuFlyout.Items.Add(CreateOpenInBroswerItem());
            menuFlyout.Items.Add(CreateUserSpaceItem());
            menuFlyout.Items.Add(CreateAddViewLaterItem());
            menuFlyout.Items.Add(CreateCopyUriItem());
            menuFlyout.Items.Add(CreatePinItem());
        }
        else
        {
            menuFlyout.Items.Add(CreateOpenInBroswerItem());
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
                case nameof(ViewModel.OpenInNewWindowCommand):
                    item.Command = ViewModel.OpenInNewWindowCommand;
                    break;
                case nameof(ViewModel.PlayInPrivateCommand):
                    item.Command = ViewModel.PlayInPrivateCommand;
                    break;
                case nameof(ViewModel.ShowUserSpaceCommand):
                    item.Command = ViewModel.ShowUserSpaceCommand;
                    break;
                case nameof(ViewModel.AddToViewLaterCommand):
                    item.Command = ViewModel.AddToViewLaterCommand;
                    break;
                case nameof(ViewModel.OpenInBroswerCommand):
                    item.Command = ViewModel.OpenInBroswerCommand;
                    break;
                case nameof(ViewModel.CopyUrlCommand):
                    item.Command = ViewModel.CopyUrlCommand;
                    break;
                case nameof(ViewModel.PinCommand):
                    item.Command = ViewModel.PinCommand;
                    break;
                default:
                    break;
            }
        }
    }
}
