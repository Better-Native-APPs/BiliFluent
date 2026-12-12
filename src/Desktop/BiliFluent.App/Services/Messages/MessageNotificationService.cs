// Copyright (c) Bili Copilot. All rights reserved.

using Richasy.BiliKernel.Bili.User;

namespace BiliCopilot.UI.Services.Messages;

/// <summary>Projects kernel notification results into App notification models.</summary>
public sealed class MessageNotificationService(IMessageNotificationProtocol protocol) : IMessageNotificationService
{
    public Task<UnreadMessageSnapshot> GetUnreadAsync(CancellationToken cancellationToken)
        => ProjectAsync(async () =>
        {
            var counts = await protocol.GetUnreadAsync(cancellationToken).ConfigureAwait(false);
            return new UnreadMessageSnapshot(counts.At, counts.Reply, counts.Like, counts.Chat, counts.System);
        });

    public Task<IReadOnlyList<SystemMessageRow>> GetSystemMessagesAsync(long? cursor, CancellationToken cancellationToken)
        => ProjectAsync<IReadOnlyList<SystemMessageRow>>(async () =>
        {
            var rows = await protocol.GetSystemMessagesAsync(cursor, cancellationToken).ConfigureAwait(false);
            return rows.Select(row => new SystemMessageRow(row.Id, row.Cursor, row.Title, row.Content, row.TimeAt)).ToArray();
        });

    public async Task MarkReadAsync(long cursor, CancellationToken cancellationToken)
    {
        try
        {
            await protocol.MarkReadAsync(cursor, cancellationToken).ConfigureAwait(false);
        }
        catch (MessageNotificationProtocolException ex)
        {
            throw new MessageNotificationException(ex.Message, ex);
        }
    }

    private static async Task<T> ProjectAsync<T>(Func<Task<T>> read)
    {
        try
        {
            return await read().ConfigureAwait(false);
        }
        catch (MessageNotificationProtocolException ex)
        {
            throw new MessageNotificationException(ex.Message, ex);
        }
    }
}
