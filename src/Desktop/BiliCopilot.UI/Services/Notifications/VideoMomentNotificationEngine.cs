// Copyright (c) BiliFluent. All rights reserved.

using BiliCopilot.UI.Toolkits;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;
using Richasy.BiliKernel.Bili.Moment;
using Richasy.BiliKernel.Models.Media;
using Richasy.BiliKernel.Models.Moment;
using System.Text.Json;

namespace BiliCopilot.UI.Services.Notifications;

internal readonly record struct VideoMomentCheckOutcome(
    bool Completed,
    int NotifiedCount,
    int SeenCount,
    bool WasColdSeed,
    string Reason,
    IReadOnlyList<MomentInformation> LatestMoments);

/// <summary>
/// Shared video-moment notification fetcher and Windows AppNotification sender used by both
/// the foreground timer and the out-of-process COM background task.
/// </summary>
internal static class VideoMomentNotificationEngine
{
    private static readonly TimeSpan MutexTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan FetchTimeout = TimeSpan.FromSeconds(15);

    private static string CheckMutexName => $"Local\\BiliFluent.VideoMomentNotify.{AppChannelIdentity.InstanceKey}";

    public static async Task<VideoMomentCheckOutcome> CheckAndNotifyAsync(
        IMomentDiscoveryService momentService,
        bool ensureManagerRegistered,
        CancellationToken cancellationToken)
    {
        using var mutex = new Mutex(initiallyOwned: false, name: CheckMutexName);
        var acquired = false;
        try
        {
            try
            {
                acquired = mutex.WaitOne(MutexTimeout);
            }
            catch (AbandonedMutexException)
            {
                acquired = true;
            }

            if (!acquired)
            {
                return new VideoMomentCheckOutcome(false, 0, 0, false, "mutex-busy", Array.Empty<MomentInformation>());
            }

            using var fetchCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            fetchCts.CancelAfter(FetchTimeout);

            var response = await momentService.GetVideoMomentsAsync(default, default, fetchCts.Token).ConfigureAwait(false);
            if (response is null || response.Moments.Count == 0)
            {
                return new VideoMomentCheckOutcome(true, 0, 0, false, "no-moments", Array.Empty<MomentInformation>());
            }

            var candidates = ConvertCandidates(response.Moments);
            var seenIds = NotificationLocalSettings.ReadSeenMomentIds();
            var selection = VideoMomentNotificationPolicy.SelectNotifications(candidates, seenIds);

            if (selection.IsColdSeed)
            {
                NotificationLocalSettings.WriteSeenMomentIds(selection.NextSeenIds);
                return new VideoMomentCheckOutcome(true, 0, selection.NextSeenIds.Count, true, "cold-seed", response.Moments);
            }

            var notified = 0;
            if (selection.ToNotify.Count > 0)
            {
                if (ensureManagerRegistered)
                {
                    EnsureAppNotificationManagerRegistered();
                }

                foreach (var item in selection.ToNotify)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (TryShowToast(item))
                    {
                        notified++;
                        if (notified < selection.ToNotify.Count)
                        {
                            await Task.Delay(500, cancellationToken).ConfigureAwait(false);
                        }
                    }
                }
            }

            NotificationLocalSettings.WriteSeenMomentIds(selection.NextSeenIds);
            return new VideoMomentCheckOutcome(
                true,
                notified,
                selection.NextSeenIds.Count,
                false,
                notified > 0 ? "notified" : "up-to-date",
                response.Moments);
        }
        finally
        {
            if (acquired)
            {
                try
                {
                    mutex.ReleaseMutex();
                }
                catch
                {
                    // Ignore mutex release errors on shutdown.
                }
            }
        }
    }

    private static IReadOnlyList<VideoMomentCandidate> ConvertCandidates(IReadOnlyList<MomentInformation> moments)
    {
        var list = new List<VideoMomentCandidate>(moments.Count);
        foreach (var moment in moments)
        {
            if (string.IsNullOrWhiteSpace(moment.Id))
            {
                continue;
            }

            string title;
            string? cover;
            string pageType;
            string arguments;

            if (moment.Data is VideoInformation vinfo)
            {
                title = vinfo.Identifier.Title ?? string.Empty;
                cover = vinfo.Identifier.Cover?.Uri?.ToString();
                pageType = "video";
                arguments = JsonSerializer.Serialize(vinfo.Identifier, GlobalSerializeContext.Default.MediaIdentifier);
            }
            else if (moment.Data is EpisodeInformation einfo)
            {
                title = einfo.Identifier.Title ?? string.Empty;
                cover = einfo.Identifier.Cover?.Uri?.ToString();
                pageType = "episode";
                var hasEpid = einfo.Identifier.Id != "0" && !string.IsNullOrWhiteSpace(einfo.Identifier.Id);
                if (hasEpid)
                {
                    var identifier = new MediaIdentifier(einfo.Identifier.Id, default, default);
                    arguments = JsonSerializer.Serialize(identifier, GlobalSerializeContext.Default.MediaIdentifier);
                }
                else
                {
                    arguments = string.Empty;
                }
            }
            else
            {
                continue;
            }

            var avatar = moment.User?.Avatar?.Uri?.ToString();
            var publisher = moment.User?.Name ?? string.Empty;
            list.Add(new VideoMomentCandidate(moment.Id, title, publisher, cover, avatar, pageType, arguments));
        }

        return list;
    }

    private static void EnsureAppNotificationManagerRegistered()
    {
        try
        {
            AppNotificationManager.Default.Register();
        }
        catch
        {
            // Already registered or unavailable; Show() will surface any real error safely.
        }
    }

    private static bool TryShowToast(VideoMomentCandidate item)
    {
        try
        {
            var builder = new AppNotificationBuilder()
                .AddArgument("page", item.PageType)
                .AddArgument("args", item.Arguments)
                .AddText(item.Title)
                .AddText(item.Publisher);

            if (Uri.TryCreate(item.AvatarUri, UriKind.Absolute, out var avatarUri))
            {
                builder.SetAppLogoOverride(avatarUri, AppNotificationImageCrop.Circle);
            }

            if (Uri.TryCreate(item.CoverUri, UriKind.Absolute, out var coverUri))
            {
                builder.SetHeroImage(coverUri);
            }

            AppNotificationManager.Default.Show(builder.BuildNotification());
            return true;
        }
        catch
        {
            return false;
        }
    }
}
