// Copyright (c) Bili Copilot. All rights reserved.

using System.Runtime.InteropServices;

namespace BiliCopilot.UI.Services;

/// <summary>App-owned disposable storage; never scans or deletes unrelated temporary data.</summary>
internal static class ManagedTemporaryCache
{
    private static int _legacyImageCacheAttempted;

    internal static string GetDirectory(string name)
    {
        try
        {
            return Path.Combine(Microsoft.Windows.Storage.ApplicationData.GetDefault().TemporaryFolder.Path, name);
        }
        catch (Exception ex) when (IsAccessFailure(ex))
        {
            return Path.Combine(Path.GetTempPath(), "BiliFluent", name);
        }
    }

    internal static bool IsAccessFailure(Exception ex)
        => ex is IOException or UnauthorizedAccessException or COMException or InvalidOperationException;

    internal static long CalculateSize(string directory, bool unlockedOnly = false)
    {
        long size = 0;
        VisitFiles(directory, path =>
        {
            using var probe = unlockedOnly ? new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None) : null;
            size += new FileInfo(path).Length;
        });
        return size;
    }

    internal static void ClearDirectory(string directory, bool unlockedOnly = false)
        => VisitFiles(directory, path =>
        {
            // Delete while holding an exclusive handle so an active writer cannot race the probe.
            if (unlockedOnly)
            {
                using var probe = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None,
                    1, FileOptions.DeleteOnClose);
            }
            else
            {
                File.Delete(path);
            }
        });

    private static void VisitFiles(string directory, Action<string> action)
    {
        try
        {
            if (!Directory.Exists(directory)) return;
            foreach (var path in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
            {
                try { action(path); }
                catch (Exception ex) when (IsAccessFailure(ex)) { }
            }
        }
        catch (Exception ex) when (IsAccessFailure(ex)) { }
    }

    internal static void ClearLegacyImageCache()
    {
        // No repeated traversal this session, including when the folder is absent or locked.
        if (Interlocked.Exchange(ref _legacyImageCacheAttempted, 1) != 0) return;

        try
        {
            var path = Path.Combine(Microsoft.Windows.Storage.ApplicationData.GetDefault().LocalCacheFolder.Path, "ImageExCache");
            if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
        }
        catch (Exception ex) when (IsAccessFailure(ex)) { }
    }
}
