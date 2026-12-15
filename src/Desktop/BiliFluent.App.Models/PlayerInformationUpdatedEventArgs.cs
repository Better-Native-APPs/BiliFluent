// Copyright (c) Bili Copilot. All rights reserved.

namespace BiliCopilot.UI.Models;

public sealed class PlayerInformationUpdatedEventArgs(string? title, string? subtitle, object? cover,
    string? artist = null, string? albumTitle = null, IReadOnlyList<string>? genres = null) : EventArgs
{
    public PlayerInformationUpdatedEventArgs(string? title, string? subtitle, object? cover)
        : this(title, subtitle, cover, artist: null)
    {
    }

    public string? Title { get; } = title;

    public string? Subtitle { get; } = subtitle;

    public object? Cover { get; } = cover;

    public string? Artist { get; } = artist;

    public string? AlbumTitle { get; } = albumTitle;

    public IReadOnlyList<string> Genres { get; } = genres ?? [];
}
