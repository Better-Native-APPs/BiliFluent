// Copyright (c) Bili Copilot. All rights reserved.

using System.Collections.Concurrent;
using System.IO.Enumeration;

namespace BiliCopilot.UI.Controls;

internal readonly record struct CoverCacheCleanupStats(
    int ScannedFiles,
    int DeletedFiles,
    int DeletedPartials,
    int SkippedActiveOrStale,
    int BatchYields,
    long FinalTotalBytes);

/// <summary>
/// Single-pass <see cref="FileSystemEnumerable{TResult}"/> cache scanner and bounded-batch evictor.
/// Reads file size and timestamps directly from OS directory enumeration entries without per-file stat calls.
/// </summary>
internal static class CoverImageCacheCleaner
{
    internal const int DefaultScanBatchSize = 256;
    internal const int DefaultEvictBatchSize = 64;
    internal static readonly TimeSpan DefaultBatchYieldDelay = TimeSpan.FromMilliseconds(5);

    private readonly record struct CacheFileEntry(
        string FullPath,
        long Length,
        DateTime LastAccessTimeUtc,
        DateTime CreationTimeUtc,
        string? PartialDestinationPath);

    internal static async Task<CoverCacheCleanupStats> CleanupAsync(
        string folderPath,
        long cacheBudgetBytes,
        TimeSpan maxAge,
        TimeSpan partialMaxAge,
        ConcurrentDictionary<string, byte> activeCacheFiles,
        Action<string>? onFileDeleted,
        Func<Exception, bool> isAccessFailure,
        DateTime? utcNow = null,
        int scanBatchSize = DefaultScanBatchSize,
        int evictBatchSize = DefaultEvictBatchSize,
        TimeSpan? batchYieldDelay = null,
        CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(folderPath))
        {
            return default;
        }

        var effectiveScanBatch = Math.Max(1, scanBatchSize);
        var effectiveEvictBatch = Math.Max(1, evictBatchSize);
        var yieldDelay = batchYieldDelay ?? DefaultBatchYieldDelay;
        var now = utcNow ?? DateTime.UtcNow;

        var liveFiles = new List<CacheFileEntry>();
        List<CacheFileEntry>? expiredFiles = null;
        List<(string Path, string Destination)>? stalePartials = null;
        long totalBytes = 0;
        var scannedFiles = 0;
        var deletedFiles = 0;
        var deletedPartials = 0;
        var skippedActiveOrStale = 0;
        var batchYields = 0;

        try
        {
            var enumerable = new FileSystemEnumerable<CacheFileEntry>(
                folderPath,
                static (ref FileSystemEntry entry) =>
                {
                    var fullPath = entry.ToFullPath();
                    string? partialDestination = null;
                    var partialIndex = entry.FileName.IndexOf(".partial-", StringComparison.Ordinal);
                    if (partialIndex >= 0)
                    {
                        partialDestination = Path.Join(entry.Directory, entry.FileName[..partialIndex]);
                    }

                    return new CacheFileEntry(
                        fullPath,
                        entry.Length,
                        entry.LastAccessTimeUtc.UtcDateTime,
                        entry.CreationTimeUtc.UtcDateTime,
                        partialDestination);
                },
                new EnumerationOptions
                {
                    IgnoreInaccessible = true,
                    RecurseSubdirectories = false,
                    ReturnSpecialDirectories = false,
                    AttributesToSkip = 0,
                })
            {
                ShouldIncludePredicate = static (ref FileSystemEntry entry) => !entry.IsDirectory,
            };

            var scanBatchCount = 0;
            foreach (var entry in enumerable)
            {
                cancellationToken.ThrowIfCancellationRequested();
                scannedFiles++;
                scanBatchCount++;

                if (entry.PartialDestinationPath is not null)
                {
                    if (now - entry.CreationTimeUtc > partialMaxAge)
                    {
                        stalePartials ??= [];
                        stalePartials.Add((entry.FullPath, entry.PartialDestinationPath));
                    }
                }
                else
                {
                    totalBytes += entry.Length;
                    if (now - entry.CreationTimeUtc > maxAge)
                    {
                        expiredFiles ??= [];
                        expiredFiles.Add(entry);
                    }
                    else
                    {
                        liveFiles.Add(entry);
                    }
                }

                if (scanBatchCount >= effectiveScanBatch)
                {
                    scanBatchCount = 0;
                    batchYields++;
                    await YieldBatchAsync(yieldDelay, cancellationToken).ConfigureAwait(false);
                }
            }
        }
        catch (Exception ex) when (isAccessFailure(ex))
        {
            // Directory clearing or transient access failure during scan: continue with collected entries.
        }

        var evictBatchCount = 0;

        if (stalePartials is not null)
        {
            foreach (var (partialPath, destination) in stalePartials)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!activeCacheFiles.TryAdd(destination, 0))
                {
                    skippedActiveOrStale++;
                    continue;
                }

                try
                {
                    File.Delete(partialPath);
                    deletedPartials++;
                }
                catch (Exception ex) when (isAccessFailure(ex))
                {
                }
                finally
                {
                    activeCacheFiles.TryRemove(destination, out _);
                }

                evictBatchCount++;
                if (evictBatchCount >= effectiveEvictBatch)
                {
                    evictBatchCount = 0;
                    batchYields++;
                    await YieldBatchAsync(yieldDelay, cancellationToken).ConfigureAwait(false);
                }
            }
        }

        // Evict expired files first so fresh hot covers are never evicted to make room for expired ones.
        if (expiredFiles is not null)
        {
            foreach (var file in expiredFiles)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (TryEvictFile(file, activeCacheFiles, onFileDeleted, isAccessFailure, ref totalBytes, ref deletedFiles, ref skippedActiveOrStale))
                {
                    evictBatchCount++;
                    if (evictBatchCount >= effectiveEvictBatch)
                    {
                        evictBatchCount = 0;
                        batchYields++;
                        await YieldBatchAsync(yieldDelay, cancellationToken).ConfigureAwait(false);
                    }
                }
            }
        }

        if (totalBytes <= cacheBudgetBytes)
        {
            return new CoverCacheCleanupStats(scannedFiles, deletedFiles, deletedPartials, skippedActiveOrStale, batchYields, Math.Max(0, totalBytes));
        }

        liveFiles.Sort(static (left, right) => left.LastAccessTimeUtc.CompareTo(right.LastAccessTimeUtc));

        foreach (var file in liveFiles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (totalBytes <= cacheBudgetBytes)
            {
                break;
            }

            if (TryEvictFile(file, activeCacheFiles, onFileDeleted, isAccessFailure, ref totalBytes, ref deletedFiles, ref skippedActiveOrStale))
            {
                evictBatchCount++;
                if (evictBatchCount >= effectiveEvictBatch)
                {
                    evictBatchCount = 0;
                    batchYields++;
                    await YieldBatchAsync(yieldDelay, cancellationToken).ConfigureAwait(false);
                }
            }
        }

        return new CoverCacheCleanupStats(scannedFiles, deletedFiles, deletedPartials, skippedActiveOrStale, batchYields, Math.Max(0, totalBytes));
    }

    private static bool TryEvictFile(
        CacheFileEntry file,
        ConcurrentDictionary<string, byte> activeCacheFiles,
        Action<string>? onFileDeleted,
        Func<Exception, bool> isAccessFailure,
        ref long totalBytes,
        ref int deletedFiles,
        ref int skippedActiveOrStale)
    {
        if (!activeCacheFiles.TryAdd(file.FullPath, 0))
        {
            skippedActiveOrStale++;
            return false;
        }

        try
        {
            var current = new FileInfo(file.FullPath);
            if (!current.Exists)
            {
                totalBytes -= file.Length;
                return false;
            }

            // A completed read or replacement after the scan makes this snapshot stale.
            var currentLength = current.Length;
            totalBytes += currentLength - file.Length;
            if (current.LastAccessTimeUtc != file.LastAccessTimeUtc
                || current.CreationTimeUtc != file.CreationTimeUtc
                || currentLength != file.Length)
            {
                skippedActiveOrStale++;
                return false;
            }

            current.Delete();
            onFileDeleted?.Invoke(file.FullPath);
            deletedFiles++;
            totalBytes -= currentLength;
            return true;
        }
        catch (Exception ex) when (isAccessFailure(ex))
        {
            return false;
        }
        finally
        {
            activeCacheFiles.TryRemove(file.FullPath, out _);
        }
    }

    private static async Task YieldBatchAsync(TimeSpan delay, CancellationToken cancellationToken)
    {
        if (delay > TimeSpan.Zero)
        {
            await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await Task.Yield();
        }
    }
}
