using BiliCopilot.UI.Hosting;
using BiliCopilot.UI.ViewModels.Core;
using Microsoft.Extensions.Logging;
using System.Runtime.InteropServices;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Streams;
using WinUIEx;

namespace BiliCopilot.UI.Toolkits;

internal static class PlayerShareToolkit
{
    internal static void Show(IPlayerHost? host, AppViewModel app, ILogger logger, Func<string> getUrl,
        string? title, string? description, Uri? thumbnail)
    {
        DataTransferManager? manager = null;
        var subscribed = false;
        DataPackage? data = null;
        try
        {
            var handle = host?.OwnerHwnd ?? IntPtr.Zero;
            if (handle == IntPtr.Zero)
            {
                handle = app.ActivatedWindow?.GetWindowHandle() ?? IntPtr.Zero;
            }

            if (handle == IntPtr.Zero)
            {
                logger.LogWarning("Cannot share playback: no owner window handle is available.");
                return;
            }

            if (!Uri.TryCreate(getUrl(), UriKind.Absolute, out var link) || !IsWebUri(link))
            {
                logger.LogWarning("Cannot share playback: the playback link is invalid.");
                return;
            }

            data = new DataPackage();
            data.SetText(link.AbsoluteUri);
            data.SetWebLink(link);
            // Windows requires a nonempty title, but description and thumbnail are optional.
            data.Properties.Title = string.IsNullOrWhiteSpace(title) ? link.AbsoluteUri : title;
            if (!string.IsNullOrWhiteSpace(description))
            {
                data.Properties.Description = description;
            }

            if (IsWebUri(thumbnail))
            {
                data.Properties.Thumbnail = RandomAccessStreamReference.CreateFromUri(thumbnail!);
            }

            manager = DataTransferManagerInterop.GetForWindow(handle);
            manager.DataRequested += OnDataRequested;
            subscribed = true;
            DataTransferManagerInterop.ShowShareUIForWindow(handle);
        }
        catch (COMException ex)
        {
            logger.LogError(ex, "Windows share UI failed for playback (HRESULT 0x{HResult:X8}).", ex.HResult);
            if (subscribed) RemoveHandler(manager!);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to prepare the playback share.");
            if (subscribed) RemoveHandler(manager!);
        }

        void OnDataRequested(DataTransferManager sender, DataRequestedEventArgs args)
        {
            try
            {
                args.Request.Data = data!;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Failed to provide the playback share data.");
            }
            finally
            {
                RemoveHandler(sender);
            }
        }

        void RemoveHandler(DataTransferManager sender)
        {
            subscribed = false;
            try
            {
                sender.DataRequested -= OnDataRequested;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Failed to detach the playback share handler.");
            }
        }
    }

    private static bool IsWebUri(Uri? uri)
        => uri is { IsAbsoluteUri: true } && !string.IsNullOrEmpty(uri.Host) && uri.Scheme is "https" or "http";
}
