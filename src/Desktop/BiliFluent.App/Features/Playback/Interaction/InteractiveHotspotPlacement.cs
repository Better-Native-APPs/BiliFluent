// Copyright (c) BiliFluent. All rights reserved.

using System.Globalization;
using Richasy.BiliKernel.Models.Media;

namespace BiliCopilot.UI.Features.Playback.Interaction;

internal readonly record struct HotspotRect(double X, double Y, double Width, double Height)
{
    internal double Right => X + Width;
    internal double Bottom => Y + Height;
}

internal readonly record struct InteractiveHotspot(double X, double Y, double Width, double Height, int? TextAlign);

internal static class InteractiveHotspotPlacement
{
    private const double Padding = 8;
    private const double Gap = 4;

    internal static bool TryGetVideoRect(double viewportWidth, double viewportHeight, InteractiveDimension? dimension, out HotspotRect rect)
    {
        rect = default;
        if (!Positive(viewportWidth) || !Positive(viewportHeight)
            || dimension is null || !Positive(dimension.Width) || !Positive(dimension.Height)
            || Rotation(dimension.Rotate) is not (0 or 90 or 180 or 270)) return false;
        var scaledWidth = dimension.Width * PixelAspect(dimension.Sar);
        var aspect = Rotation(dimension.Rotate) is 90 or 270 ? dimension.Height / scaledWidth : scaledWidth / dimension.Height;
        if (!Positive(aspect)) return false;
        var width = Math.Min(viewportWidth, viewportHeight * aspect);
        var height = Math.Min(viewportHeight, viewportWidth / aspect);
        rect = new((viewportWidth - width) / 2, (viewportHeight - height) / 2, width, height);
        return true;
    }

    internal static bool TryPlace(double viewportWidth, double viewportHeight, InteractiveDimension? dimension,
        IReadOnlyList<InteractiveHotspot> hotspots, out IReadOnlyList<HotspotRect> placements, double topInset = 0, double bottomInset = 0)
    {
        placements = [];
        if (!TryGetVideoRect(viewportWidth, viewportHeight, dimension, out var video)
            || video.Width < 240 || video.Height < 110 || hotspots.Count == 0) return false;

        var top = Math.Max(video.Y, topInset);
        var bottom = Math.Min(video.Bottom, viewportHeight - bottomInset);
        var safe = new HotspotRect(video.X, top, video.Width, bottom - top);
        var rotation = Rotation(dimension!.Rotate);
        var occupied = new List<HotspotRect>(hotspots.Count);
        foreach (var hotspot in hotspots)
        {
            if (!double.IsFinite(hotspot.X) || !double.IsFinite(hotspot.Y)
                || !Positive(hotspot.Width) || !Positive(hotspot.Height)
                || hotspot.Width > safe.Width - 2 * Padding || hotspot.Height > safe.Height - 2 * Padding) return false;
            var u = Math.Clamp(hotspot.X / dimension.Width, 0, 1);
            var v = Math.Clamp(hotspot.Y / dimension.Height, 0, 1);
            (u, v) = rotation switch { 90 => (1 - v, u), 180 => (1 - u, 1 - v), 270 => (v, 1 - u), _ => (u, v) };
            var x = video.X + u * video.Width;
            var y = video.Y + v * video.Height;
            // Stein has left/right anchors as well as centered anchors; the button stays native.
            var offsetX = hotspot.TextAlign switch { 2 => 0, 4 => hotspot.Width, _ => hotspot.Width / 2 };
            var original = Clamp(x - offsetX, y - hotspot.Height / 2, hotspot.Width, hotspot.Height, safe);
            if (!TryNudge(original, safe, occupied, out var placed)) return false;
            occupied.Add(placed);
        }

        placements = occupied;
        return true;
    }

    private static bool TryNudge(HotspotRect original, HotspotRect video, List<HotspotRect> occupied, out HotspotRect result)
    {
        result = original;
        if (!Intersects(original, occupied)) return true;
        var nearest = original;
        var distance = double.PositiveInfinity;
        foreach (var existing in occupied)
        {
            Consider(existing.X - original.Width - Gap, original.Y);
            Consider(existing.Right + Gap, original.Y);
            Consider(original.X, existing.Y - original.Height - Gap);
            Consider(original.X, existing.Bottom + Gap);
        }

        result = nearest;
        return double.IsFinite(distance);

        void Consider(double x, double y)
        {
            var candidate = Clamp(x, y, original.Width, original.Height, video);
            var dx = candidate.X - original.X;
            var dy = candidate.Y - original.Y;
            var score = dx * dx + dy * dy;
            if (score >= distance || Intersects(candidate, occupied)) return;
            distance = score;
            nearest = candidate;
        }
    }

    private static bool Intersects(HotspotRect candidate, List<HotspotRect> occupied)
        => occupied.Any(other => candidate.X < other.Right && candidate.Right > other.X
            && candidate.Y < other.Bottom && candidate.Bottom > other.Y);

    private static HotspotRect Clamp(double x, double y, double width, double height, HotspotRect video)
        => new(Math.Clamp(x, video.X + Padding, video.Right - width - Padding),
            Math.Clamp(y, video.Y + Padding, video.Bottom - height - Padding), width, height);

    private static int Rotation(int angle) => (angle % 360 + 360) % 360;
    private static bool Positive(double number) => double.IsFinite(number) && number > 0;

    private static double PixelAspect(string? ratio)
    {
        if (ratio is null || ratio.IndexOf(':') is not (>= 1 and var separator)) return 1;
        return double.TryParse(ratio.AsSpan(0, separator), NumberStyles.Float, CultureInfo.InvariantCulture, out var x)
            && double.TryParse(ratio.AsSpan(separator + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out var y)
            && Positive(x) && Positive(y) && Positive(x / y) ? x / y : 1;
    }
}
