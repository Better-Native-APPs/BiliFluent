// Copyright (c) BiliFluent. All rights reserved.

using BiliCopilot.UI.Features.Playback;
using BiliCopilot.UI.Models.Constants;
using BiliCopilot.UI.Toolkits;
using Microsoft.Extensions.Logging;
using Richasy.MpvKernel;
using Richasy.MpvKernel.Core;
using Richasy.MpvKernel.Core.Enums;

namespace BiliCopilot.UI.ViewModels.Core;

public sealed partial class PlayerViewModel
{
    private static readonly string[] VsrOptions = ["gpu-api", "gpu-context", "hwdec", "d3d11-adapter"];
    private MpvClient? _renderingClient;
    private string? _shaderBaseline;
    private string?[]? _vsrBaseline;
    private VsrScale _appliedVsr;

    // Called during media admission, after the usual mpv configuration and before loading the stream.
    private async Task ApplyPlaybackRenderingAsync(MpvClient client)
    {
        if (!ReferenceEquals(client, _renderingClient))
        {
            _renderingClient = client;
            _shaderBaseline = null;
            _vsrBaseline = null;
            _appliedVsr = VsrScale.None;
        }

        var settings = PlaybackRenderingPreferences.Read(appSettings);
        var shaders = GetCombinedShaders(settings);
        try
        {
            if (shaders.Length > 0)
            {
                _shaderBaseline ??= await Task.Run(() => client.GetPropertyString("options/glsl-shaders") ?? string.Empty);
                await AwaitInitializationStepAsync(() => client.SetShadersAsync(shaders));
            }
            else if (_shaderBaseline is { } baseline)
            {
                await AwaitInitializationStepAsync(() => SetRenderingOptionAsync(client, "glsl-shaders", baseline));
                _shaderBaseline = null;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Could not apply the configured playback shaders.");
        }

        CheckMediaAdmission();
        await ApplyNvidiaVsrAsync(client, HasNvidiaGpu ? settings.NvidiaVsr : VsrScale.None);
    }

    private async Task ApplyNvidiaVsrAsync(MpvClient client, VsrScale scale)
    {
        if (scale == _appliedVsr && (scale != VsrScale.None || _vsrBaseline is null)) return;

        try
        {
            if (scale == VsrScale.None)
            {
                await RestoreVsrOptionsAsync(client);
                return;
            }

            if (_vsrBaseline is null)
            {
                var baseline = await Task.Run(() => VsrOptions.Select(option => client.GetPropertyString("options/" + option)).ToArray());
                CheckMediaAdmission();
                _vsrBaseline = baseline;
            }

            if (_appliedVsr == VsrScale.None)
            {
                if (!PlaybackRenderingPreferences.IsNvidiaAdapter(_vsrBaseline[^1]))
                {
                    var adapter = AppToolkit.GetGpuNames().First(PlaybackRenderingPreferences.IsNvidiaAdapter);
                    await AwaitInitializationStepAsync(() => client.SetD3D11AdapterAsync(adapter));
                }

                await AwaitInitializationStepAsync(() => client.SetGpuApiAsync(GpuApiType.D3D11));
                await AwaitInitializationStepAsync(() => client.SetGpuContextAsync(GpuContextType.D3D11));
                await AwaitInitializationStepAsync(() => client.SetHardwareDecodeAsync(HardwareDecodeType.D3D11va));
            }

            var factor = scale switch
            {
                VsrScale.x1_5 => 1.5,
                VsrScale.x3_0 => 3.0,
                VsrScale.x4_0 => 4.0,
                _ => 2.0,
            };
            await AwaitInitializationStepAsync(() => client.SetNvidiaVsrAsync(true, factor));
            _appliedVsr = scale;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Could not apply the configured NVIDIA video super resolution.");
            CheckMediaAdmission();
            if (_vsrBaseline is not null && scale != VsrScale.None)
            {
                try { await RestoreVsrOptionsAsync(client); }
                catch (Exception restoreError) when (restoreError is not OperationCanceledException)
                {
                    logger.LogWarning(restoreError, "Could not restore the mpv configuration after NVIDIA VSR failed.");
                }
            }
        }
    }

    private async Task RestoreVsrOptionsAsync(MpvClient client)
    {
        if (_vsrBaseline is not { } baseline) return;
        await AwaitInitializationStepAsync(() => client.SetNvidiaVsrAsync(false));
        _appliedVsr = VsrScale.None;
        for (var i = 0; i < VsrOptions.Length; i++)
        {
            var option = VsrOptions[i];
            if (baseline[i] is { } value)
                await AwaitInitializationStepAsync(() => SetRenderingOptionAsync(client, option, value));
            else if (option == "d3d11-adapter")
                await AwaitInitializationStepAsync(() => SetRenderingOptionAsync(client, option, string.Empty));
        }

        _vsrBaseline = null;
    }

    private static Task SetRenderingOptionAsync(MpvClient client, string option, string value)
        => Task.Run(() =>
        {
            var result = client.SetOptionString(option, value);
            if (result != MpvError.Success)
                throw new InvalidOperationException($"mpv rejected the {option} option ({result}).");
        });
}
