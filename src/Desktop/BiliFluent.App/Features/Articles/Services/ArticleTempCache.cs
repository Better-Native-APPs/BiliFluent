// Copyright (c) Bili Copilot. All rights reserved.

using Richasy.BiliKernel.Models.Article;
using System.Security.Cryptography;

namespace BiliCopilot.UI.Services.Articles;

/// <summary>Bounded disposable article bodies and short-lived, session-scoped interaction metadata.</summary>
internal sealed class ArticleTempCache
{
    private const long BudgetBytes = 64L * 1024 * 1024;
    private const int MetadataCapacity = 128;
    private static readonly TimeSpan Lifetime = TimeSpan.FromHours(24);
    private readonly SemaphoreSlim _gate = new(1);
    private readonly Dictionary<string, (ArticleMetadata Value, DateTime Expires)> _metadata = new(StringComparer.Ordinal);
    private int _generation;

    internal static ArticleTempCache Shared { get; } = new();
    internal static string CacheDirectory => ManagedTemporaryCache.GetDirectory("ArticleCache");
    internal int Generation => Volatile.Read(ref _generation);

    private ArticleTempCache() => _ = Task.Run(CleanupAsync);

    internal async Task<string?> ReadAsync(string key, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var file = new FileInfo(GetPath(key));
            if (!file.Exists) return null;
            if (DateTime.UtcNow - file.LastWriteTimeUtc > Lifetime || file.Length > ArticleRawHtmlClient.MaximumBodyBytes)
            {
                file.Delete();
                return null;
            }
            var text = await File.ReadAllTextAsync(file.FullName, Encoding.UTF8, cancellationToken).ConfigureAwait(false);
            File.SetLastAccessTimeUtc(file.FullName, DateTime.UtcNow);
            return text;
        }
        catch (Exception ex) when (ManagedTemporaryCache.IsAccessFailure(ex))
        {
            return null;
        }
        finally { _gate.Release(); }
    }

    internal async Task WriteAsync(string key, string content, int generation, CancellationToken cancellationToken)
    {
        if (Encoding.UTF8.GetByteCount(content) > ArticleRawHtmlClient.MaximumBodyBytes) return;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        string? partial = null;
        try
        {
            if (generation != Generation) return;
            Directory.CreateDirectory(CacheDirectory);
            var path = GetPath(key);
            partial = path + ".partial-" + Guid.NewGuid().ToString("N");
            await File.WriteAllTextAsync(partial, content, new UTF8Encoding(false), cancellationToken).ConfigureAwait(false);
            File.Move(partial, path, overwrite: true);
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
            File.SetLastAccessTimeUtc(path, DateTime.UtcNow);
            CleanupLocked();
        }
        catch (Exception ex) when (ManagedTemporaryCache.IsAccessFailure(ex)) { }
        finally
        {
            if (partial is not null)
            {
                try { File.Delete(partial); }
                catch (Exception ex) when (ManagedTemporaryCache.IsAccessFailure(ex)) { }
            }
            _gate.Release();
        }
    }

    internal ArticleMetadata? ReadMetadata(string key)
    {
        lock (_metadata)
        {
            if (_metadata.TryGetValue(key, out var entry) && entry.Expires > DateTime.UtcNow) return entry.Value;
            _metadata.Remove(key);
            return null;
        }
    }

    internal void WriteMetadata(string key, ArticleMetadata value, int generation)
    {
        lock (_metadata)
        {
            if (generation != Generation) return;
            if (_metadata.Count >= MetadataCapacity)
                _metadata.Remove(_metadata.MinBy(pair => pair.Value.Expires).Key);
            // Authenticated flags change independently of the body; do not persist them for 24 hours.
            _metadata[key] = (value, DateTime.UtcNow.AddMinutes(5));
        }
    }

    internal async Task ClearAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            Interlocked.Increment(ref _generation);
            lock (_metadata) _metadata.Clear();
            ManagedTemporaryCache.ClearDirectory(CacheDirectory);
        }
        finally { _gate.Release(); }
    }

    internal async Task RemoveAsync(string key, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try { File.Delete(GetPath(key)); }
        catch (Exception ex) when (ManagedTemporaryCache.IsAccessFailure(ex)) { }
        finally { _gate.Release(); }
    }

    private async Task CleanupAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try { CleanupLocked(); }
        catch (Exception ex) when (ManagedTemporaryCache.IsAccessFailure(ex)) { }
        finally { _gate.Release(); }
    }

    private static void CleanupLocked()
    {
        if (!Directory.Exists(CacheDirectory)) return;
        var now = DateTime.UtcNow;
        var files = new List<FileInfo>();
        foreach (var path in Directory.EnumerateFiles(CacheDirectory))
        {
            try
            {
                var file = new FileInfo(path);
                if (file.Name.Contains(".partial-", StringComparison.Ordinal) || now - file.LastWriteTimeUtc > Lifetime)
                    file.Delete();
                else files.Add(file);
            }
            catch (Exception ex) when (ManagedTemporaryCache.IsAccessFailure(ex)) { }
        }
        var size = files.Sum(file => file.Length);
        foreach (var file in files.OrderBy(file => file.LastAccessTimeUtc))
        {
            if (size <= BudgetBytes) break;
            try { var length = file.Length; file.Delete(); size -= length; }
            catch (Exception ex) when (ManagedTemporaryCache.IsAccessFailure(ex)) { }
        }
    }

    private static string GetPath(string key)
        => Path.Combine(CacheDirectory, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key))) + ".txt");
}
