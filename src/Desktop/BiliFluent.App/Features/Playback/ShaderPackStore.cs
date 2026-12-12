// Copyright (c) BiliFluent. All rights reserved.

using System.Security.Cryptography;

namespace BiliCopilot.UI.Features.Playback;

internal readonly record struct ShaderPackProgress(long BytesReceived, long TotalBytes);

internal delegate Task ShaderDownload(Uri source, string temporaryPath, Action<long> reportBytes, CancellationToken cancellationToken);

internal sealed class ShaderPackStore(string assetsPath, string shadersPath)
{
    internal string PacksPath => Path.Combine(shadersPath, "Packs");
    internal string CustomPath => Path.Combine(shadersPath, "Custom");

    internal bool IsPackInstalled(ShaderPack pack)
        => pack.Files.All(file => HasSize(Path.Combine(PacksPath, pack.Id, file.RelativePath), file.ByteSize));

    internal string? ResolveShaderFile(string? packId, string relativeFileName)
    {
        // Paths are catalog or preset literals, never user input.
        var builtIn = Path.Combine(assetsPath, relativeFileName);
        if (File.Exists(builtIn)) return builtIn;

        var pack = packId is null ? null : ShaderPackCatalog.Find(packId);
        var file = pack?.Files.FirstOrDefault(file => file.RelativePath == relativeFileName);
        if (file is null) return null;
        var installed = Path.Combine(PacksPath, pack!.Id, relativeFileName);
        return HasSize(installed, file.ByteSize) ? installed : null;
    }

    internal string[] ListCustomShaders()
        => Directory.Exists(CustomPath)
            ? Directory.EnumerateFiles(CustomPath)
                .Where(IsShaderExtension)
                .Select(Path.GetFileName)
                .OfType<string>()
                .Order(StringComparer.CurrentCultureIgnoreCase)
                .ToArray()
            : [];

    internal string? ResolveCustomShader(string? name)
    {
        if (string.IsNullOrEmpty(name) || name != Path.GetFileName(name) || name.IndexOfAny(['\\', '/', ':']) >= 0
            || !IsShaderExtension(name))
            return null;

        var file = Path.Combine(CustomPath, name);
        return File.Exists(file) ? file : null;
    }

    internal async Task InstallAsync(ShaderPack pack, ShaderDownload download, IProgress<ShaderPackProgress>? progress, CancellationToken token)
    {
        if (IsPackInstalled(pack)) return;

        var target = Path.Combine(PacksPath, pack.Id);
        var staging = Path.Combine(PacksPath, $".install-{pack.Id}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(staging);
        try
        {
            var total = pack.ByteSize;
            long acceptedBytes = 0;
            foreach (var file in pack.Files)
            {
                token.ThrowIfCancellationRequested();
                var destination = Path.Combine(staging, file.RelativePath);
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                var start = acceptedBytes;
                await DownloadVerifiedAsync(file, destination, download, received =>
                    progress?.Report(new(start + Math.Clamp(received, 0, file.ByteSize), total)), token).ConfigureAwait(false);
                acceptedBytes += file.ByteSize;
                progress?.Report(new(acceptedBytes, total));
            }

            token.ThrowIfCancellationRequested();
            DeletePack(pack);
            Directory.Move(staging, target);
        }
        finally
        {
            if (Directory.Exists(staging))
                Directory.Delete(staging, recursive: true);
        }
    }

    internal void DeletePack(ShaderPack pack)
    {
        var target = Path.Combine(PacksPath, pack.Id);
        if (Directory.Exists(target))
            Directory.Delete(target, recursive: true);
    }

    private static async Task DownloadVerifiedAsync(ShaderPackFile file, string destination, ShaderDownload download, Action<long> reportBytes, CancellationToken token)
    {
        var temporary = destination + ".part";
        foreach (var source in new[] { file.PrimaryUrl, file.FallbackUrl })
        {
            try
            {
                token.ThrowIfCancellationRequested();
                reportBytes(0);
                await download(source, temporary, reportBytes, token).ConfigureAwait(false);
                await using (var stream = File.OpenRead(temporary))
                {
                    if (stream.Length != file.ByteSize ||
                        !string.Equals(Convert.ToHexString(await SHA256.HashDataAsync(stream, token).ConfigureAwait(false)),
                            file.Sha256, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException($"Shader pack integrity check failed for {file.RelativePath}.");
                }

                token.ThrowIfCancellationRequested();
                File.Move(temporary, destination);
                return;
            }
            catch (Exception ex) when (source == file.PrimaryUrl && !token.IsCancellationRequested && ex is not OperationCanceledException)
            {
                // A failed transfer or integrity check may still succeed on the second mirror.
            }
            finally
            {
                File.Delete(temporary);
            }
        }
    }

    private static bool HasSize(string path, long byteSize)
    {
        try
        {
            return new FileInfo(path).Length == byteSize;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    private static bool IsShaderExtension(string path)
        => Path.GetExtension(path) is var extension
            && (extension.Equals(".glsl", StringComparison.OrdinalIgnoreCase) || extension.Equals(".hook", StringComparison.OrdinalIgnoreCase));
}
