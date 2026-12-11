// Copyright (c) BiliFluent. All rights reserved.
// Licensed under the MIT License.

namespace Richasy.BiliKernel.Models.Media;

/// <summary>Seek activity sampled at fixed intervals along a video.</summary>
/// <param name="stepSeconds">Interval between adjacent samples, in seconds.</param>
/// <param name="points">Samples in timeline order, with invalid slots represented by NaN.</param>
public sealed class VideoHighEnergyCurve(double stepSeconds, IReadOnlyList<double> points)
{
    /// <summary>Interval between adjacent samples, in seconds.</summary>
    public double StepSeconds { get; } = stepSeconds;

    /// <summary>Samples in timeline order, with invalid slots represented by NaN.</summary>
    public IReadOnlyList<double> Points { get; } = points;
}
