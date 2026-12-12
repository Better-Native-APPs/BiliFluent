// Copyright (c) BiliFluent. All rights reserved.

using BiliCopilot.UI.Features.Playback;
using BiliCopilot.UI.Models.Constants;
using Microsoft.Extensions.Logging;
using Richasy.MpvKernel;
using Richasy.MpvKernel.Core;
using Richasy.MpvKernel.Core.Enums;

namespace BiliCopilot.UI.ViewModels.Core;

public sealed partial class PlayerViewModel
{
    private static readonly string[] VsrOptions = ["gpu-api", "gpu-context", "hwdec", "d3d11-adapter"];
    private MpvClient? _renderingClient;
    private MpvClient? _shaderHeightClient;
    private bool _observesShaderHeight;
    private bool _isLowPowerShaderGpu;
    private HardwareVsrVendor _hardwareVsrVendor;
    private string? _hardwareVsrAdapterName;
    private ShaderPolicyInput _shaderInput;
    private ShaderPolicyInput? _lastShaderDecision;
    private ShaderSelection _appliedShaders;
    private string[] _appliedShaderPaths = [];
    private string[]? _shaderBaseline;
    private string?[]? _vsrBaseline;
    private VsrScale _appliedVsr;

    // Called during media admission, after the usual mpv configuration and before loading the stream.
    private async Task ApplyPlaybackRenderingAsync(MpvClient client)
    {
        DetachShaderHeightWatcher();
        if (!ReferenceEquals(client, _renderingClient))
        {
            _renderingClient = client;
            _observesShaderHeight = false;
            _appliedShaders = default;
            _appliedShaderPaths = [];
            _shaderBaseline = null;
            _vsrBaseline = null;
            _appliedVsr = VsrScale.None;
        }

        var settings = PlaybackRenderingPreferences.Read(appSettings);
        // MediaSnapshot identifies PGC but doesn't carry a reliable partition for regular uploads.
        _shaderInput = new(settings.Mode, settings.Scope, settings.MaxSourceHeight, IsLiveMedia,
            _snapshot?.Type == BiliMediaType.Pgc, IsAnimePartition: false, VideoHeight: 0,
            _isLowPowerShaderGpu, _hardwareVsrVendor, settings.CustomSelection, settings.HardwareVsr);
        _lastShaderDecision = null;
        var policy = ShaderEnhancementPolicy.Resolve(_shaderInput);
        await ApplyShaderDecisionAsync(client, _shaderInput, policy);
        CheckMediaAdmission();
        await ApplyHardwareVsrAsync(client, policy.HardwareVsr);

        if (settings.Mode == ShaderEnhancementMode.Off || (settings.Mode == ShaderEnhancementMode.Auto && IsLiveMedia))
            return;

        _shaderHeightClient = client;
        client.ReachFileLoaded += OnShaderSourceHeightChanged;
        client.SourceVideoHeightChanged += OnShaderSourceHeightChanged;
        if (!_observesShaderHeight)
        {
            try
            {
                await client.ObserveSourceVideoHeightAsync();
                _observesShaderHeight = true;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Could not watch for changes to the decoded video height.");
            }
        }
    }

    private void DetachShaderHeightWatcher()
    {
        if (_shaderHeightClient is not { } client) return;
        client.ReachFileLoaded -= OnShaderSourceHeightChanged;
        client.SourceVideoHeightChanged -= OnShaderSourceHeightChanged;
        _shaderHeightClient = null;
    }

    private void OnShaderSourceHeightChanged(object? sender, EventArgs e)
    {
        if (sender is not MpvClient client) return;
        var generation = CurrentGeneration;
        queue.TryEnqueue(() =>
        {
            if (ReferenceEquals(client, _shaderHeightClient) && IsCurrentPlayback(generation))
                _ = OwnWork(RefreshShaderSourceHeightAsync(client, generation, CurrentPlaybackToken));
        });
    }

    private async Task RefreshShaderSourceHeightAsync(MpvClient client, long generation, CancellationToken token)
    {
        try
        {
            await _initializationGate.WaitAsync(token);
            try
            {
                bool IsCurrent() => ReferenceEquals(client, _shaderHeightClient) && IsCurrentPlayback(generation);
                if (!IsCurrent()) return;
                // Read the latest height, not a queued value that may belong to a superseded file or track.
                var height = await Task.Run(client.GetSourceVideoHeight, token);
                if (!IsCurrent()) return;
                var input = _shaderInput with { VideoHeight = height };
                if (input != _lastShaderDecision)
                    await ApplyShaderDecisionAsync(client, input, ShaderEnhancementPolicy.Resolve(input));
            }
            finally { _initializationGate.Release(); }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    private async Task ApplyShaderDecisionAsync(MpvClient client, ShaderPolicyInput input, ShaderPolicyResult policy)
    {
        var reason = policy.Reason;
        try
        {
            var shaders = policy.Shaders == default ? [] : ShaderPackService.Shared.ResolveSelection(policy.Shaders);
            if (shaders.Length > 0 && !shaders.SequenceEqual(_appliedShaderPaths))
            {
                _shaderBaseline ??= await client.GetShadersAsync();
                await client.SetShadersAsync(shaders);
                _appliedShaders = policy.Shaders;
                _appliedShaderPaths = shaders;
            }
            else if (shaders.Length == 0 && _shaderBaseline is { } baseline)
            {
                await client.SetShadersAsync(baseline);
                _shaderBaseline = null;
                _appliedShaders = default;
                _appliedShaderPaths = [];
            }

            if (policy.Shaders != default && shaders.Length == 0)
                reason = "shader-files-unavailable";
            _lastShaderDecision = input;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            reason = "mpv-error";
            logger.LogWarning(ex, "Could not apply the configured playback shaders.");
        }

        if (logger.IsEnabled(LogLevel.Information))
        {
            logger.LogInformation(
                "Playback | shader-policy mode={Mode} scope={Scope} max-h={MaxHeight} video-h={VideoHeight} anime={Anime} low-gpu={LowGpu} applied=\"{Applied}\" reason={Reason}",
                input.Mode, input.Scope, (int)input.MaxSourceHeight, input.VideoHeight, input.IsAnime, input.IsLowPowerGpu,
                SummarizeShaders(_appliedShaders), reason);
        }
    }

    private static string SummarizeShaders(ShaderSelection shaders)
    {
        if (shaders == default) return "none";
        var names = new List<string>(7);
        if (shaders.Anime4K != Anime4KMode.None) names.Add($"Anime4K {shaders.Anime4K}");
        if (shaders.ArtCNN != ArtCNNMode.None) names.Add($"ArtCNN {shaders.ArtCNN}");
        if (shaders.Nnedi3 != Nnedi3Mode.None) names.Add($"NNEDI3 {shaders.Nnedi3}");
        if (shaders.Ravu != RavuMode.None) names.Add($"RAVU {shaders.Ravu}");
        if (shaders.CuNNy != CuNNyMode.None) names.Add($"CuNNy {shaders.CuNNy}");
        if (shaders.AdaptiveSharpen) names.Add("Adaptive Sharpen");
        if (shaders.CustomShaderFile is not null) names.Add("Custom shader");
        return string.Join(", ", names);
    }

    private async Task ApplyHardwareVsrAsync(MpvClient client, VsrScale scale)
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
                var currentAdapter = _vsrBaseline[^1] ?? string.Empty;
                var selectedAdapter = _hardwareVsrAdapterName ?? string.Empty;
                if (!string.Equals(currentAdapter, selectedAdapter, StringComparison.OrdinalIgnoreCase))
                    await AwaitInitializationStepAsync(() => SetRenderingOptionAsync(client, "d3d11-adapter", selectedAdapter));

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
            await AwaitInitializationStepAsync(() => client.SetHardwareVsrAsync(HardwareVsrPolicy.GetScalingMode(_hardwareVsrVendor), factor));
            _appliedVsr = scale;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Could not apply {Vendor} video super resolution.", _hardwareVsrVendor);
            CheckMediaAdmission();
            if (_vsrBaseline is not null && scale != VsrScale.None)
            {
                try { await RestoreVsrOptionsAsync(client); }
                catch (Exception restoreError) when (restoreError is not OperationCanceledException)
                {
                    logger.LogWarning(restoreError, "Could not restore the mpv configuration after hardware VSR failed.");
                }
            }
        }
    }

    private async Task RestoreVsrOptionsAsync(MpvClient client)
    {
        if (_vsrBaseline is not { } baseline) return;
        await AwaitInitializationStepAsync(() => client.SetHardwareVsrAsync(null));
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
