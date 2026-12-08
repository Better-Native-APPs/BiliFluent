// Copyright (c) Bili Copilot. All rights reserved.

using System.Numerics;
using BiliCopilot.UI.ViewModels.View;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Navigation;
using Richasy.BiliKernel.Models.Appearance;
using Richasy.WinUIKernel.Share.Base;

namespace BiliCopilot.UI.Pages;

/// <summary>
/// 图片库页面.
/// </summary>
public sealed partial class GalleryPage : GalleryPageBase
{
    private const float MinZoomFactor = 0.25f;
    private const float MaxZoomFactor = 8.0f;
    private const double WheelZoomStep = 1.15d;
    private const float ButtonZoomStep = 1.25f;

    private readonly PointerEventHandler _wheelHandler;

    /// <summary>
    /// Initializes a new instance of the <see cref="GalleryPage"/> class.
    /// </summary>
    public GalleryPage()
    {
        InitializeComponent();
        _wheelHandler = new PointerEventHandler(OnScrollViewPointerWheelChanged);
    }

    /// <inheritdoc/>
    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        if (e.Parameter is (BiliImage image, List<BiliImage> list))
        {
            ViewModel = new GalleryPageViewModel(image, list);
        }
    }

    /// <inheritdoc/>
    protected override void OnPageLoaded()
    {
        ImageScrollView.AddHandler(UIElement.PointerWheelChangedEvent, _wheelHandler, true);
        FactoryBlock.Text = 1.ToString("p00");
        ImageScrollView.ZoomTo(0.8f, default);
        ImageView.ScrollView.VerticalScrollMode = ScrollingScrollMode.Disabled;
        ImageView.ScrollView.HorizontalScrollMode = ScrollingScrollMode.Auto;
        ImageView.ScrollView.HorizontalScrollBarVisibility = ScrollingScrollBarVisibility.Auto;
        var index = ViewModel.Images?.ToList().IndexOf(ViewModel.SelectedImage) ?? -1;
        if (index >= 0)
        {
            ImageView.Select(index);
        }

        CheckButtonStatus();
    }

    /// <inheritdoc/>
    protected override void OnPageUnloaded()
    {
        ImageScrollView.RemoveHandler(UIElement.PointerWheelChangedEvent, _wheelHandler);
        ImageView.ItemsSource = default;
    }

    private BitmapImage? CreateGalleryBitmap(Uri? sourceUri)
        => sourceUri is null ? null : new BitmapImage
        {
            AutoPlay = true,
            UriSource = sourceUri,
        };

    private void OnScrollViewTapped(object sender, TappedRoutedEventArgs e)
        => ViewModel.IsMenuHide = !ViewModel.IsMenuHide;

    private void OnScrollViewDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        e.Handled = true;
        var pos = e.GetPosition(ImageScrollView);
        var center = new Vector2((float)pos.X, (float)pos.Y);
        var target = Math.Abs(ImageScrollView.ZoomFactor - 1.0f) > 0.1f ? 1.0f : 2.0f;
        ImageScrollView.ZoomTo(target, center);
    }

    private void OnScrollViewPointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(ImageScrollView);
        var delta = point.Properties.MouseWheelDelta;
        if (delta == 0)
        {
            return;
        }

        e.Handled = true;
        var notches = delta / 120.0d;
        var targetZoom = (float)Math.Clamp(ImageScrollView.ZoomFactor * Math.Pow(WheelZoomStep, notches), MinZoomFactor, MaxZoomFactor);
        var center = new Vector2((float)point.Position.X, (float)point.Position.Y);
        ImageScrollView.ZoomTo(targetZoom, center, new ScrollingZoomOptions(ScrollingAnimationMode.Disabled));
    }

    private void CheckButtonStatus()
    {
        ZoomOutButton.IsEnabled = ImageScrollView.ZoomFactor > MinZoomFactor + 0.001f;
        ZoomInButton.IsEnabled = ImageScrollView.ZoomFactor < MaxZoomFactor - 0.001f;
    }

    private void OnScrollViewChanged(ScrollView sender, object args)
    {
        FactoryBlock.Text = ImageScrollView.ZoomFactor.ToString("p00");
        CheckButtonStatus();
    }

    private void OnZoomInButtonClick(object sender, RoutedEventArgs e)
    {
        var target = Math.Clamp(ImageScrollView.ZoomFactor * ButtonZoomStep, MinZoomFactor, MaxZoomFactor);
        ImageScrollView.ZoomTo(target, default);
    }

    private void OnZoomOutButtonClick(object sender, RoutedEventArgs e)
    {
        var target = Math.Clamp(ImageScrollView.ZoomFactor / ButtonZoomStep, MinZoomFactor, MaxZoomFactor);
        ImageScrollView.ZoomTo(target, default);
    }

    private void OnSettingToBackgroundClickAsync(object sender, RoutedEventArgs e)
        => ViewModel.SetWallPaperOrLockScreenCommand.Execute(true);

    private void OnSettingToLockScreenClickAsync(object sender, RoutedEventArgs e)
        => ViewModel.SetWallPaperOrLockScreenCommand.Execute(false);

    private void OnImageSelectionChanged(ItemsView sender, ItemsViewSelectionChangedEventArgs args)
    {
        var image = sender.SelectedItem as BiliImage;
        ViewModel.ChangeImageCommand.Execute(image);
    }
}

/// <summary>
/// 图片库页面基类.
/// </summary>
public abstract class GalleryPageBase : LayoutPageBase<GalleryPageViewModel>
{
}
