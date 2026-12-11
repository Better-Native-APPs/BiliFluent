// Copyright (c) BiliFluent. All rights reserved.

using System.Windows.Input;

namespace BiliCopilot.UI.Toolkits;

internal enum CardMiddleClickAction
{
    OpenInNewWindow = 0,
    AddToViewLater = 1,
    OpenInBrowser = 2,
    Disabled = 3,
}

internal static class CardMiddleClickPolicy
{
    public static CardMiddleClickAction Resolve(int value)
        => Enum.IsDefined((CardMiddleClickAction)value) ? (CardMiddleClickAction)value : CardMiddleClickAction.OpenInNewWindow;

    public static ICommand? SelectCommand(int value, ICommand openInNewWindow, ICommand? addToViewLater, ICommand openInBrowser)
        => Resolve(value) switch
        {
            CardMiddleClickAction.OpenInNewWindow => openInNewWindow,
            CardMiddleClickAction.AddToViewLater => addToViewLater,
            CardMiddleClickAction.OpenInBrowser => openInBrowser,
            _ => null,
        };
}
