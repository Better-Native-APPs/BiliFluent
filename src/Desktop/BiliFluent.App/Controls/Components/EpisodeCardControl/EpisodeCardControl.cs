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
/// Episode card presenter.
/// </summary>
public abstract class EpisodeCardPresenter : LayoutUserControlBase<EpisodeItemViewModel>;

/// <summary>
/// 单集卡片控件.
/// </summary>
public sealed partial class EpisodeCardControl : LayoutControlBase<EpisodeItemViewModel>
{
    private ButtonBase _rootCard;

    /// <summary>
    /// Initializes a new instance of the <see cref="EpisodeCardControl"/> class.
    /// </summary>
    public EpisodeCardControl()
    {
        DefaultStyleKey = typeof(EpisodeCardControl);
        AddHandler(PointerPressedEvent, new PointerEventHandler(OnPointerPressed), true);
    }

    private void OnPointerPressed(object sender, PointerRoutedEventArgs args)
    {
        if (CardMiddleClick.IsMiddlePress(args) && ViewModel is { } item)
        {
            CardMiddleClick.Execute(args, item.OpenInNewWindowCommand, null, item.OpenInBroswerCommand);
        }
    }

    /// <inheritdoc/>
    protected override void OnApplyTemplate()
    {
        _rootCard = GetTemplateChild("RootCard") as ButtonBase;
        if (ViewModel is not null)
        {
            _rootCard?.Command = ViewModel.PlayCommand;
            if (_rootCard is not null)
            {
                AutomationProperties.SetName(_rootCard, ViewModel.Title ?? string.Empty);
            }
        }
    }

    /// <inheritdoc/>
    protected override void OnControlLoaded()
        => ContextRequested += OnContextRequest;

    /// <inheritdoc/>
    protected override void OnControlUnloaded()
        => ContextRequested -= OnContextRequest;

    /// <inheritdoc/>
    protected override void OnViewModelChanged(EpisodeItemViewModel? oldValue, EpisodeItemViewModel? newValue)
    {
        ContextFlyout?.Hide();
        ContextFlyout = null;

        _rootCard?.Command = newValue?.PlayCommand;
        if (_rootCard is not null)
        {
            AutomationProperties.SetName(_rootCard, newValue?.Title ?? string.Empty);
        }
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

    private static MenuFlyoutItem CreatePinItem()
    {
        return new MenuFlyoutItem()
        {
            Text = ResourceToolkit.GetLocalizedString(StringNames.FixContent),
            Icon = new FluentIcons.WinUI.SymbolIcon { Symbol = FluentIcons.Common.Symbol.Pin },
            Tag = nameof(ViewModel.PinCommand),
        };
    }

    private void OnContextRequest(object sender, ContextRequestedEventArgs args)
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
        var flyout = CardContextFlyout.Create(this);
        flyout.Items.Add(CardMiddleClick.CreateOpenInNewWindowItem(nameof(ViewModel.OpenInNewWindowCommand)));
        flyout.Items.Add(CreateOpenInBroswerItem());
        flyout.Items.Add(CreatePinItem());
        ContextFlyout = flyout;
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
                case nameof(ViewModel.OpenInBroswerCommand):
                    item.Command = ViewModel.OpenInBroswerCommand;
                    break;
                case nameof(ViewModel.PinCommand):
                    item.Command = ViewModel.PinCommand;
                    break;
            }
        }
    }
}
