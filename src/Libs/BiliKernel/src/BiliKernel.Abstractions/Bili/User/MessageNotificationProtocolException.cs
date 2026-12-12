namespace Richasy.BiliKernel.Bili.User;

/// <summary>A notification protocol failure with a safe diagnostic for display.</summary>
public sealed class MessageNotificationProtocolException : Exception
{
    /// <summary>Creates an exception.</summary>
    public MessageNotificationProtocolException() { }

    /// <summary>Creates an exception with a safe diagnostic.</summary>
    public MessageNotificationProtocolException(string message) : base(message) { }

    /// <summary>Creates an exception with a safe diagnostic and the underlying cause.</summary>
    public MessageNotificationProtocolException(string message, Exception innerException) : base(message, innerException) { }
}
