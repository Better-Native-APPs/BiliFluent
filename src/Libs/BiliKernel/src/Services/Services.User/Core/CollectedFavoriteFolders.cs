// Copyright (c) BiliFluent. All rights reserved.

namespace Richasy.BiliKernel.Services.User.Core;

internal static class CollectedFavoriteFolders
{
    internal const int PageSize = 20;
    internal const int MaxPages = 50;

    internal static async Task<List<FavoriteListDetail>> ReadAsync(
        Func<int, CancellationToken, Task<FavoriteDetailListResponse?>> fetchPageAsync,
        CancellationToken cancellationToken)
    {
        var folders = new List<FavoriteListDetail>();
        for (var pageNumber = 1; pageNumber <= MaxPages; pageNumber++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var page = await fetchPageAsync(pageNumber, cancellationToken).ConfigureAwait(false)
                ?? throw new KernelException("订阅收藏夹数据为空");
            if (page.List is { } items)
            {
                folders.AddRange(items);
            }

            if (!(page.HasMore ?? (folders.Count < page.Count)))
            {
                return folders;
            }

            if (page.List is not { Count: > 0 })
            {
                throw new KernelException("订阅收藏夹分页未返回数据");
            }
        }

        throw new KernelException("订阅收藏夹超过分页上限");
    }
}
