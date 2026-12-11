// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.Diagnostics;
using BiliCopilot.UI.Models.Constants;
using System.Globalization;

namespace BiliCopilot.UI.ViewModels.Core;

public sealed partial class PlayerViewModel
{
    private string? _telemetryHwdec;
    private string? _telemetryVo;
    private string? _telemetryProfile;

    private void RecordTelemetryPlaybackConfig(PreferDecodeType decodeType, string? configPath, bool useFastProfile)
    {
        var isCustom = decodeType == PreferDecodeType.Custom && !string.IsNullOrEmpty(configPath);
        _telemetryVo = isCustom ? "custom" : "gpu-next";
        _telemetryHwdec = decodeType switch
        {
            PreferDecodeType.Auto => "auto",
            PreferDecodeType.D3D11 => "d3d11va",
            PreferDecodeType.D3D12 => "d3d12va-copy",
            PreferDecodeType.NVDEC => "nvdec",
            PreferDecodeType.Vulkan => "vulkan",
            PreferDecodeType.Software => "no",
            PreferDecodeType.Custom => "custom",
            _ => "auto",
        };
        _telemetryProfile = isCustom ? "custom" : (useFastProfile ? "fast" : "default");
        SyncTelemetryPlaybackContext();
    }

    private void SyncTelemetryPlaybackContext()
    {
        var snapshot = _snapshot;
        if (snapshot is null)
        {
            return;
        }

        var mediaKind = snapshot.Type switch
        {
            BiliMediaType.Video => "video",
            BiliMediaType.Pgc => "pgc",
            BiliMediaType.Live => "live",
            _ => null,
        };

        var publicMediaId = ResolveTelemetryPublicMediaId();
        var qualityValue = IsLiveMedia
            ? (SelectedLiveSource?.Data.Quality ?? snapshot.PreferQuality)
            : (SelectedSource?.Data.Quality ?? snapshot.PreferQuality);
        var quality = qualityValue is > 0
            ? qualityValue.Value.ToString(CultureInfo.InvariantCulture)
            : (IsQualityAuto ? "auto" : null);

        var danmakuEngine = PlaybackStutterDiagnostics.RendererName(Danmaku.ActiveDanmakuRenderer);
        bool? relayOn = IsLiveMedia ? false : Player?.WillRelayNextOnDemandLoad();

        ErrorTelemetryContext.RecordActivePlayback(
            mediaKind: mediaKind,
            publicMediaId: publicMediaId,
            quality: quality,
            hwdec: _telemetryHwdec,
            vo: _telemetryVo,
            profile: _telemetryProfile,
            danmakuEngine: danmakuEngine,
            relayOn: relayOn);
    }

    private string? ResolveTelemetryPublicMediaId()
    {
        var snapshot = _snapshot;
        if (snapshot is null)
        {
            return null;
        }

        switch (snapshot.Type)
        {
            case BiliMediaType.Video:
                {
                    var bvid = (Connector as VideoConnectorViewModel)?.BvId ?? snapshot.Video?.BvId;
                    if (!string.IsNullOrWhiteSpace(bvid))
                    {
                        var validBv = ErrorTelemetryContext.ValidatePublicMediaId(bvid);
                        if (validBv is not null)
                        {
                            return validBv;
                        }
                    }

                    var avid = (Connector as VideoConnectorViewModel)?.AvId ?? snapshot.Video?.Identifier.Id;
                    if (!string.IsNullOrWhiteSpace(avid))
                    {
                        var trimmedAv = avid.Trim();
                        var candidate = trimmedAv.StartsWith("av", StringComparison.OrdinalIgnoreCase)
                            ? "av" + trimmedAv[2..]
                            : "av" + trimmedAv;
                        return ErrorTelemetryContext.ValidatePublicMediaId(candidate);
                    }

                    return null;
                }
            case BiliMediaType.Pgc:
                {
                    var epId = (Connector as PgcConnectorViewModel)?.EpisodeId ?? snapshot.Episode?.Identifier.Id;
                    if (!string.IsNullOrWhiteSpace(epId))
                    {
                        var trimmedEp = epId.Trim();
                        var candidate = trimmedEp.StartsWith("ep", StringComparison.OrdinalIgnoreCase)
                            ? "ep" + trimmedEp[2..]
                            : "ep" + trimmedEp;
                        var validEp = ErrorTelemetryContext.ValidatePublicMediaId(candidate);
                        if (validEp is not null)
                        {
                            return validEp;
                        }
                    }

                    var ssId = (Connector as PgcConnectorViewModel)?.SeasonId ?? snapshot.Season?.Identifier.Id;
                    if (!string.IsNullOrWhiteSpace(ssId))
                    {
                        var trimmedSs = ssId.Trim();
                        var candidate = trimmedSs.StartsWith("ss", StringComparison.OrdinalIgnoreCase)
                            ? "ss" + trimmedSs[2..]
                            : "ss" + trimmedSs;
                        return ErrorTelemetryContext.ValidatePublicMediaId(candidate);
                    }

                    return null;
                }
            case BiliMediaType.Live:
                {
                    if (_liveCanonicalRoom is > 0)
                    {
                        return ErrorTelemetryContext.ValidatePublicMediaId(
                            string.Create(CultureInfo.InvariantCulture, $"live:{_liveCanonicalRoom.Value}"));
                    }

                    var roomId = snapshot.Live?.Identifier.Id;
                    if (!string.IsNullOrWhiteSpace(roomId))
                    {
                        var trimmedRoom = roomId.Trim();
                        var candidate = trimmedRoom.StartsWith("live:", StringComparison.OrdinalIgnoreCase)
                            ? "live:" + trimmedRoom[5..]
                            : "live:" + trimmedRoom;
                        return ErrorTelemetryContext.ValidatePublicMediaId(candidate);
                    }

                    return null;
                }
            default:
                return null;
        }
    }
}
