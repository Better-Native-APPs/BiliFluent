// Copyright (c) BiliFluent. All rights reserved.

using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using Richasy.MpvKernel;
using Richasy.MpvKernel.Core;
using Richasy.MpvKernel.Core.Enums;
using Richasy.MpvKernel.Core.Models;
using Richasy.MpvKernel.Relay;
using static BiliFluent.Mpv.RelayCheck.PlaybackSmokeSupport;
using MpvFormat = HanumanInstitute.LibMpv.Core.MpvFormat;

namespace BiliFluent.Mpv.RelayCheck;

internal static partial class CpuCostSmoke
{
    private sealed class CpuCostPlayer : IDisposable
    {
        private readonly MpvCoreHandle _core;
        private readonly MpvClient _client;
        private long _positionNotifications;
        private long _cacheNotifications;
        private long _otherNotifications;
        private string? _failure;
        private CacheDiagnostic? _diagnosticCache;

        internal CpuCostPlayer(string dll, Settings settings, OffscreenWindow window, ThreadRoles roles,
            IReadOnlyDictionary<string, string>? extraOptions = null)
        {
            if (!MpvLibrary.Initialize(dll)) throw new InvalidOperationException("The requested libmpv DLL was not loaded.");
            _core = MpvCoreHandle.Create();
            _client = new MpvClient(_core, roles.EventLogger);
            Observing = settings.Variant != "observe-off";
            try
            {
                Configure(settings, window);
                if (extraOptions is not null)
                    foreach (var (name, value) in extraOptions) Check(_core.SetOptionString(name, value), "option " + name);
                // Use the product's initialization and event loop, but select the observation list here.
                // The public factory always registers every property; this setup-only seam avoids a library change.
                var initialize = typeof(MpvClient).GetMethod("InitializeAsync", BindingFlags.Instance | BindingFlags.NonPublic)
                    ?? throw new InvalidOperationException("The production MpvClient initialization seam is unavailable.");
                var task = (Task?)initialize.Invoke(_client, [new MpvInitializeOptions { UseConfig = false, LoadScripts = true }])
                    ?? throw new InvalidOperationException("The production MpvClient initialization did not return a task.");
                task.GetAwaiter().GetResult();
                _client.DataNotify += (_, args) =>
                {
                    roles.NoteEventThread();
                    if (args.Id == MpvClientEventId.PositionChanged) Interlocked.Increment(ref _positionNotifications);
                    else Interlocked.Increment(ref _otherNotifications);
                };
                _client.CacheStateChanged += (_, _) =>
                {
                    roles.NoteEventThread();
                    Interlocked.Increment(ref _cacheNotifications);
                };
                _client.FileFailed += (_, error) => Volatile.Write(ref _failure, "Native playback failed: " + error);
                _client.SetLogLevelAsync(MpvLogLevel.Warn).GetAwaiter().GetResult();
                if (Observing) ObserveApplicationProperties();
            }
            catch
            {
                _client.DisposeAsync().AsTask().GetAwaiter().GetResult();
                throw;
            }
        }

        internal bool Observing { get; }
        internal string? Failure => Volatile.Read(ref _failure);
        internal long PositionNotifications => Interlocked.Read(ref _positionNotifications);
        internal long CacheNotifications => Interlocked.Read(ref _cacheNotifications);
        internal long OtherNotifications => Interlocked.Read(ref _otherNotifications);
        internal string? GetString(string name) => _core.GetPropertyString(name);
        internal double? GetNumber(string name) => _core.GetProperty(name, out double value) == MpvError.Success ? value : null;
        internal long? GetCounter(string name) => _core.GetProperty(name, out long value) == MpvError.Success ? value : null;
        internal bool? GetFlag(string name) => _core.GetProperty(name, out bool value) == MpvError.Success ? value : null;

        internal CacheDiagnostic ReadDiagnosticCache(long origin)
        {
            var started = Stopwatch.GetTimestamp();
            var error = _core.GetPropertyNode("demuxer-cache-state", out var value);
            var map = value as Dictionary<string, object?>;
            var bytes = map?.GetValueOrDefault("fw-bytes") as long?;
            var eof = map?.GetValueOrDefault("eof-cached") as bool?;
            _diagnosticCache = new(Stopwatch.GetElapsedTime(origin).TotalSeconds, (int)error, bytes, eof,
                Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            return _diagnosticCache;
        }

        private void Configure(Settings settings, OffscreenWindow window)
        {
            if (settings.Variant == "fast") Check(_core.SetOptionString("profile", "fast"), "profile");
            if (settings.Variant == "bilinear")
            {
                Check(_core.SetOptionString("scale", "bilinear"), "scale");
                Check(_core.SetOptionString("dscale", "bilinear"), "dscale");
            }
            foreach (var (name, value) in new (string, string)[]
            {
                ("config", "no"), ("load-scripts", "yes"), ("terminal", "no"), ("load-console", "no"),
                ("load-select", "no"), ("load-positioning", "no"), ("load-commands", "no"),
                ("vo", "gpu-next"), ("gpu-api", "d3d11"), ("gpu-context", "auto"),
                ("hwdec", settings.Variant == "copy" ? "d3d11va-copy" : settings.Variant == "software" ? "no" : "auto"),
                ("ao", settings.Variant == "wasapi" ? "wasapi" : "null"), ("audio-exclusive", "no"), ("mute", "yes"),
                ("cache", "yes"), ("cache-on-disk", "no"), ("demuxer-max-bytes", "64MiB"), ("demuxer-max-back-bytes", "32MiB"),
                ("demuxer-readahead-secs", "60"), ("cache-secs", "60"), ("cache-pause", "yes"), ("cache-pause-wait", "3"),
                ("keep-open", "yes"), ("idle", "yes"), ("ytdl", "no"), ("cookies", "no"), ("tls-verify", "yes"),
                ("target-colorspace-hint", "auto"), ("target-colorspace-hint-mode", "target"), ("target-colorspace-hint-strict", "yes"),
                ("d3d11-output-format", "auto"), ("d3d11-output-csp", "auto"),
                ("wid", window.Handle.ToString(CultureInfo.InvariantCulture)),
            }) Check(_core.SetOptionString(name, value), "option " + name);
        }

        private void ObserveApplicationProperties()
        {
            foreach (var (name, format) in new (string, MpvFormat)[]
            {
                ("duration", MpvFormat.Double), ("time-pos", MpvFormat.Double), ("volume", MpvFormat.Double), ("speed", MpvFormat.Double),
                ("pause", MpvFormat.Flag), ("core-idle", MpvFormat.Flag), ("seeking", MpvFormat.Flag), ("fullscreen", MpvFormat.Flag),
                ("ontop", MpvFormat.Flag), ("metadata", MpvFormat.Node), ("track-list/count", MpvFormat.Int64),
                ("cache-speed", MpvFormat.Int64), ("demuxer-cache-state", MpvFormat.Node),
            }) Check(_core.ObserveProperty(name, format), "observe " + name);
        }

        internal void Load(string video, string audio, string? ass, bool paused = false)
        {
            if (paused) SetPaused(true);
            Check(_core.Command(["loadfile", video, "replace", "0", "audio-file=\"" + audio + "\""]), "loadfile");
            if (ass is null) return;
            var started = Stopwatch.GetTimestamp();
            while (GetNumber("time-pos") is null || (paused ? GetNumber("video-params/w") is null : GetFlag("core-idle") != false))
            {
                if (Failure is { } failure) throw new InvalidOperationException(failure);
                if (Stopwatch.GetElapsedTime(started).TotalSeconds > 20)
                    throw new InvalidOperationException("Playback did not begin before adding the ASS secondary track.");
                Thread.Sleep(20);
            }

            Check(_core.SetPropertyString("secondary-sub-ass-override", "no"), "secondary-sub-ass-override");
            Check(_core.SetPropertyString("secondary-sub-visibility", "yes"), "secondary-sub-visibility");
            Check(_core.Command(["sub-add", ass, "auto", "Bili Danmaku", ""]), "sub-add");
            var count = GetCounter("track-list/count") ?? throw new InvalidOperationException("Subtitle track count was unavailable.");
            string? id = null;
            for (var index = 0; index < count; index++)
            {
                var prefix = "track-list/" + index.ToString(CultureInfo.InvariantCulture) + "/";
                if (GetString(prefix + "type") == "sub" && string.Equals(GetString(prefix + "external-filename"), ass, StringComparison.OrdinalIgnoreCase))
                    id = GetString(prefix + "id");
            }

            if (id is null) throw new InvalidOperationException("The generated ASS track was not found by filename.");
            Check(_core.SetPropertyString("sid", "no"), "sid");
            Check(_core.SetPropertyString("secondary-sid", id), "secondary-sid");
            if (GetString("secondary-sid") != id) throw new InvalidOperationException("The generated ASS was not selected as the secondary subtitle.");
        }

        internal void SetPaused(bool paused) => Check(_core.SetPropertyString("pause", paused ? "yes" : "no"), "pause");

        internal void SeekPaused(double position)
        {
            Check(_core.Command(["seek", position.ToString(CultureInfo.InvariantCulture), "absolute+exact"]), "seek");
            var start = Stopwatch.GetTimestamp();
            while (GetNumber("time-pos") is not { } actual || Math.Abs(actual - position) > 0.05 || GetFlag("seeking") == true)
            {
                if (Stopwatch.GetElapsedTime(start).TotalSeconds > 15) throw new InvalidOperationException("Paused exact seek timed out.");
                Thread.Sleep(20);
            }
        }

        internal void CaptureWindow(string path)
            => Check(_core.Command(["screenshot-to-file", path, "window"]), "warmup screenshot");

        internal PlaybackSample Sample(long origin, PacedUpstream upstream, LoopbackMediaRelay? relay)
            => new(Stopwatch.GetElapsedTime(origin).TotalSeconds, GetNumber("time-pos"), GetNumber("demuxer-cache-duration"),
                _diagnosticCache?.ForwardBytes, _diagnosticCache?.EofCached == true,
                GetFlag("demuxer-cache-idle") == true, GetFlag("core-idle"), GetFlag("paused-for-cache") == true,
                ReadDrops(), GetString("hwdec-current"), GetNumber("estimated-vf-fps"), upstream.VideoServed,
                upstream.AudioServed, relay?.GetStatistics("cpu-video")?.UpstreamBytes ?? 0,
                relay?.GetStatistics("cpu-audio")?.UpstreamBytes ?? 0);

        internal DropCounters ReadDrops() => new(GetCounter("frame-drop-count"), GetCounter("vo-delayed-frame-count"),
            GetCounter("decoder-frame-drop-count"), GetCounter("mistimed-frame-count"));

        public void Dispose() => _client.DisposeAsync().AsTask().GetAwaiter().GetResult();

        private static void Check(MpvError error, string operation)
        {
            if (error != MpvError.Success) throw new InvalidOperationException("mpv " + operation + " failed: " + error);
        }
    }

    private sealed record DropCounters(long? FrameDrop, long? VoDelayed, long? DecoderDrop, long? Mistimed)
    {
        internal DropCounters Minus(DropCounters before)
            => new(FrameDrop - (before.FrameDrop ?? 0), VoDelayed - (before.VoDelayed ?? 0),
                DecoderDrop - (before.DecoderDrop ?? 0), Mistimed - (before.Mistimed ?? 0));
    }

    private sealed record PlaybackSample(double WallSeconds, double? Position, double? ForwardCacheSeconds, long? ForwardBytes,
        bool CacheEof, bool CacheIdle, bool? CoreIdle, bool PausedForCache, DropCounters Drops, string? Hwdec, double? EstimatedFps,
        long UpstreamVideoBytes, long UpstreamAudioBytes, long RelayVideoBytes, long RelayAudioBytes);

    private sealed record CacheDiagnostic(double WallSeconds, int Error, long? ForwardBytes, bool? EofCached, double ReadWallMs);
}
