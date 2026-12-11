// Copyright (c) BiliFluent. All rights reserved.

using Richasy.BiliKernel.Models.Media;

namespace BiliCopilot.UI.Controls.Core;

internal static class HighEnergyCurveBuilder
{
    private const int MaxPointCount = 160;
    private const double MinimumDuration = 30;

    internal readonly record struct Point(double X, double Y);

    internal readonly record struct Segment(Point Control1, Point Control2, Point End);

    internal static IReadOnlyList<Point> Normalize(VideoHighEnergyCurve? curve, double durationSeconds)
    {
        if (curve is null || !double.IsFinite(durationSeconds) || durationSeconds < MinimumDuration
            || !double.IsFinite(curve.StepSeconds) || curve.StepSeconds <= 0)
        {
            return [];
        }

        var samples = new List<Point>();
        var max = 0d;
        var validCount = 0;
        for (var i = 0; i < curve.Points.Count; i++)
        {
            var time = i * curve.StepSeconds;
            if (!double.IsFinite(time) || time - durationSeconds > curve.StepSeconds) break;
            var value = curve.Points[i];
            if (!double.IsFinite(value) || value < 0) continue;

            validCount++;
            max = Math.Max(max, value);
            var x = Math.Clamp(time / durationSeconds, 0, 1);
            if (samples.Count > 0 && samples[^1].X == x)
            {
                samples[^1] = new Point(x, Math.Max(samples[^1].Y, value));
            }
            else
            {
                samples.Add(new Point(x, value));
            }
        }

        if (validCount < 8 || max <= 0) return [];

        var start = samples[0].X == 0 ? samples[0] : new Point(0, 0);
        var end = samples[^1].X == 1 ? samples[^1] : new Point(1, 0);
        var first = samples[0].X == 0 ? 1 : 0;
        var limit = samples[^1].X == 1 ? samples.Count - 1 : samples.Count;
        var interiorCount = limit - first;
        var bucketCount = Math.Min(interiorCount, MaxPointCount - 2);
        var result = new Point[bucketCount + 2];
        result[0] = Compress(start);
        for (var bucket = 0; bucket < bucketCount; bucket++)
        {
            // Choose the actual peak, including its time, from each disjoint range.
            var from = first + (int)((long)bucket * interiorCount / bucketCount);
            var to = first + (int)((long)(bucket + 1) * interiorCount / bucketCount);
            var peak = samples[from];
            for (var i = from + 1; i < to; i++)
            {
                if (samples[i].Y > peak.Y) peak = samples[i];
            }

            result[bucket + 1] = Compress(peak);
        }

        result[^1] = Compress(end);
        return result;

        Point Compress(Point sample) => new(sample.X, Math.Sqrt(sample.Y / max));
    }

    internal static Segment[] BuildSegments(IReadOnlyList<Point> points, double width, double height)
    {
        if (points.Count < 2 || !double.IsFinite(width) || !double.IsFinite(height) || width <= 0 || height <= 0)
        {
            return [];
        }

        var segments = new Segment[points.Count - 1];
        for (var i = 0; i < segments.Length; i++)
        {
            var a = points[Math.Max(0, i - 1)];
            var b = points[i];
            var c = points[i + 1];
            var d = points[Math.Min(points.Count - 1, i + 2)];
            // Keep the Catmull–Rom handles within their time interval and the vertical drawing area.
            // A cubic Bézier cannot leave the convex hull of its endpoints and handles.
            var c1 = new Point(Math.Clamp(b.X + ((c.X - a.X) / 6), b.X, c.X), Math.Clamp(b.Y + ((c.Y - a.Y) / 6), 0, 1));
            var c2 = new Point(Math.Clamp(c.X - ((d.X - b.X) / 6), b.X, c.X), Math.Clamp(c.Y - ((d.Y - b.Y) / 6), 0, 1));
            if (c1.X > c2.X)
            {
                var middle = (c1.X + c2.X) / 2;
                c1 = c1 with { X = middle };
                c2 = c2 with { X = middle };
            }

            segments[i] = new Segment(Scale(c1), Scale(c2), Scale(c));
        }

        return segments;

        Point Scale(Point point) => new(point.X * width, (1 - point.Y) * height);
    }
}
