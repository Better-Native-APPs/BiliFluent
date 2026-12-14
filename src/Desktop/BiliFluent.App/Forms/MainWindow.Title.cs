// Copyright (c) BiliFluent. All rights reserved.

using BiliCopilot.UI.ViewModels.Core;
using BiliCopilot.UI.ViewModels.View;
using System.ComponentModel;

namespace BiliCopilot.UI.Forms;

public sealed partial class MainWindow
{
    private PlayerViewModel? _windowTitlePlayer;
    private ArticleReaderPageViewModel? _windowTitleArticle;

    private void InitializeNativeWindowTitle()
    {
        RootLayout.NavigationActivationScope.ActivationChanged += OnWindowTitleContextChanged;
        RefreshNativeWindowTitle();
    }

    private void ObserveEmbeddedWindowTitle(PlayerViewModel player)
    {
        if (_windowTitlePlayer is { } previous) previous.PropertyChanged -= OnWindowTitlePlayerChanged;
        _windowTitlePlayer = player;
        player.PropertyChanged += OnWindowTitlePlayerChanged;
        RefreshNativeWindowTitle();
    }

    private void ReleaseEmbeddedWindowTitle(PlayerViewModel expectedPlayer)
    {
        if (!ReferenceEquals(_windowTitlePlayer, expectedPlayer)) return;
        expectedPlayer.PropertyChanged -= OnWindowTitlePlayerChanged;
        _windowTitlePlayer = null;
        RefreshNativeWindowTitle();
    }

    private void OnWindowTitlePlayerChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is null or "" or nameof(PlayerViewModel.NativeContentTitle))
            RefreshNativeWindowTitle();
    }

    private void OnWindowTitleArticleChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is null or "" or nameof(ArticleReaderPageViewModel.Title) or nameof(ArticleReaderPageViewModel.Content))
            RefreshNativeWindowTitle();
    }

    private void OnWindowTitleContextChanged(object? sender, EventArgs args) => RefreshNativeWindowTitle();

    private void RefreshNativeWindowTitle()
    {
        var article = RootLayout.ActiveArticleReader;
        if (!ReferenceEquals(article, _windowTitleArticle))
        {
            if (_windowTitleArticle is { } previous) previous.PropertyChanged -= OnWindowTitleArticleChanged;
            _windowTitleArticle = article;
            if (article is not null) article.PropertyChanged += OnWindowTitleArticleChanged;
        }
        var articleTitle = article?.Content?.Identifier.Title;
        var contentTitle = RootLayout.ActiveEmbeddedPlayer is { } player
            ? player.NativeContentTitle : string.IsNullOrWhiteSpace(articleTitle) ? article?.Title : articleTitle;
        var title = WindowTitlePolicy.Format(contentTitle);
        if (Title != title) Title = title;
    }

    private void ReleaseNativeWindowTitle()
    {
        if (_windowTitlePlayer is { } player) player.PropertyChanged -= OnWindowTitlePlayerChanged;
        _windowTitlePlayer = null;
        if (_windowTitleArticle is { } article) article.PropertyChanged -= OnWindowTitleArticleChanged;
        _windowTitleArticle = null;
        RootLayout.NavigationActivationScope.ActivationChanged -= OnWindowTitleContextChanged;
    }
}
