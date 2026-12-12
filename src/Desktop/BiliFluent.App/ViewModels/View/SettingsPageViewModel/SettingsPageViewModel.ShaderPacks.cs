// Copyright (c) BiliFluent. All rights reserved.

using BiliCopilot.UI.Features.Playback;
using Microsoft.Extensions.Logging;

namespace BiliCopilot.UI.ViewModels.View;

public sealed partial class SettingsPageViewModel
{
    internal sealed class ShaderPackActivity
    {
        internal CancellationTokenSource? Cancellation { get; set; }
        internal bool Removing { get; set; }
        internal double Percent { get; set; }
        internal bool Failed { get; set; }
    }

    private readonly Dictionary<string, ShaderPackActivity> _shaderPackActivities = new(StringComparer.Ordinal);

    internal event Action<string>? ShaderPackActivityChanged;

    internal ShaderPackActivity? GetShaderPackActivity(string packId)
        => _shaderPackActivities.GetValueOrDefault(packId);

    internal async Task ChangeShaderPackAsync(string packId, bool remove)
    {
        if (_shaderPackActivities.GetValueOrDefault(packId) is { } current &&
            (current.Cancellation is not null || current.Removing))
            return;

        using var cancellation = remove ? null : new CancellationTokenSource();
        var activity = new ShaderPackActivity { Cancellation = cancellation, Removing = remove };
        _shaderPackActivities[packId] = activity;
        ShaderPackActivityChanged?.Invoke(packId);
        try
        {
            if (cancellation is null)
            {
                await ShaderPackService.Shared.DeletePackAsync(packId);
            }
            else
            {
                var progress = new Progress<ShaderPackProgress>(value =>
                {
                    if (activity.Cancellation != cancellation || cancellation.IsCancellationRequested) return;
                    // Leave completion to the final integrity check and atomic install.
                    var percent = Math.Min(value.BytesReceived * 100d / value.TotalBytes, 99);
                    if (percent <= activity.Percent) return;
                    activity.Percent = percent;
                    ShaderPackActivityChanged?.Invoke(packId);
                });
                await ShaderPackService.Shared.DownloadPackAsync(packId, progress, cancellation.Token);
            }
        }
        catch (OperationCanceledException) when (cancellation?.IsCancellationRequested == true) { }
        catch (Exception ex)
        {
            activity.Failed = true;
            logger.LogWarning("Shader pack operation failed: {PackId}, remove={Remove}, {ErrorType}.", packId, remove, ex.GetType().Name);
        }
        finally
        {
            activity.Cancellation = null;
            activity.Removing = false;
            ShaderPackActivityChanged?.Invoke(packId);
        }
    }

    internal void CancelShaderPackDownload(string packId)
    {
        if (GetShaderPackActivity(packId)?.Cancellation is { IsCancellationRequested: false } cancellation)
        {
            cancellation.Cancel();
            ShaderPackActivityChanged?.Invoke(packId);
        }
    }
}
