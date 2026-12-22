// Copyright (c) BiliFluent. All rights reserved.

using System.Runtime.InteropServices;

namespace BiliCopilot.UI.ViewModels.Components;

/// <summary>Keeps unloaded native comment subscribers from interrupting a state reset.</summary>
internal static class CommentResetGuard
{
    internal static void Run(Action reset, Action<COMException> warn)
    {
        try
        {
            reset();
        }
        catch (COMException ex)
        {
            warn(ex);
        }
    }
}
