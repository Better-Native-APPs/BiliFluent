// Copyright (c) Richasy. All rights reserved.
// Licensed under the MIT License.

using Microsoft.UI.Xaml;

namespace Richasy.WinUIKernel.Share.Base;

/// <summary>
/// 加载中控件.
/// </summary>
public sealed partial class LoadingWidget : LayoutUserControlBase
{
    /// <summary>
    /// <see cref="Text"/> 的依赖属性.
    /// </summary>
    public static readonly DependencyProperty TextProperty =
        DependencyProperty.Register(nameof(Text), typeof(string), typeof(LoadingWidget), new PropertyMetadata(default));

    private long? _visibilityCallbackToken;
    private bool _isControlLoaded;

    /// <summary>
    /// Initializes a new instance of the <see cref="LoadingWidget"/> class.
    /// </summary>
    public LoadingWidget()
    {
        InitializeComponent();
        Loaded += OnWidgetLoaded;
        Unloaded += OnWidgetUnloaded;
    }

    /// <summary>
    /// 文本.
    /// </summary>
    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    private void OnWidgetLoaded(object sender, RoutedEventArgs e)
    {
        _isControlLoaded = true;
        if (_visibilityCallbackToken is null)
        {
            _visibilityCallbackToken = RegisterPropertyChangedCallback(VisibilityProperty, OnVisibilityChanged);
        }

        UpdateRingState();
    }

    private void OnWidgetUnloaded(object sender, RoutedEventArgs e)
    {
        _isControlLoaded = false;
        if (_visibilityCallbackToken is { } token)
        {
            UnregisterPropertyChangedCallback(VisibilityProperty, token);
            _visibilityCallbackToken = null;
        }

        UpdateRingState();
    }

    private void OnVisibilityChanged(DependencyObject sender, DependencyProperty dp)
        => UpdateRingState();

    private void UpdateRingState()
    {
        if (LoadingRing is null)
        {
            return;
        }

        LoadingRing.IsActive = _isControlLoaded && IsLoaded && Visibility == Visibility.Visible;
    }
}
