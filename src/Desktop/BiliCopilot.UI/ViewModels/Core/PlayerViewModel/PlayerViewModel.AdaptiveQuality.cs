// Copyright (c) BiliFluent. All rights reserved.

using BiliCopilot.UI.Models.Constants;
using BiliCopilot.UI.Resolvers;
using BiliCopilot.UI.Toolkits;
using Microsoft.Extensions.Logging;
using Richasy.MpvKernel.Player.Models;

namespace BiliCopilot.UI.ViewModels.Core;

public sealed partial class PlayerViewModel
{
    private AdaptiveQualityPolicy _adaptiveQuality = new(AdaptiveBandwidthHistory.Session);
    private bool? _adaptiveAutomaticIntent;
    private AdaptiveNodeMark? _adaptiveNodeMark;
    private TimeSpan _adaptiveNodeSettleUntil;
    private bool _adaptiveHasLoadedOnce;
    private TimeSpan? _adaptiveEvidenceLogAt;
    private double _adaptiveLoggedEvidence;
    private bool _adaptiveEvidenceNodeChanged;
    private readonly HashSet<long> _adaptiveCommittedIntents = [];
    private AdaptiveReload? _adaptiveReload;
    private Task _adaptiveSwitchWork = Task.CompletedTask;
    private AdaptiveQualityReason _adaptiveSwitchReason;
    private AdaptiveDeviceWindow _adaptiveDeviceWindow = new();
    private AdaptiveDeviceVerdict? _adaptiveDeviceVerdict;
    private volatile bool _adaptiveWindowMinimized;
    private Guid _adaptiveDevicePlayback = Guid.NewGuid();
    private AdaptiveDeviceStability _adaptiveDeviceStability = new();
    private static readonly object AdaptiveDeviceMemorySync = new();
    private static AdaptiveDeviceMemory? _adaptiveDeviceMemory;
    private (string Codec, bool Hardware)? _adaptiveDeviceActualDecoder;

    private void SetAdaptiveWindowMinimized(bool minimized) => _adaptiveWindowMinimized = minimized;

    partial void ResetAdaptiveQuality()
    {
        _adaptiveQuality = new(AdaptiveBandwidthHistory.Session);
        _adaptiveAutomaticIntent = null;
        _adaptiveNodeMark = null;
        _adaptiveNodeSettleUntil = default;
        _adaptiveHasLoadedOnce = false;
        _adaptiveEvidenceLogAt = null;
        _adaptiveLoggedEvidence = 0;
        _adaptiveEvidenceNodeChanged = false;
        _adaptiveCommittedIntents.Clear();
        _adaptiveReload = null;
        _adaptiveSwitchWork = Task.CompletedTask;
        _adaptiveSwitchReason = AdaptiveQualityReason.None;
        _adaptiveDeviceWindow = new();
        _adaptiveDeviceVerdict = null;
        _adaptiveDevicePlayback = Guid.NewGuid();
        _adaptiveDeviceStability = new();
        _adaptiveDeviceActualDecoder = null;
        ResetAdaptiveCaps();
    }

    partial void OnAdaptiveSeek(TimeSpan now)
    {
        _adaptiveQuality.OnDiscontinuity(now);
        _adaptiveDeviceWindow.OnDiscontinuity(now);
        _adaptiveDeviceStability.Reset();
    }

    partial void PrepareAdaptiveSelection(ref OnDemandSelectionRequest request, bool silent)
    {
        if (!CanSelectOnDemandQuality || OnDemandResolver is not IAdaptiveQualityResolver adaptive || Player is not { } player) return;
        var preference = SettingsToolkit.ReadLocalSetting(SettingNames.PreferQuality, PreferQualityType.Auto);
        _adaptiveAutomaticIntent = preference == PreferQualityType.Auto && request.Preferences.VideoQuality is not > 0;
        var relayed = _adaptiveAutomaticIntent.Value && player.WillRelayNextOnDemandLoad();
        _adaptiveQuality.SetAutomatic(_adaptiveAutomaticIntent.Value && relayed);
        if (!relayed || silent || !AdaptiveQualitySelection.IsEnabled(request, preference)) return;

        var audio = AudioSelections.PickQuality(GetResolverAudioSelections(OnDemandResolver).Qualities,
            request.ResolvedAudioQualityId ?? request.Preferences.AudioQualityId, request.Preferences.StandardAudioOnly);
        var candidates = adaptive.GetAdaptiveCandidates();
        var cap = adaptive.AutomaticCapProvider?.Invoke(candidates, player.PlaybackRate, true) ?? default;
        var decision = _adaptiveQuality.SelectStart(NetworkNow, candidates,
            audio?.Segment?.Bandwidth ?? OnDemandResolver.CurrentStreams?.AudioBandwidth ?? 0, player.PlaybackRate, cap);
        if (decision.Action != AdaptiveQualityAction.Start) return;
        request = request with { ResolvedVideoQuality = decision.ToQuality };
        LogAdaptiveDecision(decision with { FromQuality = OnDemandResolver.PlayingSelection?.Format.Quality ?? 0 });
    }

    partial void ObserveAdaptiveQuality(TimeSpan now, NetworkSample raw, PlaybackCacheSample sample, CdnFailoverDecision nodeDecision, double speed)
    {
        if (!CanSelectOnDemandQuality || OnDemandResolver is not IAdaptiveQualityResolver adaptive
            || OnDemandResolver.PlayingSelection is not { } current || OnDemandResolver.CurrentStreams is not { Video: not null } streams
            || Player is not { } player || IsPlaybackClosing) return;

        var preference = SettingsToolkit.ReadLocalSetting(SettingNames.PreferQuality, PreferQualityType.Auto);
        var automatic = preference == PreferQualityType.Auto && (_adaptiveAutomaticIntent ?? current.Preferences.VideoQuality is not > 0);
        _adaptiveQuality.SetAutomatic(automatic && raw.VideoRelay is not null);
        var nodeChanging = (_adaptiveHasLoadedOnce && _failover.IsAwaitingLoad)
            || nodeDecision.Action is CdnFailoverAction.SwitchNode or CdnFailoverAction.RefreshPlayUrl;
        var reloading = IsConnecting || _onDemandReplayNeedsLoad || !_hasLoadedFile || !player.IsPlaybackInitialized;
        var switching = IsSeamlessSwitching || _selectionIntent is not null || !_adaptiveSwitchWork.IsCompleted;
        DeferSponsorCacheAutomaticSelection(raw.Position, speed, ref switching);
        var videoNode = raw.VideoRelay?.Current.Url ?? streams.Video.Url;
        var audioNode = raw.AudioRelay?.Current.Url ?? streams.Audio?.Url;
        var nodeChanged = _adaptiveNodeMark is { } mark && mark.Quality == current.Format.Quality
            && (mark.VideoNode != videoNode || mark.AudioNode != audioNode);
        var videoNodeChanged = _adaptiveNodeMark is { } videoMark && videoMark.Quality == current.Format.Quality && videoMark.VideoNode != videoNode;
        if (nodeChanging || nodeChanged)
            _adaptiveNodeSettleUntil = now + (_adaptiveHasLoadedOnce && reloading ? AdaptiveQualityThresholds.ReloadObservationSettle : AdaptiveQualityThresholds.NodeObservationSettle);
        _adaptiveNodeMark = new(current.Format.Quality, videoNode, audioNode);
        _adaptiveEvidenceNodeChanged |= videoNodeChanged;

        // Rolling rates remain available only for the existing special-audio downgrade exception.
        var audioRate = raw.AudioRelay?.BytesPerSecond ?? 0;
        var throughput = ((raw.VideoRelay?.BytesPerSecond ?? raw.DownloadRate) + audioRate) * AdaptiveQualityThresholds.BitsPerByte;
        var standardAudio = AudioSelections.PickStandard(current.AudioSelections.Qualities)?.Segment?.Bandwidth ?? streams.AudioBandwidth;
        var observation = new AdaptiveQualitySample(current.Format.Quality, streams.AudioBandwidth, standardAudio, speed,
            sample.CacheSeconds, throughput, raw.VideoRelay?.ThroughputObservation, raw.PausedForCache, raw.UserPaused, raw.Seeking,
            switching, reloading, nodeChanging || now < _adaptiveNodeSettleUntil,
            nodeDecision.Action == CdnFailoverAction.ReportBandwidthLimited,
            _failover.DownloadRate is { } mainRate ? (mainRate + audioRate) * AdaptiveQualityThresholds.BitsPerByte : null, videoNodeChanged);
        var candidates = adaptive.GetAdaptiveCandidates();
        ObserveAdaptiveDeviceDecoder(raw.DeviceReading, current.Video?.Segment.Codecs ?? "");
        var cap = adaptive.AutomaticCapProvider?.Invoke(candidates, speed, false) ?? default;
        var decision = _adaptiveQuality.OnSample(now, observation, candidates, cap);
        var deviceSample = new AdaptiveDeviceSample(raw.DeviceReading, speed, sample.CacheSeconds,
            Playing: !raw.CoreIdle && !reloading, Paused: raw.UserPaused, Seeking: raw.Seeking,
            PausedForCache: raw.PausedForCache || sample.PausedForCache, Switching: switching, Reloading: reloading,
            Minimized: _adaptiveWindowMinimized);
        var deviceWindow = _adaptiveDeviceWindow.OnSample(raw.DeviceReading.Timestamp == default ? now : raw.DeviceReading.Timestamp, deviceSample);
        if (deviceWindow is { } window)
        {
            if (window.Verdict != AdaptiveDeviceVerdict.Ok || _adaptiveDeviceVerdict != window.Verdict)
                AdaptiveQualityDiagnostics.LogDeviceWindow(logger, window);
            _adaptiveDeviceVerdict = window.Verdict;
            if (window.Verdict == AdaptiveDeviceVerdict.Overloaded)
            {
                var deviceDecision = _adaptiveQuality.OnDeviceOverload(now, observation, candidates, window.FramesPerSecond, automatic, cap);
                if (deviceDecision is { } down) decision = down;
                else if (automatic && decision.Action == AdaptiveQualityAction.Up)
                    decision = decision with { Action = AdaptiveQualityAction.Hold, ToQuality = decision.FromQuality, Reason = AdaptiveQualityReason.DeviceCap };
            }
        }
        ObserveAdaptiveDeviceMemory(now, raw, deviceSample, deviceWindow, candidates, automatic);
        DescribeAdaptiveSample(now, automatic);
        if (decision.ReportCap) LogAdaptiveDecision(decision);
        if (decision.Action is not (AdaptiveQualityAction.Up or AdaptiveQualityAction.Down)) return;

        LogAdaptiveDecision(decision);
        // Preserve the actual audio and automatic video mode. No manual preference is written.
        var request = new OnDemandSelectionRequest(current.Preferences with { VideoQuality = null }, decision.ToQuality, current.AudioSelections.QualityId);
        var version = _mediaVersion;
        var resolver = OnDemandResolver;
        _adaptiveSwitchReason = decision.Reason;
        var work = SwitchOnDemandSelectionAsync(request, decision.ToQuality.ToString(System.Globalization.CultureInfo.InvariantCulture), silent: true,
            deviceDowngrade: decision.Reason == AdaptiveQualityReason.DeviceCap);
        var intent = _selectionIntent;
        _adaptiveSwitchWork = OwnWork(ObserveAdaptiveSwitchAsync(work, intent, resolver, version));
    }

    private async Task ObserveAdaptiveSwitchAsync(Task work, SelectionIntent? intent, MediaSourceResolverBase resolver, long version)
    {
        try
        {
#pragma warning disable VSTHRD003
            await work;
#pragma warning restore VSTHRD003
        }
        finally
        {
            if (IsCurrentPlayback(version) && ReferenceEquals(resolver, OnDemandResolver) && intent is { } request
                && !_adaptiveCommittedIntents.Contains(request.Id) && _adaptiveReload?.IntentId != request.Id)
                _adaptiveQuality.OnSelectionCompleted(NetworkNow, request.PreviousQuality, request.PreviousQuality);
        }
    }

    partial void OnAdaptiveSelectionCommitted(SelectionIntent intent, int fromQuality, int toQuality)
    {
        if (IsCurrentPlayback(intent.Version) && fromQuality != toQuality)
        {
            _adaptiveDeviceWindow.OnDiscontinuity(NetworkNow);
            _adaptiveDeviceStability.Reset();
        }
        if (!intent.Silent || !IsCurrentPlayback(intent.Version) || fromQuality == toQuality || !_adaptiveCommittedIntents.Add(intent.Id)) return;
        _adaptiveQuality.OnSelectionCompleted(NetworkNow, fromQuality, toQuality,
            _adaptiveReload?.IntentId == intent.Id ? _adaptiveReload.Reason : _adaptiveSwitchReason);
    }

    partial void OnAdaptiveUpgradeDeferred(SelectionIntent intent, int targetQuality, MpvSeamlessSwitchReason reason)
    {
        if (!IsCurrentSelection(intent)) return;
        var deferred = _adaptiveQuality.OnUpgradeDeferred(NetworkNow, targetQuality);
        if (logger.IsEnabled(LogLevel.Information))
            logger.LogInformation("Playback | abr upgrade-deferred to={Quality} reason={Reason} retry-in-secs={RetryInSeconds} attempts={Attempts}",
                targetQuality, reason, deferred.RetryInSeconds, deferred.Attempts);
    }

    partial void OnAdaptiveSelectionReloading(SelectionIntent intent, int? targetQuality)
    {
        if (intent.Silent && targetQuality is { } target && !_adaptiveCommittedIntents.Contains(intent.Id))
            _adaptiveReload = new(intent.Id, intent.Version, intent.Resolver, intent.PreviousQuality, target, null, _adaptiveSwitchReason);
    }

    partial void OnAdaptiveSelectionFinished(SelectionIntent intent, bool loadIssued)
    {
        if (_adaptiveReload?.IntentId == intent.Id && (!loadIssued || !_onDemandReplayNeedsLoad))
        {
            _adaptiveReload = null;
            if (!_adaptiveCommittedIntents.Contains(intent.Id))
                _adaptiveQuality.OnSelectionCompleted(NetworkNow, intent.PreviousQuality, intent.PreviousQuality);
        }
    }

    partial void OnAdaptiveFileLoading(OnDemandSelectionLoad? load)
    {
        lock (AdaptiveDeviceMemorySync) _adaptiveDeviceActualDecoder = null;
        _adaptiveDeviceWindow.OnDiscontinuity(NetworkNow);
        _adaptiveDeviceStability.Reset();
        if (OnDemandResolver is IAdaptiveQualityResolver adaptive)
            _ = adaptive.AutomaticCapProvider?.Invoke(adaptive.GetAdaptiveCandidates(), Player?.PlaybackRate ?? 1, true);
        if (_adaptiveHasLoadedOnce) _adaptiveNodeSettleUntil = NetworkNow + AdaptiveQualityThresholds.ReloadObservationSettle;
        else if (OnDemandResolver is IAdaptiveQualityResolver { AdaptiveStartDecision: { } start }) _adaptiveQuality.OnStartSelected(start);
        if (_adaptiveReload is { } reload && IsCurrentPlayback(reload.Version) && ReferenceEquals(reload.Resolver, OnDemandResolver)
            && load is { } loading && loading.Selection.Format.Quality == reload.TargetQuality)
            _adaptiveReload = reload with { LoadGeneration = loading.Generation };
    }

    partial void OnAdaptiveFileLoaded(OnDemandSelectionLoad? load)
    {
        _adaptiveDeviceWindow.OnDiscontinuity(NetworkNow);
        _adaptiveDeviceStability.Reset();
        _adaptiveHasLoadedOnce = true;
        if (_adaptiveReload is not { } reload || load is not { } loaded || loaded.Generation != reload.LoadGeneration
            || !IsCurrentPlayback(reload.Version) || !ReferenceEquals(reload.Resolver, OnDemandResolver)) return;
        _adaptiveReload = null;
        if (loaded.Selection.Format.Quality != reload.FromQuality && _adaptiveCommittedIntents.Add(reload.IntentId))
            _adaptiveQuality.OnSelectionCompleted(NetworkNow, reload.FromQuality, loaded.Selection.Format.Quality, reload.Reason);
    }

    partial void LogAdaptiveDecision(AdaptiveQualityDecision decision);
    partial void DescribeAdaptiveSample(TimeSpan now, bool automatic);
    partial void DeferSponsorCacheAutomaticSelection(double position, double speed, ref bool switching);
    partial void ResetAdaptiveCaps();

    private AdaptiveDeviceMemory ReadAdaptiveDeviceMemory()
    {
        _adaptiveDeviceMemory ??= AdaptiveDeviceMemory.Parse(SettingsToolkit.ReadLocalSetting(SettingNames.AdaptiveDeviceCapMemory, ""));
        var changed = _adaptiveDeviceMemory.SyncSettings((int)SettingsToolkit.ReadLocalSetting(SettingNames.PreferDecode, PreferDecodeType.Auto),
            (int)SettingsToolkit.ReadLocalSetting(SettingNames.MpvBuiltInProfile, MpvBuiltInProfile.Auto), LogAdaptiveDeviceMemory);
        changed |= _adaptiveDeviceMemory.Expire(DateTimeOffset.UtcNow, LogAdaptiveDeviceMemory);
        if (changed) SaveAdaptiveDeviceMemory();
        return _adaptiveDeviceMemory;
    }

    private static void SaveAdaptiveDeviceMemory()
        => SettingsToolkit.WriteLocalSetting(SettingNames.AdaptiveDeviceCapMemory, _adaptiveDeviceMemory!.Serialize());

    private void LogAdaptiveDeviceMemory(AdaptiveDeviceMemoryEvent item)
        => AdaptiveQualityDiagnostics.LogDeviceMemory(logger, item);

    private void ObserveAdaptiveDeviceDecoder(AdaptiveDeviceReading reading, string codecText)
    {
        if (string.IsNullOrEmpty(reading.HardwareDecoder)) return;
        var codec = AdaptiveQualitySelection.NormalizeCodec(codecText);
        lock (AdaptiveDeviceMemorySync)
        {
            var memory = ReadAdaptiveDeviceMemory();
            _adaptiveDeviceActualDecoder = (codec, reading.HardwareDecoder != "no");
            if (memory.ObserveDecoder(codec, reading.HardwareDecoder != "no")) SaveAdaptiveDeviceMemory();
        }
    }

    private AdaptiveQualityDeviceCap ReadAdaptiveDeviceCap(IReadOnlyList<AdaptiveQualityCandidate> candidates, double speed)
    {
        lock (AdaptiveDeviceMemorySync)
        {
            var memory = ReadAdaptiveDeviceMemory();
            var software = SettingsToolkit.ReadLocalSetting(SettingNames.PreferDecode, PreferDecodeType.Auto) == PreferDecodeType.Software;
            double Read(string codec)
            {
                var hardware = _adaptiveDeviceActualDecoder is { } actual && actual.Codec == codec
                    ? actual.Hardware : software ? false : memory.LastDecoder(codec);
                return hardware is { } hw ? memory.Read(codec, hw, DateTimeOffset.UtcNow, LogAdaptiveDeviceMemory) * 0.9 : 0;
            }
            var cap = new AdaptiveQualityDeviceCap(_adaptiveQuality.DeviceMaximumPixelRate, speed,
                AvcMaximum: Read("avc"), HevcMaximum: Read("hevc"), Av1Maximum: Read("av1"));
            return cap with { Quality = cap.IsLimited ? candidates.Where(candidate => candidate.IsEligible && cap.Allows(candidate))
                .OrderByDescending(candidate => candidate.PixelRate).ThenByDescending(candidate => candidate.Quality).FirstOrDefault()?.Quality : null };
        }
    }

    private void ObserveAdaptiveDeviceMemory(TimeSpan now, NetworkSample raw, AdaptiveDeviceSample sample, AdaptiveDeviceWindowResult? window,
        IReadOnlyList<AdaptiveQualityCandidate> candidates, bool automatic)
    {
        var selection = OnDemandResolver?.PlayingSelection;
        var segment = selection?.Video?.Segment;
        var current = candidates.FirstOrDefault(candidate => candidate.Quality == selection?.Format.Quality)
            ?? (segment is not null ? new AdaptiveQualityCandidate(selection!.Format.Quality, segment.Bandwidth,
                Width: segment.Width, Height: segment.Height, FramesPerSecond: AdaptiveQualitySelection.ParseFrameRate(segment.FrameRate),
                Codec: AdaptiveQualitySelection.NormalizeCodec(segment.Codecs)) : null);
        var hardware = raw.DeviceReading.HardwareDecoder;
        var fps = raw.DeviceReading.FramesPerSecond;
        if (current is null || string.IsNullOrEmpty(hardware) || fps is not > 0 || !double.IsFinite(fps.Value))
        {
            _adaptiveDeviceStability.Reset();
            return;
        }
        lock (AdaptiveDeviceMemorySync)
        {
            var memory = ReadAdaptiveDeviceMemory();
            var hw = hardware != "no";
            var overloaded = window?.Verdict == AdaptiveDeviceVerdict.Overloaded;
            var rate = current.Pixels * fps.Value;
            if (overloaded && automatic)
            {
                memory.Overloaded(current.Codec, hw, rate, _adaptiveDevicePlayback, DateTimeOffset.UtcNow, LogAdaptiveDeviceMemory);
                SaveAdaptiveDeviceMemory();
            }
            var remembered = memory.Read(current.Codec, hw, DateTimeOffset.UtcNow, LogAdaptiveDeviceMemory);
            var valid = sample.OnDemand && sample.Playing && !sample.Paused && !sample.Seeking && !sample.PausedForCache
                && !sample.Switching && !sample.Reloading && !sample.Minimized && sample.CacheSeconds >= 5
                && raw.DeviceReading.FrameDrops is >= 0 && raw.DeviceReading.Avsync is { } sync && double.IsFinite(sync);
            if (_adaptiveDeviceStability.OnSample(now, current.Codec, hw, rate * sample.Speed, remembered, valid, overloaded, sample.Speed)
                && memory.Clear(current.Codec, hw, LogAdaptiveDeviceMemory)) SaveAdaptiveDeviceMemory();
        }
    }

    private readonly record struct AdaptiveNodeMark(int Quality, string? VideoNode, string? AudioNode);
    private sealed record AdaptiveReload(long IntentId, long Version, MediaSourceResolverBase Resolver, int FromQuality, int TargetQuality, long? LoadGeneration, AdaptiveQualityReason Reason);
}
