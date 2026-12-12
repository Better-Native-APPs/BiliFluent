using Richasy.BiliKernel.Models.Moment;
using Richasy.BiliKernel.Models.User;

namespace Richasy.BiliKernel.Bili.User;

/// <summary>Official read-only user space operations, with server pagination.</summary>
public interface IUserSpaceProtocol
{
    /// <summary>Reads the IP location tag from the app-space endpoint.</summary>
    Task<string?> GetIpLocationAsync(string mid, CancellationToken token);

    /// <summary>Reads the pinned video or featured works, according to the follow state supplied by the caller.</summary>
    Task<IReadOnlyList<SpaceVideo>> GetFeaturedAsync(string mid, bool followed, CancellationToken token);

    /// <summary>Reads a numbered page of videos.</summary>
    Task<SpacePage<SpaceVideo>> GetVideosAsync(string mid, SpaceVideoOrder order, int page, CancellationToken token);

    /// <summary>Reads a page of opus posts starting at the optional server offset.</summary>
    Task<SpacePage<SpaceOpus>> GetOpusAsync(string mid, SpaceOpusFilter filter, string? offset, CancellationToken token);

    /// <summary>Reads a numbered page of audio submissions.</summary>
    Task<SpacePage<SpaceAudio>> GetAudioAsync(string mid, int page, CancellationToken token);

    /// <summary>Reads a numbered page of seasons and series.</summary>
    Task<SpacePage<SpaceCollection>> GetCollectionsAsync(string mid, int page, CancellationToken token);

    /// <summary>Reads a numbered page of video archives for a season or series.</summary>
    Task<SpacePage<SpaceVideo>> GetCollectionVideosAsync(SpaceCollectionKind kind, string ownerId, string id, int page, CancellationToken token);

    /// <summary>Reads the dynamic explicitly marked as pinned, if present.</summary>
    Task<MomentInformation?> GetPinnedDynamicAsync(string mid, CancellationToken token);
}
