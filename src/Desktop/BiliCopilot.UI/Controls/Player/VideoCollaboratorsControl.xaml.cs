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
    private const double ScrollStep = 228d;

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
    private bool _isPointerOver;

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

    /// <inheritdoc/>
    protected override void OnControlLoaded()
        => UpdateScrollArrows();

    /// <inheritdoc/>
    protected override void OnControlUnloaded()
    {
        _isPointerOver = false;
        UpdateScrollArrows();
    }

    private static void OnCollaboratorsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is VideoCollaboratorsControl control && control.CollaboratorScrollViewer is not null)
        {
            control.CollaboratorScrollViewer.ChangeView(0, null, null, disableAnimation: true);
            control.UpdateScrollArrows();
        }
    }

    private void OnStripPointerEntered(object sender, PointerRoutedEventArgs e)
    {
        _isPointerOver = true;
        UpdateScrollArrows();
    }

    private void OnStripPointerExited(object sender, PointerRoutedEventArgs e)
    {
        _isPointerOver = false;
        UpdateScrollArrows();
    }

    private void OnScrollViewerViewChanged(object? sender, ScrollViewerViewChangedEventArgs e)
        => UpdateScrollArrows();

    private void OnScrollViewerSizeChanged(object sender, SizeChangedEventArgs e)
        => UpdateScrollArrows();

    private void OnScrollLeftClick(object sender, RoutedEventArgs e)
        => ScrollBy(-ScrollStep);

    private void OnScrollRightClick(object sender, RoutedEventArgs e)
        => ScrollBy(ScrollStep);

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

    private void ScrollBy(double delta)
    {
        if (CollaboratorScrollViewer.ScrollableWidth <= 0.5)
        {
            return;
        }

        var target = Math.Clamp(CollaboratorScrollViewer.HorizontalOffset + delta, 0, CollaboratorScrollViewer.ScrollableWidth);
        CollaboratorScrollViewer.ChangeView(target, null, null, disableAnimation: false);
    }

    private void UpdateScrollArrows()
    {
        if (CollaboratorScrollViewer is null || ScrollLeftButton is null || ScrollRightButton is null)
        {
            return;
        }

        var scrollable = CollaboratorScrollViewer.ScrollableWidth;
        var offset = CollaboratorScrollViewer.HorizontalOffset;
        var canLeft = _isPointerOver && scrollable > 1 && offset > 1;
        var canRight = _isPointerOver && scrollable > 1 && offset < scrollable - 1;
        ScrollLeftButton.Visibility = canLeft ? Visibility.Visible : Visibility.Collapsed;
        ScrollRightButton.Visibility = canRight ? Visibility.Visible : Visibility.Collapsed;
    }
}
