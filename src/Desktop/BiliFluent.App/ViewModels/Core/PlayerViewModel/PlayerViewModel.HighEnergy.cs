// Copyright (c) BiliFluent. All rights reserved.

using BiliCopilot.UI.Models.Constants;
using BiliCopilot.UI.ViewModels.View;
using CommunityToolkit.Mvvm.ComponentModel;
using Richasy.BiliKernel.Bili.Media;
using Richasy.BiliKernel.Models.Media;

namespace BiliCopilot.UI.ViewModels.Core;

public sealed partial class PlayerViewModel
{
    private const int HighEnergyCacheCapacity = 32;
    private static readonly Lock HighEnergyCacheLock = new();
    private static readonly LinkedList<(long Cid, VideoHighEnergyCurve Curve)> HighEnergyCache = [];
    private (string Aid, long Cid, long Version)? _highEnergyMedia;
    private bool _highEnergyRequested;

    /// <summary>The seek activity for the current video part, if available.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasHighEnergyCurve))]
    public partial VideoHighEnergyCurve? HighEnergyCurve { get; private set; }

    /// <summary>Whether the current video has seek activity data.</summary>
    public bool HasHighEnergyCurve => HighEnergyCurve is not null;

    /// <summary>Whether to display high-energy curves on the seek bar.</summary>
    [ObservableProperty]
    public partial bool IsHighEnergyBarVisible { get; set; } = true;

    private void ResetHighEnergy()
    {
        _highEnergyMedia = null;
        _highEnergyRequested = false;
        HighEnergyCurve = null;
        IsHighEnergyBarVisible = appSettings.ReadLocalSetting(SettingNames.IsHighEnergyBarVisible, true);
    }

    private void InitializeVideoHighEnergy()
    {
        if (!CanSeek || !IsCurrentPlayback(_mediaVersion) || _snapshot.Type != BiliMediaType.Video
            || Connector is not VideoConnectorViewModel { _view: { } view, _part: { } part }
            || !long.TryParse(part.Identifier.Id, out var cid) || cid <= 0)
        {
            return;
        }

        _highEnergyMedia = (view.Information.Identifier.Id, cid, _mediaVersion);
        RequestVideoHighEnergy();
    }

    partial void OnIsHighEnergyBarVisibleChanged(bool value)
    {
        const SettingNames setting = SettingNames.IsHighEnergyBarVisible;
        if (appSettings.ReadLocalSetting(setting, true) != value)
        {
            // The initialized settings page already persists and broadcasts its changes. Before it
            // has opened (or if its value is already current), the transport owns that work.
            this.Get<SettingsPageViewModel>().IsHighEnergyBarVisible = value;
            if (appSettings.ReadLocalSetting(setting, true) != value)
            {
                appSettings.WriteLocalSetting(setting, value);
                var app = this.Get<AppViewModel>();
                foreach (var player in app.Players) player.IsHighEnergyBarVisible = value;
                if (app.EmbeddedPlayer is { } embedded) embedded.IsHighEnergyBarVisible = value;
            }
        }

        if (value) RequestVideoHighEnergy();
    }

    private void RequestVideoHighEnergy()
    {
        if (!IsHighEnergyBarVisible || _highEnergyRequested || !CanSeek || _snapshot.Type != BiliMediaType.Video
            || _highEnergyMedia is not { } media || !IsCurrentPlayback(media.Version))
        {
            return;
        }

        _highEnergyRequested = true;
        if (ReadHighEnergyCache(media.Cid) is { } cached)
        {
            HighEnergyCurve = cached;
            return;
        }

        _ = OwnWork(LoadVideoHighEnergyAsync(media.Aid, media.Cid, media.Version, _activeMediaToken));
    }

    private async Task LoadVideoHighEnergyAsync(string aid, long cid, long version, CancellationToken cancellationToken)
    {
        var curve = await this.Get<IPlayerService>().GetVideoHighEnergyCurveAsync(aid, cid, cancellationToken);
        if (curve is null || cancellationToken.IsCancellationRequested || !IsCurrentPlayback(version)
            || !CanSeek || _snapshot.Type != BiliMediaType.Video || _highEnergyMedia?.Cid != cid)
        {
            return;
        }

        lock (HighEnergyCacheLock)
        {
            if (FindHighEnergyCacheEntry(cid) is { } existing) HighEnergyCache.Remove(existing);
            HighEnergyCache.AddFirst((cid, curve));
            if (HighEnergyCache.Count > HighEnergyCacheCapacity) HighEnergyCache.RemoveLast();
        }

        HighEnergyCurve = curve;
    }

    private static VideoHighEnergyCurve? ReadHighEnergyCache(long cid)
    {
        lock (HighEnergyCacheLock)
        {
            if (FindHighEnergyCacheEntry(cid) is not { } entry) return null;
            HighEnergyCache.Remove(entry);
            HighEnergyCache.AddFirst(entry);
            return entry.Value.Curve;
        }
    }

    private static LinkedListNode<(long Cid, VideoHighEnergyCurve Curve)>? FindHighEnergyCacheEntry(long cid)
    {
        for (var entry = HighEnergyCache.First; entry is not null; entry = entry.Next)
        {
            if (entry.Value.Cid == cid) return entry;
        }

        return null;
    }
}
