namespace Richasy.BiliKernel.Models.User;

/// <summary>Unread counts from the notification feed and personal-message endpoints.</summary>
public sealed class MessageUnreadCounts(int at, int reply, int like, int chat, int system)
{
    /// <summary>Mentions.</summary>
    public int At { get; } = at;

    /// <summary>Replies.</summary>
    public int Reply { get; } = reply;

    /// <summary>Likes.</summary>
    public int Like { get; } = like;

    /// <summary>Personal messages, excluding non-chat counters.</summary>
    public int Chat { get; } = chat;

    /// <summary>System notifications.</summary>
    public int System { get; } = system;
}
