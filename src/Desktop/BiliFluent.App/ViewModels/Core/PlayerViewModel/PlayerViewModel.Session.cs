using Microsoft.Extensions.Logging;
using WinUIEx.Messaging;

namespace BiliCopilot.UI.ViewModels.Core;

public sealed partial class PlayerViewModel
{
    private const uint WmWtsSessionChange = 0x02B1;
    private const int WtsSessionLock = 0x7;
    private const int WtsSessionUnlock = 0x8;
    private const uint NotifyForThisSession = 0;

#pragma warning disable CA2213 // The cached close worker calls StopWatchingWindowsSession on the host UI thread.
    private WindowMessageMonitor? _sessionMessageMonitor;
#pragma warning restore CA2213
    private nint _sessionNotificationWindow;
    private bool? _sessionStopScreensaver;
    private bool _applyingSessionScreensaver;

    private void WatchWindowsSession(nint hwnd)
    {
        var monitor = new WindowMessageMonitor(hwnd);
        if (!PInvoke.WTSRegisterSessionNotification(new(hwnd), NotifyForThisSession))
        {
            monitor.Dispose();
            logger.LogWarning("Playback | Windows session notifications could not be registered.");
            return;
        }

        _sessionNotificationWindow = hwnd;
        _sessionMessageMonitor = monitor;
        monitor.WindowMessageReceived += OnWindowsSessionMessage;
    }

    private void StopWatchingWindowsSession()
    {
        if (_sessionMessageMonitor is null) return;
        _sessionMessageMonitor.WindowMessageReceived -= OnWindowsSessionMessage;
        _ = PInvoke.WTSUnRegisterSessionNotification(new(_sessionNotificationWindow));
        _sessionMessageMonitor.Dispose();
        _sessionMessageMonitor = null;
    }

    private void OnWindowsSessionMessage(object? sender, WindowMessageEventArgs args)
    {
        if (args.Message.MessageId != WmWtsSessionChange || IsPlaybackClosing) return;
        var reason = (nint)args.Message.WParam;
        if (reason != WtsSessionLock && reason != WtsSessionUnlock) return;

        _sessionStopScreensaver = reason == WtsSessionUnlock;
        _ = OwnWork(ApplySessionScreensaverAsync());
    }

    private async Task ApplySessionScreensaverAsync()
    {
        if (_applyingSessionScreensaver) return;
        _applyingSessionScreensaver = true;
        try
        {
            while (!IsPlaybackClosing && _clientConfigured && _sessionStopScreensaver is { } enabled
                && Client is { IsDisposed: false } client)
            {
                var result = await client.SetStopScreensaverAsync(enabled);
                if (result.IsFailed && !client.IsDisposed)
                    logger.LogWarning("Playback | could not update the mpv display sleep policy.");
                if (enabled == _sessionStopScreensaver && ReferenceEquals(client, Client)) break;
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning("Playback | display sleep update failed ({Error}).", ex.GetType().Name);
        }
        finally
        {
            _applyingSessionScreensaver = false;
        }
    }
}
