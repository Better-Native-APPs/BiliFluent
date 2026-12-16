// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.Controls.Components;
using BiliCopilot.UI.ViewModels.Items;
using Richasy.BiliKernel.Models.User;
using Richasy.WinUIKernel.Share.Base;
using System.Globalization;

namespace BiliCopilot.UI.Controls.Message;

/// <summary>
/// 通知消息卡片控件.
/// </summary>
public sealed partial class NotifyMessageCardControl : NotifyMessageCardControlBase
{
    /// <summary>
    /// Initializes a new instance of the <see cref="NotifyMessageCardControl"/> class.
    /// </summary>
    public NotifyMessageCardControl()
    {
        InitializeComponent();
    }

    internal static string GetCardAutomationId(NotifyMessage? data)
        => data is null ? string.Empty
            : CardAccessibilityFormatter.Id("NotifyMessageCard", data.Id, data.Type?.ToString(), data.SourceId,
                data.PublishTime?.UtcTicks.ToString(CultureInfo.InvariantCulture), data.Users?.FirstOrDefault()?.Id, data.Message);
}

/// <summary>
/// 通知消息卡片控件.
/// </summary>
public abstract class NotifyMessageCardControlBase : LayoutUserControlBase<NotifyMessageItemViewModel>;
