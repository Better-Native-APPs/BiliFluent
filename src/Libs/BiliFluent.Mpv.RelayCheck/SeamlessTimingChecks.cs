// Copyright (c) BiliFluent. All rights reserved.

using System.Buffers.Binary;
using Richasy.MpvKernel.Dash;
using Richasy.MpvKernel.Player;
using Richasy.MpvKernel.Relay;

namespace BiliFluent.Mpv.RelayCheck;

internal static class SeamlessTimingChecks
{
    public static void Run(Report report)
    {
        var index = MakeIndex(10_000_000);
        report.Equal("seamless lead: no estimate retains fixed lead", 1, Find(index));
        foreach (var invalid in new[] { 0d, -1d, double.NaN, double.PositiveInfinity })
            report.Equal("seamless lead: unusable estimate retains fixed lead", 1, Find(index, invalid));
        report.Equal("seamless lead: 20 MB at 80 Mbps needs four seconds", 2, Find(index, 10_000_000));
        report.Equal("seamless lead: 20 MB at 160 Mbps still needs four seconds", 2, Find(index, 20_000_000));
        report.Equal("seamless lead: exact transfer lead fits next boundary", 1, Find(index, 30_000_000));
        report.Equal("seamless lead: head bytes count toward transfer", 3, Find(index, 10_000_000, headBytes: 1_000_000));
        report.Equal("seamless lead: transfer time scales with playback speed", 5, Find(index, 10_000_000, speed: 2));
        report.Equal("seamless lead: slow playback uses wall time", 2, Find(index, 5_000_000, speed: 0.5));
        report.Equal("seamless lead: no boundary within 15 seconds fails", -1, Find(index, 1_000_000));
        report.Equal("seamless lead: insufficient preparation budget fails", -1, Find(index, 10_000_000, preparationSeconds: 3.9));
        report.Equal("seamless lead: exact preparation budget is allowed", 2, Find(index, 10_000_000, preparationSeconds: 4));
        report.Equal("seamless lead: no estimate retains distant boundary", 0, Find(MakeIndex(10_000_000, start: 20)));
        report.Equal("seamless lead: estimate rejects distant boundary", -1, Find(MakeIndex(10_000_000, start: 20), 10_000_000));
        report.Equal("seamless lead: candidate sizes are evaluated individually", 4, Find(MakeIndex(40_000_000, smallFrom: 4), 10_000_000));
        report.Equal("seamless lead: non-keyframe boundary is skipped", 3, Find(MakeIndex(10_000_000, nonKeyframe: 2), 10_000_000));
        report.Equal("seamless lead: final boundary needs only remaining fragment", 11,
            MpvPlayer.FindSeamlessVideoFragment(index, 19, 1, 10_000_000));
        report.Equal("seamless lead: end of media has no future boundary", -1,
            MpvPlayer.FindSeamlessVideoFragment(index, 22, 1, 10_000_000));
        CheckThroughputEstimates(report, index);
    }

    private static void CheckThroughputEstimates(Report report, DashIndex index)
    {
        var now = new DateTimeOffset(2026, 11, 23, 0, 0, 0, TimeSpan.Zero);
        RelayThroughputObservation Observation(double rate, double age = 0, bool networkLimited = true)
            => new(rate, 2 * 1024 * 1024, TimeSpan.FromMilliseconds(50), TimeSpan.Zero,
                networkLimited, 1, now - TimeSpan.FromSeconds(age));
        double? Estimate(RelayThroughputObservation? prefetch, RelayThroughputObservation? current)
            => MpvPlayer.EstimateSeamlessThroughput(prefetch, current, now);

        report.Equal<double?>("seamless estimate: no observations", null, Estimate(null, null));
        report.Equal<double?>("seamless estimate: fresh prefetch alone", 2_000_000, Estimate(Observation(2_000_000), null));
        report.Equal<double?>("seamless estimate: fresh current alone", 3_000_000, Estimate(null, Observation(3_000_000)));
        report.Equal<double?>("seamless estimate: exactly thirty seconds stays fresh", 2_000_000, Estimate(Observation(2_000_000, 30), null));
        report.Equal<double?>("seamless estimate: beyond thirty seconds is stale", null, Estimate(Observation(2_000_000, 30.000001), null));
        report.Equal<double?>("seamless estimate: stale current is ignored", null, Estimate(null, Observation(2_000_000, 31)));
        report.Equal<double?>("seamless estimate: two stale readings give no estimate", null, Estimate(Observation(2_000_000, 31), Observation(3_000_000, 60)));
        report.Equal<double?>("seamless estimate: future timestamp is ignored", null, Estimate(Observation(2_000_000, -1), null));
        report.Equal<double?>("seamless estimate: fresh current replaces stale prefetch", 3_000_000, Estimate(Observation(20_000_000, 31), Observation(3_000_000)));
        report.Equal<double?>("seamless estimate: fresh prefetch replaces stale current", 2_000_000, Estimate(Observation(2_000_000), Observation(30_000_000, 31)));
        report.Equal<double?>("seamless estimate: larger current wins", 30_000_000, Estimate(Observation(2_000_000), Observation(30_000_000)));
        report.Equal<double?>("seamless estimate: larger prefetch wins", 20_000_000, Estimate(Observation(20_000_000), Observation(3_000_000)));
        report.Equal<double?>("seamless estimate: higher floor beats short network-limited reading", 30_000_000,
            Estimate(Observation(2_000_000), Observation(30_000_000, networkLimited: false)));
        report.Equal<double?>("seamless estimate: higher prefetch floor remains usable", 20_000_000,
            Estimate(Observation(20_000_000, networkLimited: false), Observation(3_000_000)));
        foreach (var invalid in new[] { 0d, -1d, double.NaN, double.PositiveInfinity })
            report.Equal<double?>("seamless estimate: invalid rate cannot mask valid alternative", 3_000_000,
                Estimate(Observation(invalid), Observation(3_000_000)));
        report.Equal("seamless estimate: stale low rate restores original fixed lead", 1, Find(index, Estimate(Observation(1, 31), null)));
        report.Equal("seamless estimate: larger fresh evidence avoids false missed boundary", 1,
            Find(index, Estimate(Observation(1), Observation(30_000_000))));
    }

    private static int Find(DashIndex index, double? rate = null, long headBytes = 0, double speed = 1, double preparationSeconds = 20)
        => MpvPlayer.FindSeamlessVideoFragment(index, 0, speed, rate, headBytes, preparationSeconds);

    private static DashIndex MakeIndex(uint size, uint start = 0, int smallFrom = int.MaxValue, int nonKeyframe = -1)
    {
        const int count = 12;
        var head = new byte[16 + 40 + (12 * count)];
        var box = head.AsSpan(16);
        BinaryPrimitives.WriteUInt32BigEndian(box, (uint)box.Length);
        "sidx"u8.CopyTo(box[4..]);
        box[8] = 1;
        BinaryPrimitives.WriteUInt32BigEndian(box[16..], 1);
        BinaryPrimitives.WriteUInt64BigEndian(box[20..], start);
        BinaryPrimitives.WriteUInt16BigEndian(box[38..], count);
        for (var i = 0; i < count; i++)
        {
            var entry = box[(40 + (12 * i))..];
            BinaryPrimitives.WriteUInt32BigEndian(entry, i >= smallFrom ? 1_000_000U : size);
            BinaryPrimitives.WriteUInt32BigEndian(entry[4..], 2);
            BinaryPrimitives.WriteUInt32BigEndian(entry[8..], i == nonKeyframe ? 0U : 0x90000000);
        }

        return DashIndex.Parse(head, new(0, 15), new(16, head.Length - 1));
    }
}
