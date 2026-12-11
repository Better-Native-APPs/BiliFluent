// Copyright (c) BiliFluent. All rights reserved.

namespace Richasy.MpvKernel.Core.Models;

internal readonly record struct MpvPlayerStateSnapshot(
    long StateSequence, long AudioResumePresentationVersion, MpvResult<MpvPlayerState> Result);
