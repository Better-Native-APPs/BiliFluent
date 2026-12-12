namespace Richasy.BiliKernel.Bili.User;

/// <summary>A user space protocol failure with a safe diagnostic for display.</summary>
public sealed class UserSpaceProtocolException : Exception
{
    /// <summary>Creates an exception.</summary>
    public UserSpaceProtocolException() { }

    /// <summary>Creates an exception with a safe diagnostic.</summary>
    public UserSpaceProtocolException(string message) : base(message) { }

    /// <summary>Creates an exception with a safe diagnostic and an underlying cause.</summary>
    public UserSpaceProtocolException(string message, Exception innerException) : base(message, innerException) { }

    /// <summary>Creates an exception and classifies whether the response could be verified.</summary>
    public UserSpaceProtocolException(string message, bool isUnavailable) : base(message) => IsUnavailable = isUnavailable;

    /// <summary>Whether request inputs or response data could not be verified, rather than a reported HTTP/API failure.</summary>
    public bool IsUnavailable { get; }
}
