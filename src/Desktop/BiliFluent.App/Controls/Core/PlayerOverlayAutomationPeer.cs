// Copyright (c) BiliFluent. All rights reserved.

using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;

namespace BiliCopilot.UI.Controls.Core;

/// <summary>Exposes the player's transport wake action to automation clients.</summary>
internal sealed partial class PlayerOverlayAutomationPeer(PlayerOverlay owner) : FrameworkElementAutomationPeer(owner), IInvokeProvider
{
    private readonly PlayerOverlay _owner = owner;

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Group;
    protected override string GetClassNameCore() => nameof(PlayerOverlay);
    protected override bool IsControlElementCore() => true;
    protected override string GetItemStatusCore() => AutomationProperties.GetItemStatus(Owner);
    protected override object? GetPatternCore(PatternInterface patternInterface)
        => patternInterface == PatternInterface.Invoke ? this : base.GetPatternCore(patternInterface);
    public void Invoke() => _owner.ShowControlsForAutomation();
}
