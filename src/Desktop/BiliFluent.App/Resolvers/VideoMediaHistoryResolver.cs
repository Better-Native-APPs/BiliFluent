// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.Models;
using BiliCopilot.UI.Services.WatchRecords;
using BiliCopilot.UI.Toolkits;
using Microsoft.Extensions.Logging;
using Richasy.BiliKernel.Bili.Media;
using Richasy.BiliKernel.Models;
using Richasy.BiliKernel.Models.Media;
using Richasy.MpvKernel.Core.Enums;
using Richasy.MpvKernel.Player;

namespace BiliCopilot.UI.Resolvers;

internal sealed partial class VideoMediaHistoryResolver(IPlayerService playerService, ILogger<VideoMediaHistoryResolver> logger, WatchRecordIndex watchRecords) : IMpvMediaHistoryResolver
{
    private VideoPlayerView _view;
    private VideoPart _part;
    private MediaSnapshot _snapshot;
    private bool _startFromBeginning;

    public void Initialize(VideoPlayerView view, VideoPart part, MediaSnapshot snapshot, bool startFromBeginning = false)
    {
        _view = view;
        _part = part;
        _snapshot = snapshot;
        _startFromBeginning = startFromBeginning;
    }

    public Task<double> GetStartPositionAsync()
    {
        if (_view is null)
        {
            throw new InvalidOperationException("视频信息未初始化.");
        }

        if (_startFromBeginning) return Task.FromResult(0d);

        var cardCid = _snapshot.IsHistoryStartPosition
            ? _snapshot.Video.GetExtensionIfNotNull<long>(VideoExtensionDataId.Cid) : 0;
        return Task.FromResult(ResolveStartPosition(_snapshot.StartPosition, _snapshot.IsHistoryStartPosition,
            cardCid > 0 ? cardCid.ToString(System.Globalization.CultureInfo.InvariantCulture) : null,
            _view.Progress, _part.Identifier.Id, _part.Duration, _view.Information.Duration));
    }

    internal static double ResolveStartPosition(double? startPosition, bool isHistoryFallback, string? cardCid,
        PlayerProgress? progress, string partCid, int partDuration, long? videoDuration)
    {
        var position = 0d;
        if (!isHistoryFallback && startPosition is { } explicitStart)
            position = explicitStart;
        else if (progress is not null && MatchesPart(progress.Cid, partCid)
            && (progress.Status == PlayerProgressStatus.Finish || progress.Progress > 0))
            position = progress.Status == PlayerProgressStatus.Playing ? progress.Progress : 0d;
        else if (isHistoryFallback && MatchesPart(cardCid, partCid))
            position = startPosition ?? 0d;

        var duration = partDuration > 0 ? partDuration : videoDuration ?? 0;
        return !double.IsFinite(position) || position <= 0 || (duration > 0 && position >= duration - 5)
            ? 0d : position;
    }

    private static bool MatchesPart(string? progressCid, string partCid)
        => string.IsNullOrEmpty(progressCid) || progressCid == "0" || progressCid == partCid;

    public async Task SaveHistoryAsync(double position, double duration, MpvPlayerState state, bool isExiting = false)
    {
        var shouldReport = SettingsToolkit.ReadLocalSetting(Models.Constants.SettingNames.ShouldReportProgress, true);
        if (!shouldReport || _snapshot.IsPrivate || position == 0 || state == MpvPlayerState.Paused)
        {
            return;
        }

        // Same position that goes to the server, kept for this run so the dynamic page can mark the video right away.
        watchRecords.RecordPlayback(_view?.Information.Identifier.Id, position, duration > 0 ? duration : _part?.Duration ?? 0);

        try
        {
            var ct = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            await playerService.ReportVideoProgressAsync(_view.Information.Identifier.Id, _part.Identifier.Id, Convert.ToInt32(position), ct.Token);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, $"上报 {_view.Information.Identifier.Id} 进度时失败");
        }
    }
}
