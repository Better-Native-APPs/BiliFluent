// Copyright (c) Richasy. All rights reserved.
// Licensed under the MIT License.
// Modified for BiliFluent: native calls go through HanumanInstitute.LibMpv, results use MpvResult.

namespace Richasy.MpvKernel.Core;

public sealed partial class MpvClient
{
    /// <summary>Controls whether active playback prevents the display from sleeping.</summary>
    public Task<MpvResult> SetStopScreensaverAsync(bool enabled)
        => Task.Run(() =>
        {
            using var work = _callbackWork.TryEnter();
            var error = !work.IsActive || IsDisposed ? MpvError.Uninitialized
                : _handle.SetPropertyString("stop-screensaver", enabled ? "yes" : "no");
            return WrapAsResult(error, "Mpv | set stop-screensaver failed");
        });

    /// <summary>
    /// 设置视频输出类型.
    /// </summary>
    /// <param name="type">类型.</param>
    /// <returns><see cref="Task"/>.</returns>
    /// <exception cref="NotImplementedException">使用了未受支持的视频输出类型.</exception>
    public async Task SetVideoOutputAsync(VideoOutputType type)
    {
        var errorCode = MpvError.Success;
        var output = type switch
        {
            VideoOutputType.Null => "null",
            VideoOutputType.Gpu => "gpu",
            VideoOutputType.GpuNext => "gpu-next",
            VideoOutputType.Direct3D => "direct3d",
            VideoOutputType.SDL => "sdl",
            _ => throw new NotImplementedException(),
        };
        await Task.Run(() => errorCode = _handle.SetOptionString("vo", output));
        ThrowIfFailed(errorCode, "Mpv | set video output failed");
    }

    /// <summary>
    /// 设置 GPU API.
    /// </summary>
    /// <param name="type">API 类型.</param>
    /// <returns><see cref="Task"/>.</returns>
    /// <exception cref="NotImplementedException"></exception>
    public async Task SetGpuApiAsync(GpuApiType type)
    {
        var errorCode = MpvError.Success;
        var api = type switch
        {
            GpuApiType.Auto => "auto",
            GpuApiType.OpenGL => "opengl",
            GpuApiType.Vulkan => "vulkan",
            GpuApiType.D3D11 => "d3d11",
            _ => throw new NotImplementedException(),
        };
        await Task.Run(() => errorCode = _handle.SetOptionString("gpu-api", api));
        ThrowIfFailed(errorCode, "Mpv | set gpu-api failed");
    }

    /// <summary>
    /// 设置 GPU 后端类型.
    /// </summary>
    /// <param name="type">类型.</param>
    /// <returns><see cref="Task"/>.</returns>
    /// <exception cref="NotImplementedException"></exception>
    public async Task SetGpuContextAsync(GpuContextType type)
    {
        var errorCode = MpvError.Success;
        var context = type switch
        {
            GpuContextType.Auto => "auto",
            GpuContextType.Windows => "win",
            GpuContextType.WindowsVulkan => "winvk",
            GpuContextType.Angle => "angle",
            GpuContextType.DxInterop => "dxinterop",
            GpuContextType.D3D11 => "d3d11",
            _ => throw new NotImplementedException(),
        };
        await Task.Run(() => errorCode = _handle.SetOptionString("gpu-context", context));
        ThrowIfFailed(errorCode, "Mpv | set gpu-context failed");
    }

    /// <summary>
    /// 设置 D3D11 渲染适配器（<c>--d3d11-adapter</c>）.
    /// 当 <paramref name="adapterName"/> 为 <see langword="null"/>、空白或 <c>Auto</c>（忽略大小写）时不传入，保持 mpv 默认自动选择.
    /// </summary>
    /// <param name="adapterName">DXGI 适配器描述名.</param>
    /// <returns><see cref="Task"/>.</returns>
    public async Task SetD3D11AdapterAsync(string? adapterName)
    {
        var normalized = NormalizeGpuDeviceOption(adapterName);
        if (normalized is null)
        {
            return;
        }

        var errorCode = MpvError.Success;
        await Task.Run(() => errorCode = _handle.SetOptionString("d3d11-adapter", normalized));
        ThrowIfFailed(errorCode, "Mpv | set d3d11-adapter failed");
    }

    /// <summary>
    /// 设置 Vulkan 渲染设备（<c>--vulkan-device</c>）.
    /// 当 <paramref name="deviceName"/> 为 <see langword="null"/>、空白或 <c>Auto</c>（忽略大小写）时不传入，保持 mpv 默认自动选择.
    /// </summary>
    /// <param name="deviceName">Vulkan 设备名或 UUID.</param>
    /// <returns><see cref="Task"/>.</returns>
    public async Task SetVulkanDeviceAsync(string? deviceName)
    {
        var normalized = NormalizeGpuDeviceOption(deviceName);
        if (normalized is null)
        {
            return;
        }

        var errorCode = MpvError.Success;
        await Task.Run(() => errorCode = _handle.SetOptionString("vulkan-device", normalized));
        ThrowIfFailed(errorCode, "Mpv | set vulkan-device failed");
    }

    /// <summary>
    /// 规范化 GPU 适配器/设备选项；为空、空白或 <c>Auto</c>（忽略大小写）时返回 <see langword="null"/>.
    /// </summary>
    internal static string? NormalizeGpuDeviceOption(string? deviceName)
    {
        if (string.IsNullOrWhiteSpace(deviceName))
        {
            return null;
        }

        var trimmed = deviceName.Trim();
        return string.Equals(trimmed, "Auto", StringComparison.OrdinalIgnoreCase) ? null : trimmed;
    }

    /// <summary>
    /// 设置硬件解码类型.
    /// </summary>
    /// <returns><see cref="Task"/>.</returns>
    /// <exception cref="NotImplementedException"></exception>
    public async Task SetHardwareDecodeAsync(HardwareDecodeType type)
    {
        var errorCode = MpvError.Success;
        var decode = type switch
        {
            HardwareDecodeType.Auto => "auto",
            HardwareDecodeType.None => "no",
            HardwareDecodeType.AutoUnsafe => "auto-unsafe",
            HardwareDecodeType.D3D11va => "d3d11va",
            HardwareDecodeType.D3D11vaCopy => "d3d11va-copy",
            HardwareDecodeType.Nvdec => "nvdec",
            HardwareDecodeType.NvdecCopy => "nvdec-copy",
            HardwareDecodeType.Vulkan => "vulkan",
            HardwareDecodeType.VulkanCopy => "vulkan-copy",
            HardwareDecodeType.Dxva2 => "dxva2",
            HardwareDecodeType.Dxva2Copy => "dxva2-copy",
            HardwareDecodeType.D3D12va => "d3d12va",
            HardwareDecodeType.D3D12vaCopy => "d3d12va-copy",
            _ => throw new NotImplementedException(),
        };
        await Task.Run(() => errorCode = _handle.SetOptionString("hwdec", decode));
        ThrowIfFailed(errorCode, "Mpv | set hwdec failed");
    }

    /// <summary>
    /// 配置 gpu-next 的自动 HDR 输出，按显示器能力协商色彩空间并映射 SDR 输出.
    /// </summary>
    /// <param name="useD3D11">是否同时配置 D3D11 的输出格式和色彩空间.</param>
    /// <returns><see cref="Task"/>.</returns>
    public Task ConfigureHdrOutputAsync(bool useD3D11 = true)
        => Task.Run(() =>
        {
            // mpv 0.42: target mode follows the display, strict mode respects the negotiated swapchain.
            // Do not force PQ/scRGB on SDR displays or when Windows HDR is disabled.
            SetOption("target-colorspace-hint", "auto");
            SetOption("target-colorspace-hint-mode", "target");
            SetOption("target-colorspace-hint-strict", "yes");
            if (useD3D11)
            {
                SetOption("d3d11-output-format", "auto");
                SetOption("d3d11-output-csp", "auto");
            }

            void SetOption(string name, string value)
                => ThrowIfFailed(_handle.SetOptionString(name, value), $"Mpv | configure HDR option {name} failed");
        });

    /// <summary>
    /// 设置是否验证TLS证书.
    /// </summary>
    /// <param name="enabled">是否验证</param>
    /// <returns><see cref="Task"/>.</returns>
    public async Task SetTlsVerifyAsync(bool enabled)
    {
        var errorCode = MpvError.Success;
        await Task.Run(() => errorCode = _handle.SetOptionString("tls-verify", enabled ? "yes" : "no"));
        ThrowIfFailed(errorCode, "Mpv | set tls-verify failed");
    }

    /// <summary>
    /// 设置自动创建播放列表的行为.
    /// </summary>
    /// <param name="kind">行为模式.</param>
    /// <returns><see cref="Task"/>.</returns>
    public async Task SetAutoCreatePlaylistAsync(AutoCreatePlaylistKind kind)
    {
        var errorCode = MpvError.Success;
        await Task.Run(() => errorCode = _handle.SetOptionString("autocreate-playlist", kind.ToString().ToLowerInvariant()));
        ThrowIfFailed(errorCode, "Mpv | set autocreate-playlist failed");
    }

    /// <summary>
    /// 设置 demuxer 最大字节数（视作缓冲容量）.
    /// </summary>
    /// <param name="byteSize">接受 KiB, MiB, GiB 作为单位后缀.</param>
    /// <returns><see cref="Task"/>.</returns>
    public async Task SetDemuxerMaxBytesAsync(string byteSize)
    {
        var errorCode = MpvError.Success;
        await Task.Run(() => errorCode = _handle.SetOptionString("demuxer-max-bytes", byteSize));
        ThrowIfFailed(errorCode, "Mpv | set demuxer-max-bytes failed");
    }

    /// <summary>
    /// 设置 demuxer 后退最大字节数（视作后退缓冲容量）.
    /// </summary>
    /// <param name="byteSize">接受 KiB, MiB, GiB 作为单位后缀.</param>
    /// <returns><see cref="Task"/>.</returns>
    public async Task SetDemuxerMaxBackBytesAsync(string byteSize)
    {
        var errorCode = MpvError.Success;
        await Task.Run(() => errorCode = _handle.SetOptionString("demuxer-max-back-bytes", byteSize));
        ThrowIfFailed(errorCode, "Mpv | set demuxer-max-back-bytes failed");
    }

    /// <summary>
    /// 设置 demuxer 读取头部的秒数（视作缓冲秒数）.
    /// </summary>
    /// <param name="seconds">秒数</param>
    /// <returns><see cref="Task"/>.</returns>
    public async Task SetDemuxerReadheadSecondsAsync(int seconds)
    {
        if (seconds < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(seconds), "Seconds must be greater than 0.");
        }

        var errorCode = MpvError.Success;
        await Task.Run(() => errorCode = _handle.SetOption("demuxer-readahead-secs", (long)seconds));
        ThrowIfFailed(errorCode, "Mpv | set demuxer-readahead-secs failed");
    }

    /// <summary>
    /// Pauses playback when the cache runs dry and resumes once <paramref name="waitSeconds"/> of
    /// media are buffered again (cache-pause, cache-pause-wait). Starting and seeking stay immediate,
    /// because cache-pause-initial is left alone.
    /// </summary>
    /// <param name="waitSeconds">Seconds of media to buffer before playback resumes.</param>
    /// <returns><see cref="Task"/>.</returns>
    public async Task SetCachePauseWaitAsync(double waitSeconds)
    {
        if (!double.IsFinite(waitSeconds) || waitSeconds < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(waitSeconds), "Seconds must not be negative.");
        }

        var errorCode = MpvError.Success;
        await Task.Run(() => errorCode = _handle.SetOptionString("cache-pause", "yes"));
        ThrowIfFailed(errorCode, "Mpv | set cache-pause failed");
        var wait = waitSeconds.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        await Task.Run(() => errorCode = _handle.SetOptionString("cache-pause-wait", wait));
        ThrowIfFailed(errorCode, "Mpv | set cache-pause-wait failed");
    }

    /// <summary>
    /// 设置内置配置文件.
    /// </summary>
    public async Task SetBuiltInProfileAsync(string? profileName)
    {
        var errorCode = MpvError.Success;
        if (string.IsNullOrEmpty(profileName))
        {
            await Task.Run(() => errorCode = _handle.SetOptionString("profile", "high-quality"));
        }
        else
        {
            await Task.Run(() => errorCode = _handle.SetOptionString("profile", profileName));
        }

        ThrowIfFailed(errorCode, "Mpv | set built-in profile failed");
    }

    /// <summary>
    /// 切换统计信息覆盖层.
    /// </summary>
    /// <returns><see cref="Task"/>.</returns>
    public async Task ToggleStatsOverlayAsync()
    {
        var errorCode = MpvError.Success;
        await Task.Run(() => errorCode = _handle.CommandString("script-binding stats/display-stats-toggle"));
        ThrowIfFailed(errorCode, "Mpv | toggle stats overlay failed");
    }

    /// <summary>
    /// 发送按键事件到播放器.
    /// </summary>
    /// <param name="key"></param>
    /// <returns></returns>
    public async Task SendKeyPressAsync(string key)
    {
        var errorCode = MpvError.Success;
        await Task.Run(() => errorCode = _handle.CommandString($"keypress {key}"));
        ThrowIfFailed(errorCode, "Mpv | send key press failed");
    }

    /// <summary>
    /// 设置字幕延迟秒数.
    /// </summary>
    public async Task SetSubtitleDelaySecondsAsync(double seconds)
    {
        var errorCode = MpvError.Success;
        await Task.Run(() => errorCode = _handle.SetOption("sub-delay", Math.Round(seconds, 2)));
        ThrowIfFailed(errorCode, "Mpv | Set subtitle delay seconds failed");
    }

    /// <summary>
    /// 设置精确跳转类型.
    /// </summary>
    public async Task SetHrSeekAsync(HrSeekType type)
    {
        var errorCode = MpvError.Success;
        var seekType = type.ToString().ToLowerInvariant();
        await Task.Run(() => errorCode = _handle.SetOptionString("hr-seek", seekType));
        ThrowIfFailed(errorCode, "Mpv | set hr-seek failed");
    }

    /// <summary>
    /// 设置最大音量.
    /// </summary>
    /// <param name="volume"></param>
    /// <returns></returns>
    /// <exception cref="ArgumentOutOfRangeException"></exception>
    public async Task SetMaxVolumeAsync(int volume)
    {
        if (volume is < 100 or > 1000)
        {
            throw new ArgumentOutOfRangeException(nameof(volume), "Volume must be between 100 and 1000.");
        }

        var errorCode = MpvError.Success;
        await Task.Run(() => errorCode = _handle.SetOption("volume-max", (long)volume));
        ThrowIfFailed(errorCode, "Mpv | set max volume failed");
    }

    /// <summary>
    /// 设置音频独占模式.
    /// </summary>
    /// <param name="enabled">是否启用.</param>
    /// <returns><see cref="Task"/>.</returns>
    public async Task SetAudioExclusiveAsync(bool enabled)
    {
        var errorCode = MpvError.Success;
        await Task.Run(() => errorCode = _handle.SetOptionString("audio-exclusive", enabled ? "yes" : "no"));
        ThrowIfFailed(errorCode, "Mpv | set audio-exclusive failed");
    }

    /// <summary>
    /// 设置是否将缓存写入硬盘.
    /// </summary>
    public async Task SetCacheOnDiskAsync(bool enabled)
    {
        var errorCode = MpvError.Success;
        await Task.Run(() => errorCode = _handle.SetOptionString("cache-on-disk", enabled ? "yes" : "no"));
        ThrowIfFailed(errorCode, "Mpv | set cache-on-disk failed");
    }

    /// <summary>
    /// 设置缓存目录.
    /// </summary>
    public async Task SetCacheDirAsync(string directory)
    {
        var errorCode = MpvError.Success;
        await Task.Run(() => errorCode = _handle.SetOptionString("demuxer-cache-dir", directory));
        ThrowIfFailed(errorCode, "Mpv | set demuxer-cache-dir failed");
    }

    /// <summary>
    /// 设置静音.
    /// </summary>
    public async Task SetMuteAsync(bool isMute)
    {
        var errorCode = MpvError.Success;
        await Task.Run(() => errorCode = _handle.SetOptionFormatted("mute", isMute ? "yes" : "no"));
        ThrowIfFailed(errorCode, "Mpv | set mute failed");
    }

    /// <summary>
    /// 设置着色器列表.
    /// </summary>
    /// <param name="shaders"></param>
    /// <returns></returns>
    public async Task SetShadersAsync(string[] shaders)
    {
        // A user-supplied file name may contain the Windows path-list separator.
        var errorCode = await Task.Run(() => _handle.SetPropertyNode("options/glsl-shaders", shaders));
        ThrowIfFailed(errorCode, "Mpv | set shaders failed");
    }

    /// <summary>Gets the configured shader paths in their current order.</summary>
    public Task<string[]> GetShadersAsync() => Task.Run(() =>
        _handle.GetPropertyNode("options/glsl-shaders", out var value) == MpvError.Success && value is List<object?> entries
            ? entries.OfType<string>().ToArray()
            : []);

    /// <summary>
    /// 设置 NVIDIA VSR (Video Super Resolution) 开关.
    /// 需要 GPU 上下文为 d3d11 (--gpu-context=d3d11).
    /// 推荐使用硬解码 (hwdec=d3d11va).
    /// </summary>
    /// <param name="enabled">是否启用 NVIDIA VSR.</param>
    /// <param name="scale">缩放倍数，默认为 2.</param>
    /// <returns><see cref="Task"/>.</returns>
    public Task SetNvidiaVsrAsync(bool enabled, double scale = 2)
        => SetHardwareVsrAsync(enabled ? "nvidia" : null, scale);

    /// <summary>Applies the vendor's D3D11 video scaler, or removes it when <paramref name="scalingMode"/> is null.</summary>
    public async Task SetHardwareVsrAsync(string? scalingMode, double scale = 2)
    {
        if (scalingMode is not (null or "nvidia" or "intel"))
            throw new ArgumentOutOfRangeException(nameof(scalingMode));

        await Task.Run(() =>
        {
            _handle.CommandString("vf remove @NVvsr");
            if (scalingMode is null) return;

            var filter = FormattableString.Invariant($"@NVvsr:d3d11vpp=format=nv12:scale={scale}:scaling-mode={scalingMode}");
            ThrowIfFailed(_handle.CommandString($"vf append {filter}"), "Mpv | enable hardware VSR failed");
        });
    }

}
