using Richasy.BiliKernel.Models.Article;

namespace Richasy.BiliKernel.Bili.Article;

/// <summary>Reads authenticated metadata independently of article body retrieval.</summary>
public interface IArticleMetadataService
{
    /// <summary>Gets metadata, verifying the author against the caller's body projection.</summary>
    /// <param name="articleId">Article ID.</param>
    /// <param name="expectedAuthorId">Author ID established by the body.</param>
    /// <param name="readCache">Optional lookup keyed by article, author, and a digest of this request's authorization.</param>
    /// <param name="writeCache">Optional callback for a successful cache miss, with the same opaque key.</param>
    /// <param name="cancellationToken">Caller cancellation.</param>
    Task<ArticleMetadata> GetMetadataAsync(string articleId, string expectedAuthorId,
        Func<string, ArticleMetadata?>? readCache = null, Action<string, ArticleMetadata>? writeCache = null,
        CancellationToken cancellationToken = default);
}
