// Copyright (c) Bili Copilot. All rights reserved.

using Richasy.BiliKernel.Bili.User;
using Richasy.BiliKernel.Models.Moment;
using Richasy.BiliKernel.Models.User;
using System.Globalization;

namespace BiliCopilot.UI.Services.UserSpace;

/// <summary>Projects official user space results into the App's existing models and load states.</summary>
public sealed class UserSpaceService(IUserSpaceProtocol protocol) : IDisposable
{
    private bool _disposed;

    public Task<string?> GetIpLocationAsync(string mid, CancellationToken token)
        => ReadAsync(() => protocol.GetIpLocationAsync(mid, token));

    public Task<MomentInformation?> GetPinnedDynamicAsync(string mid, CancellationToken token)
        => ReadAsync(() => protocol.GetPinnedDynamicAsync(mid, token));

    public Task<IReadOnlyList<UserSpaceVideoRow>> GetFeaturedAsync(string mid, bool followed, CancellationToken token)
        => ReadAsync<IReadOnlyList<UserSpaceVideoRow>>(async () =>
            (await protocol.GetFeaturedAsync(mid, followed, token).ConfigureAwait(false)).Select(ToVideoRow).ToArray());

    public Task<UserSpacePage<UserSpaceVideoRow>> GetVideosAsync(string mid, UserVideoOrder order, int page, CancellationToken token)
        => ReadPageAsync(() => protocol.GetVideosAsync(mid, (SpaceVideoOrder)order, page, token), ToVideoRow);

    public Task<UserSpacePage<UserSpaceOpusRow>> GetOpusAsync(string mid, UserOpusFilter filter, string? offset, CancellationToken token)
        => ReadPageAsync(() => protocol.GetOpusAsync(mid, (SpaceOpusFilter)filter, offset, token),
            row => new UserSpaceOpusRow(row.Id, row.Content, row.Cover, row.OriginalUri, row.LikeText, row.ViewText) { ArticleId = row.ArticleId });

    public Task<UserSpacePage<UserSpaceAudioRow>> GetAudioAsync(string mid, int page, CancellationToken token)
        => ReadPageAsync(() => protocol.GetAudioAsync(mid, page, token), row => new UserSpaceAudioRow(row.Id, row.OriginalUri));

    public Task<UserSpacePage<UserSpaceCollection>> GetCollectionsAsync(string mid, int page, CancellationToken token)
        => ReadPageAsync(() => protocol.GetCollectionsAsync(mid, page, token),
            row => new UserSpaceCollection((UserCollectionKind)row.Kind, row.Id, row.OwnerId, row.Name, row.Cover, row.Count));

    public Task<UserSpacePage<UserSpaceVideoRow>> GetCollectionVideosAsync(UserSpaceCollection group, int page, CancellationToken token)
        => ReadPageAsync(() => protocol.GetCollectionVideosAsync((SpaceCollectionKind)group.Kind, group.OwnerId, group.Id, page, token), ToVideoRow);

    internal static string Id(string? id) => ulong.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0
        && id == n.ToString(CultureInfo.InvariantCulture) ? id! : throw Schema();

    internal static UserSpaceDataException Schema() => new(UserSpaceLoadState.Unavailable, "当前主页数据无法确认，请稍后重试或打开原页面。");

    // The dependency container owns the shared kernel transport.
    public void Dispose() => _disposed = true;

    private async Task<T> ReadAsync<T>(Func<Task<T>> read)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        try
        {
            return await read().ConfigureAwait(false);
        }
        catch (UserSpaceProtocolException ex)
        {
            throw new UserSpaceDataException(ex.IsUnavailable ? UserSpaceLoadState.Unavailable : UserSpaceLoadState.Error, ex.Message);
        }
    }

    private Task<UserSpacePage<TResult>> ReadPageAsync<TSource, TResult>(Func<Task<SpacePage<TSource>>> read, Func<TSource, TResult> project)
        => ReadAsync(async () =>
        {
            var page = await read().ConfigureAwait(false);
            return new UserSpacePage<TResult>(page.Items.Select(project).ToArray(), page.HasMore, page.NextPage, page.NextOffset);
        });

    private static UserSpaceVideoRow ToVideoRow(SpaceVideo row)
        => new(row.Video, row.Reason) { FeaturedKind = (UserSpaceFeaturedKind)row.FeaturedKind };
}
