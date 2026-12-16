// Copyright (c) BiliFluent. All rights reserved.

namespace BiliCopilot.UI.Controls.Core;

/// <summary>Separates model synchronization from keyboard, pointer and UI Automation input.</summary>
internal sealed class SliderSynchronizationGate
{
    private bool _isSynchronizing;

    public void Synchronize(Action update)
    {
        var previous = _isSynchronizing;
        _isSynchronizing = true;
        try { update(); }
        finally { _isSynchronizing = previous; }
    }

    public bool ShouldCommit(bool loaded, bool enabled, bool hasModel,
        double oldValue, double newValue, double modelValue, double minimum, double maximum)
        => !_isSynchronizing && loaded && enabled && hasModel
            && double.IsFinite(newValue) && double.IsFinite(modelValue)
            && newValue >= minimum && newValue <= maximum
            && oldValue != newValue && newValue != Math.Clamp(modelValue, minimum, maximum);
}
