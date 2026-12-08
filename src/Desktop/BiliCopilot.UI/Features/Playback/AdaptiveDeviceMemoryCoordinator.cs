// Copyright (c) BiliFluent. All rights reserved.

using BiliCopilot.UI.Models.Constants;
using BiliCopilot.UI.Platform.Settings;
using BiliCopilot.UI.Resolvers;
using Microsoft.Extensions.Logging;

namespace BiliCopilot.UI.Features.Playback;

/// <summary>
/// Coordinates shared adaptive device memory across player instances.
/// </summary>
public sealed class AdaptiveDeviceMemoryCoordinator(IAppSettingsService settings, ILogger<AdaptiveDeviceMemoryCoordinator> logger)
{
    private readonly object _sync = new();
    private AdaptiveDeviceMemory? _memory;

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
            var software = settings.ReadLocalSetting(SettingNames.PreferDecode, PreferDecodeType.Auto) == PreferDecodeType.Software;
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
        _memory ??= AdaptiveDeviceMemory.Parse(settings.ReadLocalSetting(SettingNames.AdaptiveDeviceCapMemory, ""));
        var changed = _memory.SyncSettings((int)settings.ReadLocalSetting(SettingNames.PreferDecode, PreferDecodeType.Auto),
            (int)settings.ReadMpvBuiltInProfile(), LogMemory);
        changed |= _memory.Expire(DateTimeOffset.UtcNow, LogMemory);
        if (changed) SaveMemory();
        return _memory;
    }

    private void SaveMemory()
        => settings.WriteLocalSetting(SettingNames.AdaptiveDeviceCapMemory, _memory!.Serialize());

    private void LogMemory(AdaptiveDeviceMemoryEvent item)
        => AdaptiveQualityDiagnostics.LogDeviceMemory(logger, item);
}
