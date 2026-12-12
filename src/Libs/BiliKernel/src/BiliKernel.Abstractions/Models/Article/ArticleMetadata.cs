namespace Richasy.BiliKernel.Models.Article;

/// <summary>Article interaction state and counters from the official viewinfo endpoint.</summary>
public sealed class ArticleMetadata(bool isLiked, bool isFavorite, bool isFollowing,
    int? views, int? favorites, int? likes, int? replies, int? shares, int? coins)
{
    /// <summary>Whether the authenticated viewer liked the article.</summary>
    public bool IsLiked { get; } = isLiked;

    /// <summary>Whether the authenticated viewer favorited the article.</summary>
    public bool IsFavorite { get; } = isFavorite;

    /// <summary>Whether the authenticated viewer follows the author.</summary>
    public bool IsFollowing { get; } = isFollowing;

    /// <summary>Reported view count, if present.</summary>
    public int? Views { get; } = views;

    /// <summary>Reported favorite count, if present.</summary>
    public int? Favorites { get; } = favorites;

    /// <summary>Reported like count, if present.</summary>
    public int? Likes { get; } = likes;

    /// <summary>Reported reply count, if present.</summary>
    public int? Replies { get; } = replies;

    /// <summary>Reported share count, if present.</summary>
    public int? Shares { get; } = shares;

    /// <summary>Reported coin count, if present.</summary>
    public int? Coins { get; } = coins;
}
