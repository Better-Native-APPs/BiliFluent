// Copyright (c) BiliFluent. All rights reserved.

using BiliCopilot.UI.Models.Constants;
using BiliCopilot.UI.Platform.Settings;
using BiliCopilot.UI.Resolvers;
using BiliCopilot.UI.Services;
using Microsoft.Extensions.Logging;

namespace BiliCopilot.UI.Features.Playback;

/// <summary>
/// Coordinates shared adaptive device memory across player instances.
/// </summary>
public sealed class AdaptiveDeviceMemoryCoordinator
{
    private readonly object _sync = new();
    private readonly IAppSettingsService _settings;
    private readonly ILogger<AdaptiveDeviceMemoryCoordinator> _logger;
    private readonly Func<string> _memoryPath;
    private AdaptiveDeviceMemory? _memory;

    public AdaptiveDeviceMemoryCoordinator(IAppSettingsService settings, ILogger<AdaptiveDeviceMemoryCoordinator> logger)
        : this(settings, logger, GetMemoryPath)
    {
    }

    internal AdaptiveDeviceMemoryCoordinator(IAppSettingsService settings, ILogger<AdaptiveDeviceMemoryCoordinator> logger, Func<string> memoryPath)
        => (_settings, _logger, _memoryPath) = (settings, logger, memoryPath);

    internal static string GetMemoryPath()
        => Path.Combine(Microsoft.Windows.Storage.ApplicationData.GetDefault().LocalCacheFolder.Path, "AdaptiveDeviceCap", "memory.json");

    internal void ResetActualDecoder(ref (string Codec, bool Hardware)? actualDecoder)
    {
        lock (_sync) actualDecoder = null;
    }

    internal void ObserveDecoder(string codec, bool hardware, ref (string Codec, bool Hardware)? actualDecoder)
    {
        lock (_sync)
        {
            var memory = ReadMemory();
            actualDecoder = (codec, hardware);
            if (memory.ObserveDecoder(codec, hardware)) SaveMemory();
        }
    }

    internal AdaptiveQualityDeviceCap ReadCap(ref (string Codec, bool Hardware)? actualDecoder, double maximumPixelRate, double speed)
    {
        lock (_sync)
        {
            var memory = ReadMemory();
            var software = _settings.ReadLocalSetting(SettingNames.PreferDecode, PreferDecodeType.Auto) == PreferDecodeType.Software;
            var decoder = actualDecoder;
            double Read(string codec)
            {
                var hardware = decoder is { } actual && actual.Codec == codec
                    ? actual.Hardware : software ? false : memory.LastDecoder(codec);
                return hardware is { } hw ? memory.Read(codec, hw, DateTimeOffset.UtcNow, LogMemory) * 0.9 : 0;
            }

            return new(maximumPixelRate, speed, AvcMaximum: Read("avc"), HevcMaximum: Read("hevc"), Av1Maximum: Read("av1"));
        }
    }

    internal void ObserveSample(TimeSpan now, string codec, bool hardware, double rate, Guid playback, double speed,
        bool valid, bool overloaded, bool automatic, AdaptiveDeviceStability stability)
    {
        lock (_sync)
        {
            var memory = ReadMemory();
            if (overloaded && automatic)
            {
                memory.Overloaded(codec, hardware, rate, playback, DateTimeOffset.UtcNow, LogMemory);
                SaveMemory();
            }

            var remembered = memory.Read(codec, hardware, DateTimeOffset.UtcNow, LogMemory);
            if (stability.OnSample(now, codec, hardware, rate * speed, remembered, valid, overloaded, speed)
                && memory.Clear(codec, hardware, LogMemory)) SaveMemory();
        }
    }

    private AdaptiveDeviceMemory ReadMemory()
    {
        var migrate = false;
        _memory ??= LoadMemory(out migrate);
        var changed = _memory.SyncSettings((int)_settings.ReadLocalSetting(SettingNames.PreferDecode, PreferDecodeType.Auto),
            (int)_settings.ReadMpvBuiltInProfile(), LogMemory);
        changed |= _memory.Expire(DateTimeOffset.UtcNow, LogMemory);
        if (changed || migrate) SaveMemory();
        return _memory;
    }

    private AdaptiveDeviceMemory LoadMemory(out bool migrate)
    {
        migrate = false;
        try
        {
            var json = File.ReadAllText(_memoryPath());
            RemoveLegacyMemory();
            return AdaptiveDeviceMemory.Parse(json);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            var legacy = _settings.ReadLocalSetting(SettingNames.AdaptiveDeviceCapMemory, "");
            migrate = !string.IsNullOrEmpty(legacy);
            return AdaptiveDeviceMemory.Parse(legacy);
        }
        catch (Exception ex) when (ManagedTemporaryCache.IsAccessFailure(ex))
        {
            return AdaptiveDeviceMemory.Parse(_settings.ReadLocalSetting(SettingNames.AdaptiveDeviceCapMemory, ""));
        }
    }

    private void SaveMemory()
    {
        try
        {
            var path = _memoryPath();
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temporaryPath = path + ".tmp";
            File.WriteAllText(temporaryPath, _memory!.Serialize());
            File.Move(temporaryPath, path, overwrite: true);
            RemoveLegacyMemory();
        }
        catch (Exception ex) when (ManagedTemporaryCache.IsAccessFailure(ex))
        {
            // Keep the in-process evidence and leave the legacy value intact if migration could not complete.
        }
    }

    private void RemoveLegacyMemory()
    {
        try
        {
            if (_settings.IsSettingKeyExist(SettingNames.AdaptiveDeviceCapMemory))
                _settings.DeleteLocalSetting(SettingNames.AdaptiveDeviceCapMemory);
        }
        catch (Exception ex) when (ManagedTemporaryCache.IsAccessFailure(ex))
        {
            // The cache is already durable. A future load will retry removing the legacy value.
        }
    }

    private void LogMemory(AdaptiveDeviceMemoryEvent item)
        => AdaptiveQualityDiagnostics.LogDeviceMemory(_logger, item);
}
