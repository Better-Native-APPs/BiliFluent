// Copyright (c) BiliFluent. All rights reserved.

using BiliCopilot.UI.Services.Notifications;
using Microsoft.UI.Dispatching;
using WinRT;

namespace BiliCopilot.UI;

/// <summary>
/// Custom entry point that routes Windows App SDK COM background task launches away from WinUI XAML.
/// </summary>
public static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ComWrappersSupport.InitializeComWrappers();

        if (args.Any(a => string.Equals(a, BackgroundTaskComServer.ServerArgument, StringComparison.OrdinalIgnoreCase)))
        {
            BackgroundTaskComServer.Run(VideoMomentBackgroundTask.Clsid);
            return;
        }

        Application.Start(static p =>
        {
            var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
            SynchronizationContext.SetSynchronizationContext(context);
            _ = new App();
        });
    }
}
