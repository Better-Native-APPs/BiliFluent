// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.Services.Articles;
using BiliCopilot.UI.ViewModels.View;
using Richasy.BiliKernel;

namespace BiliCopilot.UI.Features.Articles;

internal static class ArticlesServiceCollectionExtensions
{
    internal static IServiceCollection AddArticles(this IServiceCollection services)
        => services.AddArticleDiscoveryService()
            .AddArticleOperationService()
            .AddSingleton<ArticleRawHtmlClient>()
            .AddSingleton<ArticleDetailReader>()
            .AddSingleton<ArticlePartitionPageViewModel>()
            .AddSingleton<ArticleReaderPageViewModel>();
}
