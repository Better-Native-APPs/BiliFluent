// Copyright (c) BiliFluent. All rights reserved.

using Richasy.MpvKernel.Relay;

namespace BiliCopilot.UI.Resolvers;

internal sealed record AdaptiveQualityCandidate(int Quality, int VideoBandwidth, bool IsHdr = false, bool IsDolbyVision = false, bool IsEightK = false,
    int Width = 0, int Height = 0, double FramesPerSecond = 0, string Codec = "")
{
    public bool IsEligible => Quality > 0 && !IsHdr && !IsDolbyVision && !IsEightK
        && Quality != AdaptiveQualityThresholds.HdrQuality && Quality != AdaptiveQualityThresholds.DolbyVisionQuality
        && Quality < AdaptiveQualityThresholds.EightKQuality;

    public double RequiredBandwidth(int audioBandwidth, double speed, double ratio)
        => ((double)Math.Max(0, VideoBandwidth) + Math.Max(0, audioBandwidth)) * speed * ratio;

    public int PixelHeight => Width > 0 && Height > 0 ? Height : Quality switch
    {
        < 32 => 360,
        < 64 => 480,
        < 80 => 720,
        < 120 => 1080,
        _ => 2160,
    };

    public double PixelWidth => Width > 0 && Height > 0 ? Width : PixelHeight * 16d / 9;

    public double Pixels => PixelWidth * PixelHeight;

    public double PixelRate => Pixels * FramesPerSecond;
}

/// <summary>Physical monitor pixels, not window bounds or DPI-scaled logical pixels.</summary>
internal readonly record struct AdaptiveQualityDisplayCap(int Width, int Height, double FitWidth, double FitHeight, double MaximumPixels, int? Quality)
{
    public bool Allows(AdaptiveQualityCandidate candidate) => MaximumPixels <= 0 || candidate.Pixels <= MaximumPixels;

    public static AdaptiveQualityDisplayCap Calculate(int width, int height, IEnumerable<AdaptiveQualityCandidate> candidates)
    {
        var levels = candidates.Where(candidate => candidate.IsEligible).OrderBy(candidate => candidate.Pixels).ThenBy(candidate => candidate.Quality).ToList();
        if (width <= 0 || height <= 0 || levels.Count == 0) return new(width, height, 0, 0, 0, null);
        var aspect = levels.LastOrDefault(candidate => candidate.Width > 0 && candidate.Height > 0) ?? levels[^1];
        var scale = Math.Min(width / aspect.PixelWidth, (double)height / aspect.PixelHeight);
        var fitWidth = aspect.PixelWidth * scale;
        var fitHeight = aspect.PixelHeight * scale;
        // Height is enough: the stream and the fitted picture retain the same aspect ratio.
        var sufficient = levels.Find(candidate => candidate.PixelHeight >= fitHeight * AdaptiveQualityThresholds.DisplaySufficiencyRatio) ?? levels[^1];
        var quality = levels.Where(candidate => candidate.Pixels <= sufficient.Pixels).Max(candidate => candidate.Quality);
        return new(width, height, fitWidth, fitHeight, sufficient.Pixels, quality);
    }
}

internal readonly record struct AdaptiveQualityDeviceCap(double MaximumPixelRate, double Speed = 1, int? Quality = null)
{
    public bool Allows(AdaptiveQualityCandidate candidate)
        => MaximumPixelRate <= 0 || candidate.PixelRate <= 0 || candidate.PixelRate * Speed < MaximumPixelRate;
}

internal readonly record struct AdaptiveQualityCap(AdaptiveQualityDisplayCap Display, AdaptiveQualityDeviceCap Device = default)
{
    public bool Allows(AdaptiveQualityCandidate candidate) => Display.Allows(candidate) && Device.Allows(candidate);
}

internal enum AdaptiveQualityAction
{
    Hold,
    Start,
    Up,
    Down,
}

internal enum AdaptiveQualityReason
{
    None,
    NoEvidence,
    Affordable,
    RebufferCount,
    RebufferDuration,
    BandwidthLimited,
    AudioBandwidthOnly,
    RecoveryCooldown,
    Settling,
    Manual,
    NoCandidates,
    Lowest,
    UpgradePending,
    SwitchLimit,
    Initial,
    Direct,
    DisplayCap,
    DeviceCap,
}

internal readonly record struct AdaptiveQualityDecision(
    AdaptiveQualityAction Action,
    int FromQuality,
    int ToQuality,
    AdaptiveQualityReason Reason,
    AdaptiveBandwidthEstimate Estimate,
    double RequiredBitsPerSecond,
    double CacheSeconds,
    bool ReportCap = false);

internal readonly record struct AdaptiveQualitySample(
    int CurrentQuality,
    int SelectedAudioBandwidth,
    int StandardAudioBandwidth,
    double PlaybackSpeed,
    double ForwardCacheSeconds,
    double DownloadBitsPerSecond,
    RelayThroughputObservation? ThroughputObservation = null,
    bool PausedForCache = false,
    bool UserPaused = false,
    bool Seeking = false,
    bool Switching = false,
    bool Reloading = false,
    bool NodeSettling = false,
    bool BandwidthLimited = false,
    double? LimitedBitsPerSecond = null,
    bool NodeChanged = false);

internal enum AdaptiveDeviceVerdict { Ok, Overloaded, DisplayLimited }

internal readonly record struct AdaptiveDeviceReading(long? FrameDrops, double? Avsync, double? FramesPerSecond,
    string? HardwareDecoder = null, TimeSpan Timestamp = default);

internal readonly record struct AdaptiveDeviceSample(AdaptiveDeviceReading Reading, double Speed, double CacheSeconds,
    bool OnDemand = true, bool Playing = true, bool Paused = false, bool Seeking = false,
    bool PausedForCache = false, bool Switching = false, bool Reloading = false, bool Minimized = false);

internal readonly record struct AdaptiveDeviceWindowResult(AdaptiveDeviceVerdict Verdict, double DropPercent,
    double AvsyncMedian, double AvsyncFirst, double AvsyncLast, double FramesPerSecond, double Speed);

/// <summary>Ten consecutive valid one-second intervals. All times come from the caller's monotonic clock.</summary>
internal sealed class AdaptiveDeviceWindow
{
    private readonly List<double> _sync = [];
    private (TimeSpan At, AdaptiveDeviceReading Reading)? _previous;
    private TimeSpan? _settleUntil;
    private double? _speed;
    private bool _interrupted;
    private long _drops;
    private double _expected;
    private double _firstSync;

    public void OnDiscontinuity(TimeSpan now)
    {
        _settleUntil = now + TimeSpan.FromSeconds(5);
        Reset();
    }

    public AdaptiveDeviceWindowResult? OnSample(TimeSpan now, AdaptiveDeviceSample sample)
    {
        var interrupted = sample.Paused || sample.Seeking || sample.Switching || sample.Reloading || !sample.Playing;
        if (_settleUntil is null || (_interrupted && !interrupted)
            || (_speed is { } speed && Math.Abs(speed - sample.Speed) > AdaptiveQualityThresholds.SpeedChangeTolerance)) OnDiscontinuity(now);
        _speed = sample.Speed;
        _interrupted = interrupted;
        var reading = sample.Reading;
        if (!sample.OnDemand || interrupted || sample.PausedForCache || sample.Minimized || sample.CacheSeconds < 5
            || now < _settleUntil || reading.FrameDrops is not >= 0 || reading.Avsync is not { } sync || !double.IsFinite(sync)
            || reading.FramesPerSecond is not > 0 || !double.IsFinite(reading.FramesPerSecond.Value)
            || !double.IsFinite(sample.Speed) || sample.Speed <= 0)
        {
            Reset();
            return null;
        }

        var previous = _previous;
        _previous = (now, reading);
        if (previous is not { } prior) return null;
        var elapsed = (now - prior.At).TotalSeconds;
        if (elapsed <= 0 || elapsed > 2 || reading.FrameDrops < prior.Reading.FrameDrops
            || reading.FramesPerSecond != prior.Reading.FramesPerSecond)
        {
            Reset();
            return null;
        }

        if (_sync.Count == 0) _firstSync = prior.Reading.Avsync!.Value;
        _drops += reading.FrameDrops.Value - prior.Reading.FrameDrops!.Value;
        _expected += reading.FramesPerSecond.Value * sample.Speed * elapsed;
        _sync.Add(sync);
        if (_sync.Count < 10) return null;
        var sorted = _sync.Order().ToArray();
        var median = (sorted[4] + sorted[5]) / 2;
        var percent = _drops / _expected * 100;
        // mpv avsync is audio PTS minus video PTS: positive means video is behind audio.
        var verdict = percent >= 5 && median >= 0.2 && sync >= _firstSync ? AdaptiveDeviceVerdict.Overloaded
            : percent >= 5 && Math.Abs(median) < 0.2 ? AdaptiveDeviceVerdict.DisplayLimited : AdaptiveDeviceVerdict.Ok;
        var result = new AdaptiveDeviceWindowResult(verdict, percent, median, _firstSync, sync, reading.FramesPerSecond.Value, sample.Speed);
        _sync.Clear();
        _drops = 0;
        _expected = 0;
        return result;
    }

    private void Reset()
    {
        _previous = null;
        _sync.Clear();
        _drops = 0;
        _expected = 0;
    }
}

/// <summary>Timestamped evidence and playback observations in; tier decisions out. No clock or player access.</summary>
internal sealed class AdaptiveQualityPolicy(AdaptiveBandwidthHistory history)
{
    private readonly List<TimeSpan> _cachePauses = [];
    private readonly List<(TimeSpan Start, TimeSpan End)> _bufferIntervals = [];
    private readonly Dictionary<int, (int Attempts, TimeSpan RetryAt)> _deferredUpgrades = [];
    private AdaptiveBandwidthEstimate _currentEvidence;
    private AdaptiveBandwidthEstimate? _nodeUpgradeEvidence;
    private long _lastObservationSequence;
    private bool _startSelected;
    private bool _initialCorrectionPending;
    private (int Quality, double Rate)? _downgradeEvidenceCap;
    private TimeSpan? _lastSample;
    private TimeSpan? _bufferStarted;
    private TimeSpan? _upgradeSince;
    private int _upgradeTarget;
    private TimeSpan _noDecisionBefore;
    private TimeSpan? _lastDowngrade;
    private double? _lastSpeed;
    private bool _automatic = true;
    private bool _bandwidthLimited;
    private double? _limitedRate;
    private int _switches;
    private bool _capReported;
    private bool _displayCapInitialized;
    private double _displayMaximumPixels;
    private bool _displayCorrectionPending;
    private int _displaySwitches;
    private int _deviceSwitches;
    private double _deviceMaximumPixelRate;

    public int Switches => _switches;

    public int DisplaySwitches => _displaySwitches;

    public int DeviceSwitches => _deviceSwitches;

    public double DeviceMaximumPixelRate => _deviceMaximumPixelRate;

    public AdaptiveQualityDecision? OnDeviceOverload(TimeSpan now, AdaptiveQualitySample sample,
        IEnumerable<AdaptiveQualityCandidate> candidates, double framesPerSecond, bool automatic, AdaptiveQualityCap cap = default)
    {
        if (!automatic) return null;
        var levels = Eligible(candidates);
        var current = levels.Find(level => level.Quality == sample.CurrentQuality);
        if (current is null || !double.IsFinite(framesPerSecond) || framesPerSecond <= 0) return null;
        var rate = current.Pixels * framesPerSecond * NormalizeSpeed(sample.PlaybackSpeed);
        _deviceMaximumPixelRate = _deviceMaximumPixelRate > 0 ? Math.Min(_deviceMaximumPixelRate, rate) : rate;
        ClearUpgrade();
        if (_deviceSwitches >= 2) return null;
        var target = levels.Where(level => level.PixelRate > 0 && level.PixelRate * NormalizeSpeed(sample.PlaybackSpeed) < rate && cap.Allows(level))
            .OrderByDescending(level => level.PixelRate).ThenByDescending(level => level.Quality).FirstOrDefault();
        return target is null ? null : new(AdaptiveQualityAction.Down, sample.CurrentQuality, target.Quality, AdaptiveQualityReason.DeviceCap,
            GetEstimate(now), target.RequiredBandwidth(sample.SelectedAudioBandwidth, NormalizeSpeed(sample.PlaybackSpeed), 1), sample.ForwardCacheSeconds);
    }

    public bool IsAutomatic => _automatic;

    public RelayThroughputObservation? LatestObservation { get; private set; }

    public bool IsInitialCorrectionPending => _initialCorrectionPending;

    public AdaptiveBandwidthEstimate GetEstimate(TimeSpan now)
        => _currentEvidence.IsFresh(now) ? _currentEvidence : history.Read(now);

    public AdaptiveQualityDecision SelectStart(TimeSpan now, IEnumerable<AdaptiveQualityCandidate> candidates, int audioBandwidth, double speed, AdaptiveQualityCap cap = default)
    {
        var levels = Eligible(candidates).Where(cap.Allows).ToList();
        var estimate = GetEstimate(now);
        if (levels.Count == 0) return new(AdaptiveQualityAction.Hold, 0, 0, AdaptiveQualityReason.NoCandidates, estimate, 0, 0);
        var selected = estimate.Source == AdaptiveBandwidthSource.None
            ? levels.Find(level => level.Quality <= AdaptiveQualityThresholds.InitialQuality) ?? levels[^1]
            : Affordable(levels, estimate.BitsPerSecond, audioBandwidth, NormalizeSpeed(speed), AdaptiveQualityThresholds.InitialBandwidthRatio) ?? levels[^1];
        var decision = new AdaptiveQualityDecision(AdaptiveQualityAction.Start, 0, selected.Quality,
            estimate.Source == AdaptiveBandwidthSource.None ? AdaptiveQualityReason.NoEvidence : AdaptiveQualityReason.Affordable,
            estimate, selected.RequiredBandwidth(audioBandwidth, NormalizeSpeed(speed), AdaptiveQualityThresholds.InitialBandwidthRatio), 0);
        OnStartSelected(decision);
        return decision;
    }

    public void OnStartSelected(AdaptiveQualityDecision decision)
    {
        if (_startSelected || decision.Action != AdaptiveQualityAction.Start) return;
        _startSelected = true;
        _initialCorrectionPending = decision.Reason == AdaptiveQualityReason.NoEvidence && _switches == 0;
    }

    public void SetAutomatic(bool automatic)
    {
        if (_automatic == automatic) return;
        _automatic = automatic;
        ResetContinuity();
        _bandwidthLimited = false;
        _limitedRate = null;
    }

    public void OnDiscontinuity(TimeSpan now)
    {
        _noDecisionBefore = now + AdaptiveQualityThresholds.DiscontinuitySettle;
        ResetContinuity();
    }

    public (int Attempts, int RetryInSeconds) OnUpgradeDeferred(TimeSpan now, int targetQuality)
    {
        _deferredUpgrades.TryGetValue(targetQuality, out var previous);
        var attempts = Math.Min(previous.Attempts + 1, AdaptiveQualityThresholds.MaxUpgradeAttemptsPerTarget);
        _deferredUpgrades[targetQuality] = (attempts, now + AdaptiveQualityThresholds.UpgradeRetryCooldown);
        ClearUpgrade();
        return (attempts, attempts < AdaptiveQualityThresholds.MaxUpgradeAttemptsPerTarget
            ? (int)AdaptiveQualityThresholds.UpgradeRetryCooldown.TotalSeconds : 0);
    }

    /// <summary>Count actual automatic changes, not preparations, cancellations or failed reloads.</summary>
    public void OnSelectionCompleted(TimeSpan now, int fromQuality, int toQuality, AdaptiveQualityReason reason = AdaptiveQualityReason.None)
    {
        if (fromQuality != toQuality && reason == AdaptiveQualityReason.DeviceCap)
        {
            _deviceSwitches++;
        }
        else if (fromQuality != toQuality && reason == AdaptiveQualityReason.DisplayCap)
        {
            _displaySwitches++;
            _displayCorrectionPending = false;
        }
        else if (fromQuality != toQuality)
        {
            _switches++;
            _initialCorrectionPending = false;
            if (toQuality < fromQuality)
            {
                _lastDowngrade = now;
                if (_downgradeEvidenceCap is { } cap && cap.Quality == toQuality)
                {
                    var prior = GetEstimate(now);
                    _currentEvidence = new(prior.Source == AdaptiveBandwidthSource.None ? cap.Rate : Math.Min(prior.BitsPerSecond, cap.Rate),
                        now, AdaptiveBandwidthSource.Session);
                    history.Record(_currentEvidence);
                    if (_nodeUpgradeEvidence is { } node) _nodeUpgradeEvidence = node with { BitsPerSecond = Math.Min(node.BitsPerSecond, cap.Rate) };
                }
            }
        }

        _downgradeEvidenceCap = null;
        ResetContinuity();
        _bandwidthLimited = false;
        _limitedRate = null;
    }

    public AdaptiveQualityDecision OnSample(TimeSpan now, AdaptiveQualitySample sample, IEnumerable<AdaptiveQualityCandidate> candidates, AdaptiveQualityCap cap = default)
    {
        var estimate = GetEstimate(now);
        AdaptiveQualityDecision Hold(AdaptiveQualityReason reason, bool reportCap = false)
            => new(AdaptiveQualityAction.Hold, sample.CurrentQuality, sample.CurrentQuality, reason, estimate, 0, sample.ForwardCacheSeconds, reportCap);

        if (_lastSample is { } last && now <= last) return Hold(AdaptiveQualityReason.Settling);
        if (_lastSample is { } previous && now - previous > AdaptiveQualityThresholds.SampleGapReset)
        {
            ResetContinuity();
        }

        _lastSample = now;
        var speed = NormalizeSpeed(sample.PlaybackSpeed);
        if (_lastSpeed is { } before && Math.Abs(speed - before) > AdaptiveQualityThresholds.SpeedChangeTolerance) OnDiscontinuity(now);
        _lastSpeed = speed;
        var allLevels = Eligible(candidates);
        var current = allLevels.Find(level => level.Quality == sample.CurrentQuality);
        if (!_displayCapInitialized || _displayMaximumPixels != cap.Display.MaximumPixels)
        {
            _displayCorrectionPending = _displayCapInitialized && cap.Display.MaximumPixels > 0
                && (_displayMaximumPixels <= 0 || cap.Display.MaximumPixels < _displayMaximumPixels)
                && current is not null && !cap.Display.Allows(current);
            _displayMaximumPixels = cap.Display.MaximumPixels;
            _displayCapInitialized = true;
        }
        ObserveThroughput(now, sample.ThroughputObservation, sample.NodeChanged);
        estimate = GetEstimate(now);
        if (_automatic && sample.BandwidthLimited)
        {
            _bandwidthLimited = true;
            _limitedRate = sample.LimitedBitsPerSecond;
        }

        if (sample.UserPaused || sample.Seeking || sample.Switching || sample.Reloading || sample.NodeSettling || now < _noDecisionBefore)
        {
            ResetContinuity();
            return Hold(AdaptiveQualityReason.Settling);
        }

        if (!_automatic) return Hold(AdaptiveQualityReason.Manual);
        var sessionCap = new AdaptiveQualityDeviceCap(_deviceMaximumPixelRate, speed);
        var levels = allLevels.Where(cap.Allows).Where(sessionCap.Allows).ToList();
        if (_displayCorrectionPending)
        {
            if (current is null || cap.Display.Allows(current)) _displayCorrectionPending = false;
            else if (_displaySwitches < AdaptiveQualityThresholds.MaxDisplaySwitchesPerMedia && levels.FirstOrDefault() is { } displayTarget)
            {
                ClearUpgrade();
                return new(AdaptiveQualityAction.Down, sample.CurrentQuality, displayTarget.Quality, AdaptiveQualityReason.DisplayCap, estimate,
                    displayTarget.RequiredBandwidth(sample.SelectedAudioBandwidth, speed, 1), sample.ForwardCacheSeconds);
            }
        }
        if (_switches >= AdaptiveQualityThresholds.MaxSwitchesPerMedia)
        {
            var report = !_capReported;
            _capReported = true;
            return Hold(AdaptiveQualityReason.SwitchLimit, report);
        }

        if (current is null) return Hold(AdaptiveQualityReason.NoCandidates);
        ObserveBuffering(now, sample.PausedForCache);
        var downReason = _bandwidthLimited ? AdaptiveQualityReason.BandwidthLimited
            : _cachePauses.Count >= AdaptiveQualityThresholds.RebufferCount ? AdaptiveQualityReason.RebufferCount
            : BufferingSeconds(now) >= AdaptiveQualityThresholds.RebufferDurationSeconds ? AdaptiveQualityReason.RebufferDuration
            : AdaptiveQualityReason.None;
        if (downReason != AdaptiveQualityReason.None)
        {
            ClearUpgrade();
            var lower = levels.Find(level => level.Quality < sample.CurrentQuality);
            if (lower is null) return Hold(AdaptiveQualityReason.Lowest);
            // A special audio stream alone exceeding the connection is not grounds to lower video.
            var measuredRate = _limitedRate ?? (sample.PausedForCache ? sample.DownloadBitsPerSecond : (double?)null);
            var standardNeed = current.RequiredBandwidth(sample.StandardAudioBandwidth, speed, 1);
            if (sample.SelectedAudioBandwidth > sample.StandardAudioBandwidth && measuredRate is { } measured
                && double.IsFinite(measured) && measured >= standardNeed)
                return Hold(AdaptiveQualityReason.AudioBandwidthOnly);
            _downgradeEvidenceCap = (lower.Quality,
                lower.RequiredBandwidth(sample.SelectedAudioBandwidth, speed, AdaptiveQualityThresholds.InitialBandwidthRatio));
            return new(AdaptiveQualityAction.Down, sample.CurrentQuality, lower.Quality, downReason, estimate,
                lower.RequiredBandwidth(sample.SelectedAudioBandwidth, speed, 1), sample.ForwardCacheSeconds);
        }

        var recovering = _lastDowngrade is not null;
        if (_lastDowngrade is { } downgraded && now - downgraded < AdaptiveQualityThresholds.RecoveryCooldown)
        {
            ClearUpgrade();
            return Hold(AdaptiveQualityReason.RecoveryCooldown);
        }

        var ratio = recovering ? AdaptiveQualityThresholds.RecoveryBandwidthRatio : AdaptiveQualityThresholds.InitialBandwidthRatio;
        var cacheSeconds = recovering ? AdaptiveQualityThresholds.RecoveryUpgradeCacheSeconds : AdaptiveQualityThresholds.InitialUpgradeCacheSeconds;
        var duration = recovering ? AdaptiveQualityThresholds.RecoveryUpgradeDuration : AdaptiveQualityThresholds.InitialUpgradeDuration;
        var upgradeRate = _nodeUpgradeEvidence is { } nodeEvidence
            ? nodeEvidence.IsFresh(now) ? Math.Min(estimate.BitsPerSecond, nodeEvidence.BitsPerSecond) : 0
            : estimate.BitsPerSecond;
        var upgradeLevels = levels.Where(level => !_deferredUpgrades.TryGetValue(level.Quality, out var deferred)
            || deferred.Attempts < AdaptiveQualityThresholds.MaxUpgradeAttemptsPerTarget);
        var target = estimate.Source == AdaptiveBandwidthSource.None ? null : Affordable(upgradeLevels, upgradeRate, sample.SelectedAudioBandwidth, speed, ratio);
        if (sample.PausedForCache || sample.ForwardCacheSeconds < cacheSeconds || target is not { } upgrade || upgrade.Quality <= sample.CurrentQuality)
        {
            ClearUpgrade();
            return Hold(AdaptiveQualityReason.None);
        }

        if (_deferredUpgrades.TryGetValue(upgrade.Quality, out var deferred) && now < deferred.RetryAt)
        {
            ClearUpgrade();
            return Hold(AdaptiveQualityReason.UpgradePending);
        }

        if (_initialCorrectionPending && _switches == 0)
            return new(AdaptiveQualityAction.Up, sample.CurrentQuality, upgrade.Quality, AdaptiveQualityReason.Initial, estimate,
                upgrade.RequiredBandwidth(sample.SelectedAudioBandwidth, speed, ratio), sample.ForwardCacheSeconds);

        if (_upgradeTarget != upgrade.Quality)
        {
            _upgradeTarget = upgrade.Quality;
            _upgradeSince = now;
        }

        _upgradeSince ??= now;
        if (now - _upgradeSince.Value < duration) return Hold(AdaptiveQualityReason.UpgradePending);
        return new(AdaptiveQualityAction.Up, sample.CurrentQuality, upgrade.Quality, AdaptiveQualityReason.Affordable, estimate,
            upgrade.RequiredBandwidth(sample.SelectedAudioBandwidth, speed, ratio), sample.ForwardCacheSeconds);
    }

    /// <summary>Record video throughput even while playback decisions are settling or paused.</summary>
    public bool ObserveThroughput(TimeSpan now, RelayThroughputObservation? observation, bool nodeChanged = false)
    {
        if (nodeChanged)
        {
            _nodeUpgradeEvidence = new AdaptiveBandwidthEstimate();
            LatestObservation = null;
        }

        if (observation is null || observation.Sequence <= _lastObservationSequence
            || !double.IsFinite(observation.BytesPerSecond) || observation.BytesPerSecond <= 0) return false;
        _lastObservationSequence = observation.Sequence;
        LatestObservation = observation;
        var prior = GetEstimate(now);
        var next = UpdateEvidence(now, prior, observation);
        if (next != prior)
        {
            _currentEvidence = next;
            history.Record(next);
        }

        if (_nodeUpgradeEvidence is { } node)
            _nodeUpgradeEvidence = UpdateEvidence(now, node.IsFresh(now) ? node : default, observation);
        return next.BitsPerSecond != prior.BitsPerSecond;
    }

    private static AdaptiveBandwidthEstimate UpdateEvidence(TimeSpan now, AdaptiveBandwidthEstimate prior, RelayThroughputObservation observation)
    {
        var rate = observation.BytesPerSecond * AdaptiveQualityThresholds.BitsPerByte;
        var updated = observation.IsNetworkLimited && observation.Duration >= AdaptiveQualityThresholds.NetworkEvidenceDuration
            ? rate : Math.Max(prior.BitsPerSecond, rate);
        return new(updated, now, AdaptiveBandwidthSource.Session);
    }

    private void ObserveBuffering(TimeSpan now, bool buffering)
    {
        _cachePauses.RemoveAll(started => now - started > AdaptiveQualityThresholds.RebufferCountWindow);
        _bufferIntervals.RemoveAll(interval => now - interval.End > AdaptiveQualityThresholds.RebufferDurationWindow);
        if (buffering && _bufferStarted is null)
        {
            _bufferStarted = now;
            _cachePauses.Add(now);
        }
        else if (!buffering && _bufferStarted is { } started)
        {
            _bufferIntervals.Add((started, now));
            _bufferStarted = null;
        }
    }

    private double BufferingSeconds(TimeSpan now)
    {
        var cutoff = now - AdaptiveQualityThresholds.RebufferDurationWindow;
        var seconds = _bufferIntervals.Sum(interval => (interval.End - (interval.Start > cutoff ? interval.Start : cutoff)).TotalSeconds);
        return seconds + (_bufferStarted is { } started ? (now - (started > cutoff ? started : cutoff)).TotalSeconds : 0);
    }

    private void ResetContinuity()
    {
        ClearUpgrade();
        _bufferStarted = null;
        _cachePauses.Clear();
        _bufferIntervals.Clear();
    }

    private void ClearUpgrade()
    {
        _upgradeSince = null;
        _upgradeTarget = 0;
    }

    private static double NormalizeSpeed(double speed) => double.IsFinite(speed) && speed > 0 ? speed : 1;

    private static List<AdaptiveQualityCandidate> Eligible(IEnumerable<AdaptiveQualityCandidate> candidates)
        => candidates.Where(candidate => candidate.IsEligible).DistinctBy(candidate => candidate.Quality)
            .OrderByDescending(candidate => candidate.Quality).ToList();

    private static AdaptiveQualityCandidate? Affordable(IEnumerable<AdaptiveQualityCandidate> levels, double bandwidth, int audioBandwidth, double speed, double ratio)
        => levels.FirstOrDefault(level => level is { VideoBandwidth: > 0 } candidate && bandwidth >= candidate.RequiredBandwidth(audioBandwidth, speed, ratio));
}
