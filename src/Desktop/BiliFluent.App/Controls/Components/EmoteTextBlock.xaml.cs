// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.Models.Constants;
using BiliCopilot.UI.Toolkits;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using Richasy.BiliKernel.Models.Appearance;
using Richasy.WinUIKernel.Share.Base;
using System.Globalization;

namespace BiliCopilot.UI.Controls.Components;

/// <summary>
/// 表情富文本.
/// </summary>
public sealed partial class EmoteTextBlock : LayoutUserControlBase
{
    /// <summary>
    /// <see cref="MaxLines"/> 的依赖属性.
    /// </summary>
    public static readonly DependencyProperty MaxLinesProperty =
        DependencyProperty.Register(nameof(MaxLines), typeof(int), typeof(EmoteTextBlock), new PropertyMetadata(4, OnLayoutPropertyChanged));

    /// <summary>
    /// <see cref="TextLineHeight"/> 的依赖属性.
    /// </summary>
    public static readonly DependencyProperty TextLineHeightProperty =
        DependencyProperty.Register(nameof(TextLineHeight), typeof(double), typeof(EmoteTextBlock), new PropertyMetadata(24d));

    /// <summary>
    /// <see cref="InlineExpandEnabled"/> 的依赖属性.
    /// </summary>
    public static readonly DependencyProperty InlineExpandEnabledProperty =
        DependencyProperty.Register(nameof(InlineExpandEnabled), typeof(bool), typeof(EmoteTextBlock), new PropertyMetadata(false, OnLayoutPropertyChanged));

    /// <summary>
    /// <see cref="Text"/> 的依赖属性.
    /// </summary>
    public static readonly DependencyProperty TextProperty =
        DependencyProperty.Register(nameof(Text), typeof(EmoteText), typeof(EmoteTextBlock), new PropertyMetadata(default, OnContentChanged));

    /// <summary>是否解析视频时间戳.</summary>
    public static readonly DependencyProperty EnableTimestampsProperty =
        DependencyProperty.Register(nameof(EnableTimestamps), typeof(bool), typeof(EmoteTextBlock), new PropertyMetadata(false, OnContentChanged));

    private readonly PointerEventHandler _galleryWheelHandler;
    private bool _hasRenderedText;
    private string? _lastRenderedText;
    private Dictionary<string, BiliImage>? _lastRenderedEmotes;
    private IReadOnlyList<TextLink>? _lastRenderedLinks;
    private bool _lastRenderedTimestamps;
    private bool _isExpanded;
    private bool _galleryWheelHooked;

    /// <summary>
    /// Initializes a new instance of the <see cref="EmoteTextBlock"/> class.
    /// </summary>
    public EmoteTextBlock()
    {
        InitializeComponent();
        _galleryWheelHandler = OnGalleryPointerWheelChanged;
        ApplyEffectiveMaxLines();
        Loaded += (_, _) => InitializeContent();
        Unloaded += (_, _) =>
        {
            DismissOverflow();
            if (Gallery is not null)
            {
                Gallery.ItemsSource = null;
            }

            if (SingleImage is not null)
            {
                SingleImage.Source = null;
                SingleImage.DataContext = null;
            }
        };
    }

    /// <summary>
    /// 最大行数.
    /// </summary>
    public int MaxLines
    {
        get => (int)GetValue(MaxLinesProperty);
        set => SetValue(MaxLinesProperty, value);
    }

    /// <summary>
    /// 文本行高.
    /// </summary>
    public double TextLineHeight
    {
        get => (double)GetValue(TextLineHeightProperty);
        set => SetValue(TextLineHeightProperty, value);
    }

    /// <summary>
    /// 是否启用原位展开/收起全文（替代旧溢出弹窗按钮）.
    /// </summary>
    public bool InlineExpandEnabled
    {
        get => (bool)GetValue(InlineExpandEnabledProperty);
        set => SetValue(InlineExpandEnabledProperty, value);
    }

    /// <summary>
    /// 输入的文本.
    /// </summary>
    public EmoteText Text
    {
        get => (EmoteText)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    /// <summary>是否解析视频时间戳.</summary>
    public bool EnableTimestamps
    {
        get => (bool)GetValue(EnableTimestampsProperty);
        set => SetValue(EnableTimestampsProperty, value);
    }

    internal void DismissOverflow()
    {
        OverflowButton?.Flyout?.Hide();
        FlyoutRichBlock?.Blocks.Clear();
    }

    private static void OnLayoutPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var instance = (EmoteTextBlock)d;
        instance.ApplyEffectiveMaxLines();
        instance.CheckTextTrim();
    }

    private static void OnContentChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var instance = (EmoteTextBlock)d;
        instance.DismissOverflow();
        instance.InitializeContent();
    }

    private static bool AreEmotesEquivalent(Dictionary<string, BiliImage>? left, Dictionary<string, BiliImage>? right)
        => ReferenceEquals(left, right) || (left is not { Count: > 0 } && right is not { Count: > 0 });

    private static bool AreLinksEquivalent(IReadOnlyList<TextLink>? left, IReadOnlyList<TextLink>? right)
        => ReferenceEquals(left, right) || (left is not { Count: > 0 } && right is not { Count: > 0 });

    private bool IsSameRenderedText(EmoteText text)
        => _hasRenderedText
            && _lastRenderedTimestamps == EnableTimestamps
            && string.Equals(_lastRenderedText, text.Text, StringComparison.Ordinal)
            && AreEmotesEquivalent(_lastRenderedEmotes, text.Emotes)
            && AreLinksEquivalent(_lastRenderedLinks, text.Links);

    private void ApplyEffectiveMaxLines()
    {
        if (RichBlock is not null)
        {
            RichBlock.MaxLines = InlineExpandEnabled && _isExpanded ? 0 : MaxLines;
        }
    }

    private void InitializeContent()
    {
        if (RichBlock != null && (Text is null || !IsSameRenderedText(Text)))
        {
            _isExpanded = false;
            ApplyEffectiveMaxLines();
            if (ExpandToggleButton is not null)
            {
                ExpandToggleButton.Visibility = Visibility.Collapsed;
            }

            RichBlock.Blocks.Clear();

            Paragraph? para = null;
            if (Text != null)
            {
                _hasRenderedText = true;
                _lastRenderedText = Text.Text;
                _lastRenderedEmotes = Text.Emotes;
                _lastRenderedLinks = Text.Links;
                _lastRenderedTimestamps = EnableTimestamps;
                para = ParseText();
            }
            else
            {
                _hasRenderedText = false;
                _lastRenderedText = null;
                _lastRenderedEmotes = null;
                _lastRenderedLinks = null;
            }

            if (para != null)
            {
                RichBlock.Visibility = Visibility.Visible;
                RichBlock.Blocks.Add(para);
            }
            else
            {
                RichBlock.Visibility = Visibility.Collapsed;
            }

            DispatcherQueue?.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, CheckTextTrim);
        }

        UpdatePictures();
    }

    private void UpdatePictures()
    {
        var pictures = Text?.Pictures;
        if (pictures is { Count: 1 })
        {
            HideMultiImageGallery();
            ShowSingleImage(pictures[0]);
            return;
        }

        if (pictures is { Count: > 1 })
        {
            HideSingleImage();
            ShowMultiImageGallery(pictures);
            return;
        }

        HideSingleImage();
        HideMultiImageGallery();
    }

    private void ShowSingleImage(BiliImage picture)
    {
        if (FindName("SingleImageHost") is not Border host || SingleImage is null)
        {
            return;
        }

        var (width, height) = CalculateSingleImageSize(picture);
        SingleImage.Width = width;
        SingleImage.Height = height;
        SingleImage.DecodeWidth = Math.Ceiling(width * 2);
        SingleImage.DataContext = picture;
        SingleImage.Source = picture.Uri;
        host.Visibility = Visibility.Visible;
    }

    private void HideSingleImage()
    {
        if (SingleImageHost is not null)
        {
            SingleImageHost.Visibility = Visibility.Collapsed;
        }

        if (SingleImage is not null)
        {
            SingleImage.Source = null;
            SingleImage.DataContext = null;
        }
    }

    private void ShowMultiImageGallery(IList<BiliImage> pictures)
    {
        if (FindName("GalleryScrollViewer") is not ScrollViewer scroller || Gallery is null)
        {
            return;
        }

        if (!_galleryWheelHooked)
        {
            scroller.AddHandler(UIElement.PointerWheelChangedEvent, _galleryWheelHandler, handledEventsToo: true);
            _galleryWheelHooked = true;
        }

        if (!ReferenceEquals(Gallery.ItemsSource, pictures))
        {
            Gallery.ItemsSource = pictures;
            scroller.ChangeView(0, null, null, disableAnimation: true);
        }

        scroller.Visibility = Visibility.Visible;
    }

    private void HideMultiImageGallery()
    {
        if (Gallery is not null)
        {
            Gallery.ItemsSource = default;
        }

        if (GalleryScrollViewer is not null)
        {
            GalleryScrollViewer.Visibility = Visibility.Collapsed;
        }
    }

    private static (double Width, double Height) CalculateSingleImageSize(BiliImage picture)
    {
        const double maxWidth = 196;
        const double maxHeight = 128;
        const double minWidth = 84;
        const double minHeight = 76;

        if (picture.Width <= 0 || picture.Height <= 0)
        {
            return (168, 112);
        }

        var ratio = picture.Width / picture.Height;
        double width;
        double height;
        if (ratio >= maxWidth / maxHeight)
        {
            width = maxWidth;
            height = Math.Clamp(width / ratio, minHeight, maxHeight);
        }
        else
        {
            height = maxHeight;
            width = Math.Clamp(height * ratio, minWidth, maxWidth);
        }

        return (Math.Round(width), Math.Round(height));
    }

    private void OnGalleryPointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        if (GalleryScrollViewer is null || GalleryScrollViewer.ScrollableWidth <= 0.5)
        {
            return;
        }

        var point = e.GetCurrentPoint(GalleryScrollViewer);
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
        var current = GalleryScrollViewer.HorizontalOffset;
        var max = GalleryScrollViewer.ScrollableWidth;
        if ((delta < 0 && current >= max - 0.5) || (delta > 0 && current <= 0.5))
        {
            return;
        }

        var step = -delta * 0.9;
        var target = Math.Clamp(current + step, 0, max);
        GalleryScrollViewer.ChangeView(target, null, null, disableAnimation: false);
        e.Handled = true;
    }

    private void OnExpandToggleClick(object sender, RoutedEventArgs e)
    {
        if (!InlineExpandEnabled)
        {
            return;
        }

        _isExpanded = !_isExpanded;
        ApplyEffectiveMaxLines();
        if (_isExpanded)
        {
            ExpandToggleText.Text = ResourceToolkit.GetLocalizedString(StringNames.CollapseFullText);
            ExpandToggleButton.Visibility = Visibility.Visible;
        }
        else
        {
            ExpandToggleText.Text = ResourceToolkit.GetLocalizedString(StringNames.ExpandFullText);
            DispatcherQueue?.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, CheckTextTrim);
        }
    }

    private void OnTextTrimChanged(RichTextBlock sender, IsTextTrimmedChangedEventArgs args)
        => CheckTextTrim();

    private void OnRichBlockSizeChanged(object sender, SizeChangedEventArgs args)
        => CheckTextTrim();

    private Paragraph? ParseText()
    {
        if (Text is not { } text || (string.IsNullOrEmpty(text.Text) && text.Links is not { Count: > 0 }))
        {
            return default;
        }

        // Without link information (moments, chat messages) only emotes are picked out, as before.
        var segments = TextLinkParser.Parse(text.Text, text.Emotes, text.Links, EnableTimestamps);
        if (segments.Count == 0)
        {
            return default;
        }

        var para = new Paragraph();
        foreach (var segment in segments)
        {
            switch (segment.Kind)
            {
                case TextSegmentKind.Emote:
                    para.Inlines.Add(CreateInlineImage(Text.Emotes![segment.Text].Uri, 20, new Thickness(2, 0, 2, -4)));
                    break;
                case TextSegmentKind.Link:
                    AddLink(para, segment);
                    break;
                default:
                    para.Inlines.Add(new Run { Text = segment.Text });
                    break;
            }
        }

        return para;
    }

    private static InlineUIContainer CreateInlineImage(Uri uri, double width, Thickness margin)
        => new()
        {
            Child = new Image
            {
                Width = width,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = margin,
                Source = new BitmapImage(uri) { DecodePixelWidth = (int)(width * 2) },
            },
        };

    // The small picture the server sends with a link. The link next to it already says everything.
    private static InlineUIContainer CreateLinkIcon(Uri uri)
    {
        var icon = CreateInlineImage(uri, 16, new Thickness(2, 0, 3, -3));
        AutomationProperties.SetAccessibilityView(icon.Child, AccessibilityView.Raw);
        return icon;
    }

    private InlineUIContainer CreateInlineMark(string templateKey)
        => new() { Child = (UIElement)((DataTemplate)Resources[templateKey]).LoadContent() };

    private static string DescribeDestination(TextSegment segment)
    {
        var destination = segment.Destination!;
        if (destination.IsShortLink)
        {
            // Where it leads is only known once it is opened: say what it is rather than guess.
            return ResourceToolkit.GetLocalizedString(StringNames.TextLinkShortLink);
        }

        if (destination.IsExternal)
        {
            // Say which site the browser will show: the words of a link need not match where it leads.
            var template = segment.Link?.Kind == TextLinkKind.Goods ? StringNames.TextLinkGoodsTemplate : StringNames.TextLinkBrowserTemplate;
            return string.Format(CultureInfo.CurrentCulture, ResourceToolkit.GetLocalizedString(template), destination.WebUri!.IdnHost);
        }

        return ResourceToolkit.GetLocalizedString(destination.Kind switch
        {
            TextLinkDestinationKind.User => StringNames.TextLinkUser,
            TextLinkDestinationKind.Search => segment.Link?.Kind == TextLinkKind.Topic ? StringNames.TextLinkTopic : StringNames.TextLinkSearch,
            TextLinkDestinationKind.Video => StringNames.TextLinkVideo,
            TextLinkDestinationKind.Live => StringNames.TextLinkLive,
            TextLinkDestinationKind.Article => StringNames.TextLinkArticle,
            TextLinkDestinationKind.Timestamp => StringNames.TextLinkTimestamp,
            _ => StringNames.TextLinkPgc,
        });
    }

    // A link is a run of the sentence: accent text that wraps with the words around it. The system
    // Hyperlink brings the hover and pressed colours, the hand pointer, the tab stop and Enter / Space.
    private void AddLink(Paragraph para, TextSegment segment)
    {
        var destination = segment.Destination!;
        var isNote = segment.IsAttached;
        var isGoods = segment.Link?.Kind == TextLinkKind.Goods;
        var shown = isNote ? ResourceToolkit.GetLocalizedString(StringNames.TextLinkNote) : TextLinkParser.GetDisplayText(segment);
        var full = isNote ? null : TextLinkParser.GetFullText(segment);
        var action = DescribeDestination(segment);

        if (isNote && para.Inlines.Count > 0)
        {
            para.Inlines.Add(new LineBreak());
        }

        // Pictures cannot sit inside a Hyperlink, so they go right next to it.
        var icon = isGoods
            ? CreateInlineMark("GoodsLinkMark")
            : segment.Link?.Icon?.Uri is { } iconUri ? CreateLinkIcon(iconUri) : null;
        var isIconTrailing = !isGoods && segment.Link?.IsIconTrailing == true;
        if (icon is not null && !isIconTrailing)
        {
            para.Inlines.Add(icon);
        }

        var link = new Hyperlink { UnderlineStyle = UnderlineStyle.None };
        link.Inlines.Add(new Run { Text = shown });
        AutomationProperties.SetName(link, string.Format(
            CultureInfo.CurrentCulture,
            ResourceToolkit.GetLocalizedString(StringNames.TextLinkNameTemplate),
            full ?? shown,
            action));
        ToolTipService.SetToolTip(link, full is null ? action : action + "\n" + TextLinkParser.Shorten(full, 200));

        // The name a user space or an article opens under until its own data arrives.
        var name = segment.Link?.Kind == TextLinkKind.Mention ? segment.Text.TrimStart('@') : segment.Link?.Title;
        var isAsking = false;
        link.Click += async (_, _) =>
        {
            // The link may sit in the "show all" flyout, which would otherwise stay open over the new page.
            OverflowButton.Flyout?.Hide();
            if (!destination.IsShortLink)
            {
                await TextLinkNavigator.OpenAsync(destination, name, source: this);
                return;
            }

            // A short link takes a moment to find out where it leads. The link dims meanwhile, pressing
            // it again changes nothing, and the answer is only used if this text is still what is shown
            // when it comes.
            if (isAsking)
            {
                return;
            }

            isAsking = true;
            var text = Text;
            link.Foreground = PendingLinkTone.Foreground;
            try
            {
                await TextLinkNavigator.OpenAsync(destination, name, link, () => IsLoaded && ReferenceEquals(Text, text));
            }
            finally
            {
                link.ClearValue(TextElement.ForegroundProperty);
                isAsking = false;
            }
        };
        para.Inlines.Add(link);

        if (icon is not null && isIconTrailing)
        {
            para.Inlines.Add(icon);
        }

        if (destination.IsExternal)
        {
            // Marks every link that leaves the app, so it does not read like a mention or a video.
            para.Inlines.Add(CreateInlineMark("ExternalLinkMark"));
        }
    }

    private void CheckTextTrim()
    {
        if (RichBlock is null)
        {
            return;
        }

        var hasVisibleText = Text is not null && RichBlock.Visibility == Visibility.Visible;
        if (InlineExpandEnabled)
        {
            if (OverflowButton is not null)
            {
                OverflowButton.Visibility = Visibility.Collapsed;
            }

            if (ExpandToggleButton is null || ExpandToggleText is null)
            {
                return;
            }

            if (!hasVisibleText)
            {
                ExpandToggleButton.Visibility = Visibility.Collapsed;
                return;
            }

            if (_isExpanded)
            {
                ExpandToggleText.Text = ResourceToolkit.GetLocalizedString(StringNames.CollapseFullText);
                ExpandToggleButton.Visibility = Visibility.Visible;
                return;
            }

            if (RichBlock.IsTextTrimmed)
            {
                ExpandToggleText.Text = ResourceToolkit.GetLocalizedString(StringNames.ExpandFullText);
                ExpandToggleButton.Visibility = Visibility.Visible;
            }
            else
            {
                ExpandToggleButton.Visibility = Visibility.Collapsed;
            }

            return;
        }

        if (ExpandToggleButton is not null)
        {
            ExpandToggleButton.Visibility = Visibility.Collapsed;
        }

        if (OverflowButton is not null)
        {
            OverflowButton.Visibility = hasVisibleText && RichBlock.IsTextTrimmed
                ? Visibility.Visible
                : Visibility.Collapsed;
        }
    }

    private IReadOnlyList<BiliImage>? ResolvePictures()
        => Text?.Pictures is { Count: > 0 } pictures ? new List<BiliImage>(pictures) : null;

    private void OnImageTapped(object sender, TappedRoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: BiliImage image } element)
        {
            e.Handled = true;
            ImageLightboxOverlay.OpenImage(element, image, ResolvePictures());
        }
    }

    private void OnImageContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        if (sender is FrameworkElement { DataContext: BiliImage image } element)
        {
            ImageLightboxOverlay.ShowImageContextFlyout(element, args, image, ResolvePictures());
        }
    }

    private void OnOverflowFlyoutOpened(object sender, object e)
    {
        OverflowScrollViewer.ChangeView(null, 0, null, disableAnimation: true);
        if (FlyoutRichBlock.Blocks.Count > 0)
        {
            return;
        }

        var para = ParseText();
        if (para != null)
        {
            FlyoutRichBlock.Blocks.Add(para);
        }
    }
}
