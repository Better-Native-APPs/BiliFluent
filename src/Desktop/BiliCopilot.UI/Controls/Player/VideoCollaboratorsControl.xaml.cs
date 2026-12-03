// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.ViewModels.Items;
using Richasy.WinUIKernel.Share.Base;

namespace BiliCopilot.UI.Controls.Player;

/// <summary>
/// Joint-submission collaborators list displayed at the top of the video info pane.
/// </summary>
public sealed partial class VideoCollaboratorsControl : LayoutUserControlBase
{
    /// <summary>
    /// Dependency property for <see cref="Collaborators"/>.
    /// </summary>
    public static readonly DependencyProperty CollaboratorsProperty =
        DependencyProperty.Register(nameof(Collaborators), typeof(IList<VideoCollaboratorItemViewModel>), typeof(VideoCollaboratorsControl), new PropertyMetadata(default));

    /// <summary>
    /// Dependency property for <see cref="CollaboratorCountText"/>.
    /// </summary>
    public static readonly DependencyProperty CollaboratorCountTextProperty =
        DependencyProperty.Register(nameof(CollaboratorCountText), typeof(string), typeof(VideoCollaboratorsControl), new PropertyMetadata(default));

    /// <summary>
    /// Dependency property for <see cref="Subtitle"/>.
    /// </summary>
    public static readonly DependencyProperty SubtitleProperty =
        DependencyProperty.Register(nameof(Subtitle), typeof(string), typeof(VideoCollaboratorsControl), new PropertyMetadata(default));

    /// <summary>
    /// Initializes a new instance of the <see cref="VideoCollaboratorsControl"/> class.
    /// </summary>
    public VideoCollaboratorsControl() => InitializeComponent();

    /// <summary>
    /// Ordered collaborator items for the current joint-submission video.
    /// </summary>
    public IList<VideoCollaboratorItemViewModel>? Collaborators
    {
        get => (IList<VideoCollaboratorItemViewModel>?)GetValue(CollaboratorsProperty);
        set => SetValue(CollaboratorsProperty, value);
    }

    /// <summary>
    /// Formatted count label shown beside the joint-submission heading.
    /// </summary>
    public string? CollaboratorCountText
    {
        get => (string?)GetValue(CollaboratorCountTextProperty);
        set => SetValue(CollaboratorCountTextProperty, value);
    }

    /// <summary>
    /// Publish time subtitle preserved from the single-author header.
    /// </summary>
    public string? Subtitle
    {
        get => (string?)GetValue(SubtitleProperty);
        set => SetValue(SubtitleProperty, value);
    }
}
