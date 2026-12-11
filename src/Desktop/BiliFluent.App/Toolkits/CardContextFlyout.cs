using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;

namespace BiliCopilot.UI.Toolkits;

internal static class CardContextFlyout
{
    internal static bool NeedsCreation(FrameworkElement card)
        => card.ContextFlyout is not MenuFlyout flyout || !ReferenceEquals(flyout.XamlRoot, card.XamlRoot);

    internal static MenuFlyout Create(FrameworkElement card)
        => new() { XamlRoot = card.XamlRoot, ShouldConstrainToRootBounds = true };

    internal static void Show(FrameworkElement card, ContextRequestedEventArgs args)
    {
        if (card.XamlRoot is null || card.ContextFlyout is not MenuFlyout flyout) return;

        // Resolve placement relative to this card, including keyboard context requests without a pointer.
        var options = args.TryGetPosition(card, out var point)
            ? new FlyoutShowOptions { Position = point }
            : new FlyoutShowOptions();
        args.Handled = true;
        flyout.ShowAt(card, options);
    }
}
