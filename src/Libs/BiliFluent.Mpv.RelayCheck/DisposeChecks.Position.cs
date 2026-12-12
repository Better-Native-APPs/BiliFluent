// Copyright (c) BiliFluent. All rights reserved.

using Richasy.MpvKernel.Core;
using Richasy.MpvKernel.Core.Enums;
using Richasy.MpvKernel.Core.Models;

namespace BiliFluent.Mpv.RelayCheck;

internal static partial class DisposeChecks
{
    private static async Task CheckPositionCoalescingAsync(Report report)
    {
        var context = new ManualContext();
        var client = new MpvClient(new MpvCoreHandle(() => { }));
        var player = CreatePlayer(context, client);
        var positions = new List<double>();
        var states = new List<(MpvPlayerState, double)>();
        player.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(player.Position)) positions.Add(player.Position);
            if (e.PropertyName == nameof(player.PlaybackState)) states.Add((player.PlaybackState, player.Position));
        };

        await Task.WhenAll(Enumerable.Range(0, 8).Select(worker => Task.Run(() =>
        {
            for (var i = 0; i < 200; i++) Notify(player, MpvClientEventId.PositionChanged, (double)((worker * 200) + i));
        })));
        Notify(player, MpvClientEventId.PositionChanged, 1600d);
        report.Equal("position: concurrent burst queues one UI post", 1, context.Count);
        context.PumpOldest();
        report.Check("position: burst delivers only the last sample", positions.SequenceEqual([1600d]));
        report.Equal("position: settled burst does not repost", 0, context.Count);

        Notify(player, MpvClientEventId.PositionChanged, 1601d);
        NotifyState(MpvPlayerState.Seeking, 1);
        Notify(player, MpvClientEventId.PositionChanged, 100d);
        NotifyState(MpvPlayerState.Playing, 2);
        report.Equal("position: state posts do not multiply pending sample posts", 3, context.Count);
        context.PumpOldest();
        report.Equal("position: a post-seek sample does not overtake Seeking", 1600d, player.Position);
        while (context.Count > 0) context.PumpOldest();
        report.Check("position: Playing sees the seek result before its own presentation",
            states.SequenceEqual([(MpvPlayerState.Seeking, 1600d), (MpvPlayerState.Playing, 100d)]));

        Notify(player, MpvClientEventId.PositionChanged, 130d);
        Notify(player, MpvClientEventId.PositionChanged, 140d);
        var close = player.DisposeAsync().AsTask();
        await context.WaitForCountAsync(2).WaitAsync(TimeSpan.FromSeconds(10));
        context.PumpNewest(); // Terminal state completes without draining the stale position post.
        await close.WaitAsync(TimeSpan.FromSeconds(10));
        var beforeStalePost = positions.Count;
        context.PumpOldest();
        Notify(player, MpvClientEventId.PositionChanged, 150d);
        report.Check("position: closing drops queued and late samples without rearming",
            positions.Count == beforeStalePost && player.Position == 0d && context.Count == 0);

        void NotifyState(MpvPlayerState state, long sequence)
            => InvokePlayer(player, "OnDataNotify", null, new MpvClientNotifyEventArgs(MpvClientEventId.StateChanged, state)
            {
                StateSequence = sequence,
                AudioResumePresentationVersion = client.AudioResumePresentationVersion,
            });
    }
}
