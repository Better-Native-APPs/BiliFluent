// Copyright (c) BiliFluent. All rights reserved.

using BiliCopilot.UI.Models.Constants;
using BiliCopilot.UI.Resolvers;
using BiliCopilot.UI.ViewModels.View;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using Richasy.BiliKernel.Models.Media;
using Richasy.MpvKernel.Core;

namespace BiliCopilot.UI.ViewModels.Core;

public sealed partial class PlayerViewModel
{
#pragma warning disable CA2213 // Managed-only gate: settings broadcasts may still reach a closing player; no WaitHandle is created.
    private readonly SemaphoreSlim _volumeNormalizationGate = new(1, 1);
#pragma warning restore CA2213
    private AudioLoudnessInformation? _currentAudioLoudness;
    private VolumeNormalizationPlan? _appliedVolumeNormalizationPlan;
    private MpvClient? _volumeNormalizationClient;

    [ObservableProperty]
    public partial bool IsVolumeNormalizationEnabled { get; set; }

    private void ResetVolumeNormalization()
    {
        _currentAudioLoudness = null;
        _appliedVolumeNormalizationPlan = null;
        IsVolumeNormalizationEnabled = appSettings.ReadLocalSetting(SettingNames.IsVolumeNormalizationEnabled, false);
    }

    partial void OnIsVolumeNormalizationEnabledChanged(bool value)
    {
        const SettingNames setting = SettingNames.IsVolumeNormalizationEnabled;
        if (appSettings.ReadLocalSetting(setting, false) != value)
        {
            this.Get<SettingsPageViewModel>().IsVolumeNormalizationEnabled = value;
            if (appSettings.ReadLocalSetting(setting, false) != value)
            {
                appSettings.WriteLocalSetting(setting, value);
                foreach (var player in AppOwner.Players) player.IsVolumeNormalizationEnabled = value;
                if (AppOwner.EmbeddedPlayer is { } embedded) embedded.IsVolumeNormalizationEnabled = value;
            }
        }

        if (!IsPlaybackClosing) _ = OwnWork(ApplyVolumeNormalizationAsync(CurrentGeneration));
    }

    private Task RefreshVolumeNormalizationAsync()
    {
        _currentAudioLoudness = _sourceResolver switch
        {
            VideoMediaSourceResolver video => video.AudioLoudness,
            PgcMediaSourceResolver pgc => pgc.AudioLoudness,
            _ => null,
        };
        return ApplyVolumeNormalizationAsync(CurrentGeneration);
    }

    private void OnVolumeNormalizationFileLoaded(object? sender, EventArgs e)
    {
        var generation = CurrentGeneration;
        queue.TryEnqueue(() =>
        {
            if (ReferenceEquals(sender, Client) && IsCurrentPlayback(generation))
                _ = OwnWork(RefreshVolumeNormalizationAsync());
        });
    }

    private async Task ApplyVolumeNormalizationAsync(long generation)
    {
        await _volumeNormalizationGate.WaitAsync();
        try
        {
            if (!IsCurrentPlayback(generation) || Client is not { IsDisposed: false } client) return;
            // Read the latest desired state after admission, not the state of an earlier click.
            var plan = VolumeNormalizationPolicy.Build(IsVolumeNormalizationEnabled, _currentAudioLoudness);
            if (ReferenceEquals(client, _volumeNormalizationClient) && plan == _appliedVolumeNormalizationPlan) return;
            var result = await client.SetLabeledAudioFilterAsync(VolumeNormalizationPolicy.FilterLabel, plan.FilterSpec);
            if (!IsCurrentPlayback(generation) || !ReferenceEquals(client, Client)) return;
            if (result.IsFailed)
            {
                logger.LogWarning("Playback | volume-norm apply failed mode={Mode}", plan.Mode);
                return;
            }

            _volumeNormalizationClient = client;
            _appliedVolumeNormalizationPlan = plan;
            if (logger.IsEnabled(LogLevel.Information))
                logger.LogInformation("Playback | volume-norm mode={Mode} gain-db={GainDb} measured-i={MeasuredI}",
                    plan.Mode, plan.GainDb, _currentAudioLoudness?.MeasuredLoudness);
        }
        finally { _volumeNormalizationGate.Release(); }
    }
}
