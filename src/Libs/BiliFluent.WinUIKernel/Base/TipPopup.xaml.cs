// Copyright (c) Richasy. All rights reserved.
// Licensed under the MIT License.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;

namespace Richasy.WinUIKernel.Share.Base;

/// <summary>
/// 消息提醒.
/// </summary>
public sealed partial class TipPopup : LayoutUserControlBase
{
    /// <summary>
    /// <see cref="Text"/>的依赖属性.
    /// </summary>
    public static readonly DependencyProperty TextProperty =
        DependencyProperty.Register(nameof(Text), typeof(string), typeof(TipPopup), new PropertyMetadata(string.Empty, OnTextChanged));

    /// <summary>
    /// Initializes a new instance of the <see cref="TipPopup"/> class.
    /// </summary>
    public TipPopup() => InitializeComponent();

    /// <summary>
    /// 显示文本.
    /// </summary>
    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    /// <summary>
    /// 显示内容.
    /// </summary>
    /// <param name="type">信息级别.</param>
    /// <returns><see cref="Task"/>.</returns>
    public async Task ShowAsync(InfoType type = InfoType.Information)
    {
        PopupContainer.Status = type;
        Visibility = Visibility.Visible;
        BroadcastText();
        await Task.Delay(TimeSpan.FromSeconds(3.5));
        Visibility = Visibility.Collapsed;
    }

    private static void OnTextChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        var popup = (TipPopup)sender;
        if (popup.Visibility == Visibility.Visible)
        {
            popup.BroadcastText();
        }
    }

    private void BroadcastText()
    {
        PopupContainer.Text = Text;
        AutomationProperties.SetName(PopupContainer, Text);
        var peer = FrameworkElementAutomationPeer.FromElement(PopupContainer)
            ?? FrameworkElementAutomationPeer.CreatePeerForElement(PopupContainer);
        peer?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }
}
