namespace Richasy.BiliKernel.Models.User;

/// <summary>System notification data with untrusted display text.</summary>
public sealed class SystemNotification(long? id, long? cursor, string? title, string? content, string? timeAt)
{
    /// <summary>Notification identifier.</summary>
    public long? Id { get; } = id;

    /// <summary>Server cursor for pagination and marking notifications read.</summary>
    public long? Cursor { get; } = cursor;

    /// <summary>Notification title.</summary>
    public string? Title { get; } = title;

    /// <summary>Notification body projected as text; no HTML or URL decoding has been applied.</summary>
    public string? Content { get; } = content;

    /// <summary>Timestamp text as supplied by the endpoint.</summary>
    public string? TimeAt { get; } = timeAt;
}
