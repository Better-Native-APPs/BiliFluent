using System.Diagnostics.CodeAnalysis;

namespace Richasy.BiliKernel.Models.Media;

/// <summary>The entitlement needed to play a restricted video.</summary>
public enum PlaybackRestriction
{
    /// <summary>Support for the video's creator.</summary>
    CreatorSupport,
    /// <summary>Purchase of the content.</summary>
    Purchase,
    /// <summary>A Bilibili VIP membership.</summary>
    Vip,
}

/// <summary>A confirmed playback restriction, rather than an unavailable stream or network failure.</summary>
[SuppressMessage("Design", "CA1032:Implement standard exception constructors", Justification = "A confirmed restriction requires an explicit reason.")]
public sealed class PlaybackRestrictionException(PlaybackRestriction restriction)
    : KernelException($"Playback requires {restriction}.")
{
    /// <summary>The confirmed reason playback was denied.</summary>
    public PlaybackRestriction Restriction { get; } = restriction;
}
