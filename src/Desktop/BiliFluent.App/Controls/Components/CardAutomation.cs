// Copyright (c) Bili Copilot. All rights reserved.

using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using System.ComponentModel;

namespace BiliCopilot.UI.Controls.Components;

/// <summary>Applies semantic metadata to the existing interactive or read-only card surface.</summary>
internal static class CardAutomation
{
    internal static void Set(UIElement target, string id = "", string name = "", string status = "")
    {
        AutomationProperties.SetAutomationId(target, id);
        AutomationProperties.SetName(target, name);
        AutomationProperties.SetItemStatus(target, status);
    }
}

/// <summary>Refreshes a realized card when relevant item properties change.</summary>
internal sealed class CardAutomationObserver
{
    private readonly FrameworkElement _owner;
    private readonly Action _refresh;
    private readonly string[] _properties;
    private INotifyPropertyChanged? _item;
    private INotifyPropertyChanged? _observed;

    internal CardAutomationObserver(FrameworkElement owner, Action refresh, params string[] properties)
    {
        _owner = owner;
        _refresh = refresh;
        _properties = properties;
        // The layout base removes its own Loaded handler on first unload.
        owner.Loaded += OnLoaded;
        owner.Unloaded += OnUnloaded;
    }

    internal void SetItem(INotifyPropertyChanged? item)
    {
        _item = item;
        Observe(_owner.IsLoaded ? item : null);
        _refresh();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Observe(_item);
        _refresh();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e) => Observe(null);

    private void Observe(INotifyPropertyChanged? item)
    {
        if (ReferenceEquals(_observed, item))
        {
            return;
        }

        _observed?.PropertyChanged -= OnChanged;
        _observed = item;
        _observed?.PropertyChanged += OnChanged;
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (string.IsNullOrEmpty(args.PropertyName) || _properties.Contains(args.PropertyName, StringComparer.Ordinal))
        {
            _refresh();
        }
    }
}

/// <summary>Provides a group peer for embedded templates that intentionally have no card button.</summary>
internal sealed partial class EmbeddedCardAutomationPeer(FrameworkElement owner) : FrameworkElementAutomationPeer(owner)
{
    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Group;

    protected override string GetClassNameCore() => Owner.GetType().Name;

    protected override bool IsControlElementCore() => !string.IsNullOrEmpty(AutomationProperties.GetAutomationId(Owner));

    protected override bool IsContentElementCore() => IsControlElementCore();
}
