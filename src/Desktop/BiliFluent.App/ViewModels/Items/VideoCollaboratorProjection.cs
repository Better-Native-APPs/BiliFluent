// Copyright (c) Bili Copilot. All rights reserved.

using Richasy.BiliKernel.Models.Media;
using Richasy.BiliKernel.Models.User;

namespace BiliCopilot.UI.ViewModels.Items;

/// <summary>
/// Pure projection entry for a creator participating in a joint-submission video.
/// </summary>
internal sealed record VideoCollaboratorEntry(
    PublisherProfile Profile,
    string? Role,
    bool IsPrimary,
    bool IsSelf,
    bool HasKnownFollowState,
    bool IsFollow);

/// <summary>
/// Projects a <see cref="VideoPlayerView"/> into an ordered, deduplicated collaborator list.
/// </summary>
internal static class VideoCollaboratorProjection
{
    private const string DefaultSdkRoleSentinel = "Publisher";

    public static bool IsFollowedRelation(UserRelationStatus status)
        => status is UserRelationStatus.Following
            or UserRelationStatus.Friends
            or UserRelationStatus.SpeciallyFollowed;

    public static IReadOnlyList<VideoCollaboratorEntry> Build(
        VideoPlayerView? view,
        string? currentUserId,
        string? defaultPrimaryRole)
    {
        if (view?.Information is null)
        {
            return Array.Empty<VideoCollaboratorEntry>();
        }

        var info = view.Information;
        var rawCollaborators = info.Collaborators;
        if (rawCollaborators is null || rawCollaborators.Count == 0)
        {
            return Array.Empty<VideoCollaboratorEntry>();
        }

        var primaryProfile = info.Publisher;
        var primaryId = primaryProfile?.User?.Id;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var ordered = new List<PublisherProfile>(rawCollaborators.Count + 1);

        foreach (var member in rawCollaborators)
        {
            var userId = member?.User?.Id;
            if (string.IsNullOrWhiteSpace(userId) || !seen.Add(userId))
            {
                continue;
            }

            ordered.Add(member!);
        }

        if (ordered.Count == 0)
        {
            return Array.Empty<VideoCollaboratorEntry>();
        }

        // Bilibili normally places the primary publisher at index 0 of staff.
        // If an API payload omits the primary owner from staff while listing coauthors, prepend the primary owner.
        if (!string.IsNullOrWhiteSpace(primaryId) && !seen.Contains(primaryId))
        {
            ordered.Insert(0, primaryProfile!);
        }

        // A single entry representing only the primary publisher is not a joint submission.
        if (ordered.Count < 2)
        {
            return Array.Empty<VideoCollaboratorEntry>();
        }

        var collaboratorRelations = info.GetExtensionIfNotNull<IReadOnlyDictionary<string, UserRelationStatus>>(
            VideoExtensionDataId.CollaboratorRelations);
        var ownerRelation = view.OwnerCommunity?.Relation ?? UserRelationStatus.Unknown;

        var result = new List<VideoCollaboratorEntry>(ordered.Count);
        foreach (var profile in ordered)
        {
            var userId = profile.User.Id;
            var isPrimary = !string.IsNullOrWhiteSpace(primaryId)
                && string.Equals(userId, primaryId, StringComparison.Ordinal);
            var isSelf = !string.IsNullOrWhiteSpace(currentUserId)
                && string.Equals(userId, currentUserId, StringComparison.Ordinal);

            var role = NormalizeRole(profile.Role, isPrimary, defaultPrimaryRole);

            bool hasKnownFollowState;
            bool isFollow;
            if (isPrimary)
            {
                hasKnownFollowState = true;
                isFollow = IsFollowedRelation(ownerRelation);
            }
            else if (collaboratorRelations is not null
                && collaboratorRelations.TryGetValue(userId, out var relation)
                && relation != UserRelationStatus.Unknown)
            {
                hasKnownFollowState = true;
                isFollow = IsFollowedRelation(relation);
            }
            else
            {
                // Web detail fallback does not supply per-staff attention; never display a guessed follow state.
                hasKnownFollowState = false;
                isFollow = false;
            }

            result.Add(new VideoCollaboratorEntry(profile, role, isPrimary, isSelf, hasKnownFollowState, isFollow));
        }

        return result;
    }

    private static string? NormalizeRole(string? rawRole, bool isPrimary, string? defaultPrimaryRole)
    {
        var trimmed = rawRole?.Trim();
        if (string.IsNullOrEmpty(trimmed) || string.Equals(trimmed, DefaultSdkRoleSentinel, StringComparison.Ordinal))
        {
            return isPrimary && !string.IsNullOrWhiteSpace(defaultPrimaryRole)
                ? defaultPrimaryRole.Trim()
                : null;
        }

        return trimmed;
    }
}
