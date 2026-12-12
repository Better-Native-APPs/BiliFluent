// Copyright (c) BiliFluent. All rights reserved.

using System.Collections.Concurrent;
using System.Reflection;
using Richasy.MpvKernel;
using Richasy.MpvKernel.Core;
using Richasy.MpvKernel.Core.Enums;
using static Richasy.MpvKernel.Core.Enums.MpvClientProperties;

namespace BiliFluent.Mpv.RelayCheck;

internal static partial class DisposeChecks
{
    public static async Task RunPlaybackStateChecksAsync(Report report)
    {
        await report.RunAsync("state: flag precedence", () => CheckStatePrecedenceAsync(report));
        await report.RunAsync("state: sample, refresh, EOF and UI presentation ordering", () => CheckStateOrderingAsync(report));
        await report.RunAsync("position: coalescing, seek order and close", () => CheckPositionCoalescingAsync(report));
    }

    private static async Task CheckStatePrecedenceAsync(Report report)
    {
        var flags = new[] { CoreIdle, PausedForCache, Seeking, EofReached, IdleActive };
        var states = new[] { MpvPlayerState.Playing, MpvPlayerState.Buffering, MpvPlayerState.Seeking,
            MpvPlayerState.End, MpvPlayerState.Idle, MpvPlayerState.Paused };
        var read = new List<string>();
        var stop = 0;
        string? unavailable = null;
        await using var client = new MpvClient(new MpvCoreHandle(() => { }), readPlaybackStateFlag: ReadFlag);

        for (stop = 0; stop < states.Length; stop++)
        {
            read.Clear();
            var result = await client.GetPlayerStateAsync();
            report.Check($"state: {states[stop]} follows flag precedence",
                result.IsSuccess && result.Value == states[stop] && read.SequenceEqual(flags.Take(stop + 1)));
        }

        // Idle lookup must still fail rather than inventing Paused/Idle, and keep-open
        // EOF must return End without querying a potentially unavailable idle-active.
        foreach (var flag in flags)
        {
            unavailable = flag;
            read.Clear();
            var result = await client.GetPlayerStateAsync();
            report.Check("state: unavailable " + flag + " propagates native failure", result.IsFailed
                && result.Exception?.Code == MpvError.PropertyUnavailable
                && result.ErrorMessage == $"Mpv | get {flag} failed"
                && read.SequenceEqual(flags.Take(Array.IndexOf(flags, flag) + 1)));
        }

        stop = Array.IndexOf(flags, EofReached);
        read.Clear();
        var eof = await client.GetPlayerStateAsync();
        report.Check("state: keep-open EOF wins over unavailable idle-active", eof.IsSuccess && eof.Value == MpvPlayerState.End
            && read.SequenceEqual(flags.Take(stop + 1)));

        client.EnablePausedAudioOutputRecovery = true;
        client.PreparePausedAudioOutputRecoveryResume();
        var recovery = await client.GetPlayerStateAsync();
        report.Check("state: audio recovery reports buffering before reading flags", recovery.IsSuccess
            && recovery.Value == MpvPlayerState.Buffering && read.Count == stop + 1);

        MpvError ReadFlag(string name, out bool value)
        {
            read.Add(name);
            var index = Array.IndexOf(flags, name);
            value = index == 0 ? stop != 0 : stop <= index;
            return name == unavailable ? MpvError.PropertyUnavailable : MpvError.Success;
        }
    }

    private static async Task CheckStateOrderingAsync(Report report)
    {
        var context = new ManualContext();
        var sampling = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var beforePublish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        using var releasePublish = new ManualResetEventSlim();
        var flagReads = new ConcurrentQueue<string>();
        var coreIdle = true;
        var cacheBuffering = false;
        var coreReads = 0;
        var client = new MpvClient(new MpvCoreHandle(() => { }), readPlaybackStateFlag: ReadFlag);
        typeof(MpvClient).GetProperty(nameof(client.IsInitialized))!.SetValue(client, true);
        client.DataNotify += (_, e) =>
        {
            if (e is not { Id: MpvClientEventId.StateChanged, Data: MpvPlayerState.Paused } || !beforePublish.TrySetResult()) return;
            if (!releasePublish.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException("Paused notification was not released.");
        };
        var player = CreatePlayer(context, client);
        var observations = new List<(MpvPlayerState State, bool Playing, bool Buffering, bool Stopped)>();
        player.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(player.PlaybackState))
                observations.Add((player.PlaybackState, player.IsPlaying, player.IsBuffering, player.IsStopped));
        };

        try
        {
            var paused = NotifyStateAsync();
            await sampling.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Volatile.Write(ref coreIdle, false);
            var refreshed = player.RefreshStatusAsync();
            try
            {
                await refreshed.WaitAsync(TimeSpan.FromMilliseconds(250));
                report.Check("state: a refresh cannot sample past a blocked earlier snapshot", false);
            }
            catch (TimeoutException)
            {
                report.Check("state: a refresh cannot sample past a blocked earlier snapshot", true);
            }
            finally { release.Set(); }

            await refreshed;
            await beforePublish.Task.WaitAsync(TimeSpan.FromSeconds(10));
            report.Check("state: concurrent reads used non-overlapping snapshots",
                flagReads.SequenceEqual([CoreIdle, PausedForCache, Seeking, EofReached, IdleActive, CoreIdle]));
            // Deliver the Paused notification after the newer Playing refresh was applied.
            report.Equal("state: refresh posts exactly once", 1, context.Count);
            context.PumpNewest();
            releasePublish.Set();
            await paused;
            report.Equal("state: delayed Paused notification posts exactly once", 1, context.Count);
            context.PumpNewest();
            report.Check("state: delayed Paused cannot overwrite newer Playing",
                player.PlaybackState == MpvPlayerState.Playing && player.IsPlaying
                && observations.All(entry => entry.State != MpvPlayerState.Paused));

            Volatile.Write(ref coreIdle, true);
            await NotifyStateAsync();
            InvokePlayer(player, "OnFileEnd", client, EventArgs.Empty);
            context.PumpNewest();
            context.PumpNewest();
            report.Check("state: End marker wins over a queued earlier sample", player.PlaybackState == MpvPlayerState.End);

            InvokePlayer(player, "OnFileEnd", client, EventArgs.Empty);
            Volatile.Write(ref coreIdle, false);
            await player.RefreshStatusAsync();
            context.PumpNewest();
            context.PumpNewest();
            report.Check("state: newer refresh wins over queued End marker", player.PlaybackState == MpvPlayerState.Playing);

            Volatile.Write(ref coreIdle, true);
            Volatile.Write(ref cacheBuffering, true);
            player.PresentAudioOutputRecoveryResume();
            context.PumpNewest();
            report.Check("state: local recovery presents Playing and Buffering without a follow-up post",
                player.PlaybackState == MpvPlayerState.Buffering && player.IsPlaying && player.IsBuffering && context.Count == 0);
            await NotifyStateAsync();
            context.PumpNewest();
            report.Check("state: native Buffering clears local intent even when PlaybackState is unchanged",
                player.PlaybackState == MpvPlayerState.Buffering && !player.IsPlaying && player.IsBuffering);

            client.EnablePausedAudioOutputRecovery = true;
            client.PreparePausedAudioOutputRecoveryResume();
            await context.WaitForPostAsync().WaitAsync(TimeSpan.FromSeconds(10));
            client.CancelPendingAudioOutputRecovery();
            await context.WaitForCountAsync(2).WaitAsync(TimeSpan.FromSeconds(10));
            // Exercise stale presentation independently of the sequence check: apply
            // the older post *first*, while it still has a higher sequence than the UI.
            context.PumpOldest();
            report.Check("state: cancelled recovery presentation is rejected before applying", !player.IsPlaying);
            context.PumpNewest();

            report.Check("state: PlaybackState observers always see matching derived properties",
                observations.Contains((MpvPlayerState.Playing, true, false, false))
                && observations.Contains((MpvPlayerState.End, false, false, true))
                && observations.Contains((MpvPlayerState.Buffering, true, true, false))
                && observations.All(entry => entry.State switch
                {
                    MpvPlayerState.Playing => entry is (_, true, false, false),
                    MpvPlayerState.Paused => entry is (_, false, false, false),
                    MpvPlayerState.End => entry is (_, false, false, true),
                    MpvPlayerState.Buffering => entry is (_, true, true, false),
                    _ => false,
                }));
        }
        finally
        {
            release.Set();
            releasePublish.Set();
            await PumpUntilAsync(context, player.DisposeAsync().AsTask());
        }

        Task NotifyStateAsync()
            => (Task)typeof(MpvClient).GetMethod("NotifyPlayerStateAsync", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(client, null)!;

        MpvError ReadFlag(string name, out bool value)
        {
            flagReads.Enqueue(name);
            value = name == CoreIdle ? Volatile.Read(ref coreIdle) : name == PausedForCache && Volatile.Read(ref cacheBuffering);
            if (name == CoreIdle && Interlocked.Increment(ref coreReads) == 1)
            {
                sampling.SetResult();
                if (!release.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException("Blocked playback sample was not released.");
            }

            return MpvError.Success;
        }
    }
}
