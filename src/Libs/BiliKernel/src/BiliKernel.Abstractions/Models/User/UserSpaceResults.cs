using Richasy.BiliKernel.Models.Media;

namespace Richasy.BiliKernel.Models.User;

/// <summary>Sort order for user space videos.</summary>
public enum SpaceVideoOrder
{
    /// <summary>Newest first.</summary>
    Latest,
    /// <summary>Most plays first.</summary>
    MostPlayed,
    /// <summary>Most favorites first.</summary>
    MostFavorited,
}

/// <summary>Filter for user space opus posts.</summary>
public enum SpaceOpusFilter
{
    /// <summary>All posts.</summary>
    All,
    /// <summary>Articles only.</summary>
    Article,
    /// <summary>Dynamics only.</summary>
    Dynamic,
}

/// <summary>Server collection kind.</summary>
public enum SpaceCollectionKind
{
    /// <summary>A season.</summary>
    Season,
    /// <summary>A series.</summary>
    Series,
}

/// <summary>Source of a featured video, if applicable.</summary>
public enum SpaceFeaturedKind
{
    /// <summary>A regular video.</summary>
    None,
    /// <summary>The pinned video.</summary>
    Top,
    /// <summary>A featured work.</summary>
    Masterpiece,
}

/// <summary>A user space page and its continuation.</summary>
public sealed class SpacePage<T>(IReadOnlyList<T> items, bool hasMore, int nextPage = 1, string? nextOffset = null)
{
    /// <summary>Page items.</summary>
    public IReadOnlyList<T> Items { get; } = items;

    /// <summary>Whether the endpoint reports more items.</summary>
    public bool HasMore { get; } = hasMore;

    /// <summary>Next page for numbered endpoints.</summary>
    public int NextPage { get; } = nextPage;

    /// <summary>Next server offset for cursor-based endpoints.</summary>
    public string? NextOffset { get; } = nextOffset;
}

/// <summary>A video returned by a user space endpoint.</summary>
public sealed class SpaceVideo(VideoInformation video, string? reason, SpaceFeaturedKind featuredKind)
{
    /// <summary>Parsed video information.</summary>
    public VideoInformation Video { get; } = video;

    /// <summary>Optional server-provided featured reason.</summary>
    public string? Reason { get; } = reason;

    /// <summary>Source of a featured video, if applicable.</summary>
    public SpaceFeaturedKind FeaturedKind { get; } = featuredKind;
}

/// <summary>An opus submission; its opus and article identities are distinct.</summary>
public sealed class SpaceOpus(string id, string? content, Uri? cover, Uri? originalUri, string? likeText, string? viewText, string? articleId)
{
    /// <summary>Opus identity.</summary>
    public string Id { get; } = id;

    /// <summary>Post summary.</summary>
    public string? Content { get; } = content;

    /// <summary>Optional cover URL.</summary>
    public Uri? Cover { get; } = cover;

    /// <summary>Verified original URL, if available.</summary>
    public Uri? OriginalUri { get; } = originalUri;

    /// <summary>Server-formatted like count.</summary>
    public string? LikeText { get; } = likeText;

    /// <summary>Server-formatted view count.</summary>
    public string? ViewText { get; } = viewText;

    /// <summary>Article identity only when established by a verified article URL.</summary>
    public string? ArticleId { get; } = articleId;
}

/// <summary>An audio submission with its official URL.</summary>
public sealed class SpaceAudio(string id, Uri originalUri)
{
    /// <summary>Audio identity.</summary>
    public string Id { get; } = id;

    /// <summary>Official audio URL.</summary>
    public Uri OriginalUri { get; } = originalUri;
}

/// <summary>A season or series owned by the user.</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1711", Justification = "Collection is the remote domain object, not a CLR collection contract.")]
public sealed class SpaceCollection(SpaceCollectionKind kind, string id, string ownerId, string? name, Uri? cover, long? count)
{
    /// <summary>Season or series.</summary>
    public SpaceCollectionKind Kind { get; } = kind;

    /// <summary>Collection identity.</summary>
    public string Id { get; } = id;

    /// <summary>Verified owner identity.</summary>
    public string OwnerId { get; } = ownerId;

    /// <summary>Collection name.</summary>
    public string? Name { get; } = name;

    /// <summary>Optional cover URL.</summary>
    public Uri? Cover { get; } = cover;

    /// <summary>Reported video count, when available.</summary>
    public long? Count { get; } = count;
}
