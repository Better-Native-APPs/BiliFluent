using Richasy.BiliKernel.Models.User;

namespace Richasy.BiliKernel.Bili.User;

/// <summary>Official notification and personal-message unread counts, and system notification cursors.</summary>
public interface IMessageNotificationProtocol
{
    /// <summary>Reads both unread endpoints as a single snapshot.</summary>
    Task<MessageUnreadCounts> GetUnreadAsync(CancellationToken cancellationToken);

    /// <summary>Reads a page of system notifications, optionally starting at the supplied cursor.</summary>
    Task<IReadOnlyList<SystemNotification>> GetSystemMessagesAsync(long? cursor, CancellationToken cancellationToken);

    /// <summary>Marks system notifications through the supplied cursor as read.</summary>
    Task MarkReadAsync(long cursor, CancellationToken cancellationToken);
}
