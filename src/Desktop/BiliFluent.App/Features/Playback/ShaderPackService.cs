// Copyright (c) BiliFluent. All rights reserved.

using Windows.Networking.BackgroundTransfer;
using Windows.Storage;

namespace BiliCopilot.UI.Features.Playback;

internal sealed class ShaderPackService
{
    internal static ShaderPackService Shared { get; } = new();

    private readonly ShaderPackStore _store = new(
        Path.Combine(Package.Current.InstalledPath, "Assets"),
        Path.Combine(Microsoft.Windows.Storage.ApplicationData.GetDefault().LocalCacheFolder.Path, "Shaders"));
    private readonly Dictionary<string, SemaphoreSlim> _packLocks = ShaderPackCatalog.Packs.ToDictionary(pack => pack.Id, _ => new SemaphoreSlim(1));

    internal bool IsPackInstalled(string packId)
        => ShaderPackCatalog.Find(packId) is { } pack && _store.IsPackInstalled(pack);

    internal string? ResolveShaderFile(string packId, string relativeFileName)
        => _store.ResolveShaderFile(packId, relativeFileName);

    internal (string[] Paths, ShaderSelection Selection) ResolveSelection(ShaderSelection selection)
        => ShaderPresetFiles.Resolve(_store, selection);

    internal string[] ListCustomShaders() => _store.ListCustomShaders();

    internal async Task<StorageFolder> GetCustomShaderDirectoryAsync()
    {
        var path = await Task.Run(() => Directory.CreateDirectory(_store.CustomPath).FullName).ConfigureAwait(false);
        return await StorageFolder.GetFolderFromPathAsync(path).AsTask().ConfigureAwait(false);
    }

    internal Task DownloadPackAsync(string packId, IProgress<ShaderPackProgress>? progress, CancellationToken token)
        => WithPackLockAsync(packId, pack => _store.InstallAsync(pack, DownloadFileAsync, progress, token), token);

    internal Task DeletePackAsync(string packId)
        => WithPackLockAsync(packId, pack => Task.Run(() => _store.DeletePack(pack)), CancellationToken.None);

    private async Task WithPackLockAsync(string packId, Func<ShaderPack, Task> action, CancellationToken token)
    {
        var pack = ShaderPackCatalog.Find(packId) ?? throw new ArgumentException("Unknown shader pack.", nameof(packId));
        var gate = _packLocks[packId];
        await gate.WaitAsync(token).ConfigureAwait(false);
        try { await action(pack).ConfigureAwait(false); }
        finally { gate.Release(); }
    }

    private static async Task DownloadFileAsync(Uri source, string path, Action<long> reportBytes, CancellationToken token)
    {
        var folder = await StorageFolder.GetFolderFromPathAsync(Path.GetDirectoryName(path)!).AsTask(token).ConfigureAwait(false);
        var file = await folder.CreateFileAsync(Path.GetFileName(path), CreationCollisionOption.FailIfExists).AsTask(token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        var operation = new BackgroundDownloader { CostPolicy = BackgroundTransferCostPolicy.Default }.CreateDownload(source, file);
        var progress = new Progress<DownloadOperation>(op =>
        {
            var current = op.Progress;
            var bytes = current.TotalBytesToReceive == 0 ? current.BytesReceived : Math.Min(current.BytesReceived, current.TotalBytesToReceive);
            reportBytes((long)Math.Min(bytes, (ulong)long.MaxValue));
        });
        await operation.StartAsync().AsTask(token, progress).ConfigureAwait(false);
    }
}
