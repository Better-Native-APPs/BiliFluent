// Copyright (c) BiliFluent. All rights reserved.

namespace Richasy.BiliKernel.Models.Media;

/// <summary>The measured loudness and scene targets supplied by playurl.</summary>
public sealed record AudioLoudnessInformation(
    double MeasuredLoudness,
    double MeasuredLra,
    double MeasuredTruePeak,
    double MeasuredThreshold,
    double TargetOffset,
    double TargetLoudness,
    double TargetTruePeak,
    double? NormalTargetLoudness = null,
    double? HighDynamicTargetLoudness = null,
    double? UndersizedTargetLoudness = null);
