// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.ViewModels.Items;
using Microsoft.UI.Xaml.Input;
using Richasy.WinUIKernel.Share.Base;

namespace BiliCopilot.UI.Controls.Player;

/// <summary>
/// Horizontal mini-portrait collaborator strip displayed at the top of the video info pane.
/// </summary>
public sealed partial class VideoCollaboratorsControl : LayoutUserControlBase
{
    /// <summary>
    /// Dependency property for <see cref="Collaborators"/>.
    /// </summary>
    public static readonly DependencyProperty CollaboratorsProperty =
        DependencyProperty.Register(
            nameof(Collaborators),
            typeof(IList<VideoCollaboratorItemViewModel>),
            typeof(VideoCollaboratorsControl),
            new PropertyMetadata(default, OnCollaboratorsChanged));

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

    private readonly PointerEventHandler _wheelHandler;

    /// <summary>
    /// Initializes a new instance of the <see cref="VideoCollaboratorsControl"/> class.
    /// </summary>
    public VideoCollaboratorsControl()
    {
        InitializeComponent();
        _wheelHandler = OnStripPointerWheelChanged;
        CollaboratorScrollViewer.AddHandler(UIElement.PointerWheelChangedEvent, _wheelHandler, handledEventsToo: true);
    }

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

    private static void OnCollaboratorsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is VideoCollaboratorsControl control && control.CollaboratorScrollViewer is not null)
        {
            control.CollaboratorScrollViewer.ChangeView(0, null, null, disableAnimation: true);
        }
    }

    private void OnStripPointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        if (CollaboratorScrollViewer.ScrollableWidth <= 0.5)
        {
            return;
        }

        var point = e.GetCurrentPoint(CollaboratorScrollViewer);
        if (point.Properties.IsHorizontalMouseWheel)
        {
            return;
        }

        var delta = point.Properties.MouseWheelDelta;
        if (delta == 0)
        {
            return;
        }

        // Negative vertical delta scrolls right; hand off to the outer vertical ScrollViewer once at the edge.
        var current = CollaboratorScrollViewer.HorizontalOffset;
        var max = CollaboratorScrollViewer.ScrollableWidth;
        if ((delta < 0 && current >= max - 0.5) || (delta > 0 && current <= 0.5))
        {
            return;
        }

        var step = -delta * 0.9;
        var target = Math.Clamp(current + step, 0, max);
        CollaboratorScrollViewer.ChangeView(target, null, null, disableAnimation: false);
        e.Handled = true;
    }
}
