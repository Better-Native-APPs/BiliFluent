// Copyright (c) Bili Copilot. All rights reserved.

namespace BiliCopilot.UI.Services.Messages;

/// <summary>A server unread snapshot. Each category contributes exactly once.</summary>
public sealed class UnreadMessageSnapshot
{
    public UnreadMessageSnapshot(int at, int reply, int like, int chat, int system)
    {
        AtCount = Math.Max(0, at);
        ReplyCount = Math.Max(0, reply);
        LikeCount = Math.Max(0, like);
        ChatCount = Math.Max(0, chat);
        SystemCount = Math.Max(0, system);
        Total = (int)Math.Min(int.MaxValue, (long)AtCount + ReplyCount + LikeCount + ChatCount + SystemCount);
    }

    public int AtCount { get; }
    public int ReplyCount { get; }
    public int LikeCount { get; }
    public int ChatCount { get; }
    public int SystemCount { get; }
    public int Total { get; }
}

/// <summary>Untrusted display text only; no HTML, navigation or time conversion.</summary>
public sealed record SystemMessageRow(long? Id, long? Cursor, string? Title, string? Content, string? TimeAt);

public interface IMessageNotificationService
{
    Task<UnreadMessageSnapshot> GetUnreadAsync(CancellationToken cancellationToken);
    Task<IReadOnlyList<SystemMessageRow>> GetSystemMessagesAsync(long? cursor, CancellationToken cancellationToken);
    Task MarkReadAsync(long cursor, CancellationToken cancellationToken);
}

internal sealed class MessageNotificationException : Exception
{
    public MessageNotificationException()
    {
    }

    public MessageNotificationException(string message) : base(message)
    {
    }

    public MessageNotificationException(string message, Exception? innerException) : base(message, innerException)
    {
    }
}
