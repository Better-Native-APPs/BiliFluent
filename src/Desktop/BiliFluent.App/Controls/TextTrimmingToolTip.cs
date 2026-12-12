// Copyright (c) Bili Copilot. All rights reserved.

using Microsoft.UI.Xaml.Data;

namespace BiliCopilot.UI.Controls;

/// <summary>
/// Shows the full text in a tool tip only while a text block is trimmed.
/// </summary>
public static class TextTrimmingToolTip
{
    /// <summary>
    /// Whether the text block shows a tool tip when trimmed.
    /// </summary>
    public static readonly DependencyProperty IsEnabledProperty =
        DependencyProperty.RegisterAttached("IsEnabled", typeof(bool), typeof(TextTrimmingToolTip), new PropertyMetadata(false, OnIsEnabledChanged));

    /// <summary>
    /// Gets whether the text block shows a tool tip when trimmed.
    /// </summary>
    public static bool GetIsEnabled(TextBlock block) => (bool)block.GetValue(IsEnabledProperty);

    /// <summary>
    /// Sets whether the text block shows a tool tip when trimmed.
    /// </summary>
    public static void SetIsEnabled(TextBlock block, bool value) => block.SetValue(IsEnabledProperty, value);

    private static void OnIsEnabledChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        if (sender is not TextBlock block)
        {
            return;
        }

        if (args.NewValue is true)
        {
            block.IsTextTrimmedChanged += OnIsTextTrimmedChanged;
            UpdateToolTip(block);
        }
        else
        {
            block.IsTextTrimmedChanged -= OnIsTextTrimmedChanged;
            ToolTipService.SetToolTip(block, null);
        }
    }

    private static void OnIsTextTrimmedChanged(TextBlock sender, IsTextTrimmedChangedEventArgs args)
        => UpdateToolTip(sender);

    private static void UpdateToolTip(TextBlock block)
    {
        if (!block.IsTextTrimmed)
        {
            ToolTipService.SetToolTip(block, null);
            return;
        }

        var toolTip = new ToolTip();
        toolTip.SetBinding(ContentControl.ContentProperty, new Binding
        {
            Source = block,
            Path = new PropertyPath(nameof(TextBlock.Text)),
            Mode = BindingMode.OneWay,
        });
        ToolTipService.SetToolTip(block, toolTip);
    }
}
