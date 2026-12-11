// Copyright (c) BiliFluent. All rights reserved.

using BiliCopilot.UI.Models.Constants;
using BiliCopilot.UI.Toolkits;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Input;
using System.Windows.Input;

namespace BiliCopilot.UI.Controls.Components;

internal static class CardMiddleClick
{
    public static bool IsMiddlePress(PointerRoutedEventArgs args)
    {
        if (args.Handled)
        {
            return false;
        }

        var properties = args.GetCurrentPoint(null).Properties;
        return properties.IsMiddleButtonPressed && properties.PointerUpdateKind == PointerUpdateKind.MiddleButtonPressed;
    }

    public static void Execute(
        PointerRoutedEventArgs args, ICommand openInNewWindow, ICommand? addToViewLater, ICommand openInBrowser)
    {
        var value = SettingsToolkit.ReadLocalSetting(SettingNames.CardMiddleClickAction, (int)CardMiddleClickAction.OpenInNewWindow);
        var command = CardMiddleClickPolicy.SelectCommand(value, openInNewWindow, addToViewLater, openInBrowser);
        if (command?.CanExecute(null) == true)
        {
            args.Handled = true;
            command.Execute(null);
        }
    }

    public static MenuFlyoutItem CreateOpenInNewWindowItem(string tag)
        => new()
        {
            Text = ResourceToolkit.GetLocalizedString(StringNames.OpenInNewWindow),
            Icon = new FluentIcons.WinUI.SymbolIcon { Symbol = FluentIcons.Common.Symbol.WindowNew },
            Tag = tag,
        };
}
