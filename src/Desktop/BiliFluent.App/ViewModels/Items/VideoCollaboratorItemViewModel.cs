// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.Models.Constants;
using BiliCopilot.UI.Toolkits;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Richasy.BiliKernel.Models.User;
using Richasy.WinUIKernel.Share.ViewModels;
using System.Globalization;

namespace BiliCopilot.UI.ViewModels.Items;

/// <summary>
/// View model for one creator row inside the joint-submission collaborator panel.
/// </summary>
public sealed partial class VideoCollaboratorItemViewModel : ViewModelBase<PublisherProfile>
{
    private readonly Action<UserProfile> _openSpaceAction;
    private readonly Func<VideoCollaboratorItemViewModel, Task> _toggleFollowFunc;
    private readonly string _followActionText;
    private readonly string _followedLabel;
    private readonly string _unfollowActionText;
    private readonly string _followNameTemplate;
    private readonly string _unfollowNameTemplate;

    internal VideoCollaboratorItemViewModel(
        VideoCollaboratorEntry entry,
        Action<UserProfile> openSpaceAction,
        Func<VideoCollaboratorItemViewModel, Task> toggleFollowFunc)
        : base(entry.Profile)
    {
        _openSpaceAction = openSpaceAction;
        _toggleFollowFunc = toggleFollowFunc;

        User = entry.Profile.User;
        UserId = User.Id;
        Name = User.Name ?? string.Empty;
        Avatar = User.Avatar?.Uri;
        Role = entry.Role;
        HasRole = !string.IsNullOrWhiteSpace(Role);
        IsPrimary = entry.IsPrimary;
        IsPrimaryRoleVisible = HasRole && IsPrimary;
        IsSecondaryRoleVisible = HasRole && !IsPrimary;
        IsSelf = entry.IsSelf;
        HasKnownFollowState = entry.HasKnownFollowState;
        IsFollowButtonShown = !IsSelf && HasKnownFollowState;
        IsFollow = entry.IsFollow;

        _followActionText = ResourceToolkit.GetLocalizedString(StringNames.CollaboratorFollowAction);
        _followedLabel = ResourceToolkit.GetLocalizedString(StringNames.CollaboratorFollowedLabel);
        _unfollowActionText = ResourceToolkit.GetLocalizedString(StringNames.CollaboratorUnfollowAction);
        _followNameTemplate = ResourceToolkit.GetLocalizedString(StringNames.CollaboratorFollowNameTemplate);
        _unfollowNameTemplate = ResourceToolkit.GetLocalizedString(StringNames.CollaboratorUnfollowNameTemplate);

        OpenSpaceAccessibleName = HasRole
            ? string.Format(
                CultureInfo.CurrentCulture,
                ResourceToolkit.GetLocalizedString(StringNames.CollaboratorOpenSpaceWithRoleTemplate),
                Name,
                Role)
            : string.Format(
                CultureInfo.CurrentCulture,
                ResourceToolkit.GetLocalizedString(StringNames.CollaboratorOpenSpaceTemplate),
                Name);
        OpenSpaceTooltip = HasRole ? $"{Name} · {Role}" : Name;
    }

    /// <summary>
    /// Underlying user profile used for navigating to the creator's space.
    /// </summary>
    public UserProfile User { get; }

    /// <summary>
    /// Creator user id.
    /// </summary>
    public string UserId { get; }

    /// <summary>
    /// Creator display name.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Creator avatar URI.
    /// </summary>
    public Uri? Avatar { get; }

    /// <summary>
    /// Creator role title (for example, UP主 / 策划 / 后期 / 参演).
    /// </summary>
    public string? Role { get; }

    /// <summary>
    /// Whether this entry carries a non-empty role title.
    /// </summary>
    public bool HasRole { get; }

    /// <summary>
    /// Whether this entry is the video's primary publisher.
    /// </summary>
    public bool IsPrimary { get; }

    /// <summary>
    /// Whether the accent-styled primary role badge should be shown.
    /// </summary>
    public bool IsPrimaryRoleVisible { get; }

    /// <summary>
    /// Whether the neutral collaborator role badge should be shown.
    /// </summary>
    public bool IsSecondaryRoleVisible { get; }

    /// <summary>
    /// Whether this entry matches the signed-in user.
    /// </summary>
    public bool IsSelf { get; }

    /// <summary>
    /// Whether the API supplied an authoritative initial follow status for this creator.
    /// </summary>
    public bool HasKnownFollowState { get; }

    /// <summary>
    /// Whether the follow toggle button is shown for this creator.
    /// </summary>
    public bool IsFollowButtonShown { get; }

    /// <summary>
    /// Accessible name for the profile navigation button.
    /// </summary>
    public string OpenSpaceAccessibleName { get; }

    /// <summary>
    /// Tooltip for the profile navigation button.
    /// </summary>
    public string OpenSpaceTooltip { get; }

    /// <summary>
    /// Whether the signed-in user currently follows this creator.
    /// </summary>
    [ObservableProperty]
    public partial bool IsFollow { get; set; }

    /// <summary>
    /// Short label shown inside the card follow button.
    /// </summary>
    public string FollowButtonLabel => IsFollow ? _followedLabel : _followActionText;

    /// <summary>
    /// Tooltip for the follow button reflecting the current follow state.
    /// </summary>
    public string FollowButtonTooltip => IsFollow ? _unfollowActionText : _followActionText;

    /// <summary>
    /// Accessible name for the follow button reflecting the creator name and current state.
    /// </summary>
    public string FollowButtonAccessibleName => string.Format(
        CultureInfo.CurrentCulture,
        IsFollow ? _unfollowNameTemplate : _followNameTemplate,
        Name);

    partial void OnIsFollowChanged(bool value)
    {
        OnPropertyChanged(nameof(FollowButtonLabel));
        OnPropertyChanged(nameof(FollowButtonTooltip));
        OnPropertyChanged(nameof(FollowButtonAccessibleName));
    }

    [RelayCommand]
    private void OpenSpace()
        => _openSpaceAction.Invoke(User);

    [RelayCommand]
    private Task ToggleFollowAsync()
        => _toggleFollowFunc.Invoke(this);
}
