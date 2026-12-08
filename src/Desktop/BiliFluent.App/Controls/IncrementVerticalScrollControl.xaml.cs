using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Richasy.WinUIKernel.Share.Base;
using System.Windows.Input;

namespace BiliCopilot.UI.Controls;

public sealed partial class IncrementVerticalScrollControl : LayoutUserControlBase
{
    public static readonly DependencyProperty ElementProperty =
        DependencyProperty.Register(nameof(Element), typeof(object), typeof(IncrementVerticalScrollControl), new PropertyMetadata(default));

    public static readonly DependencyProperty LoadMoreCommandProperty =
        DependencyProperty.Register(nameof(LoadMoreCommand), typeof(ICommand), typeof(IncrementVerticalScrollControl), new PropertyMetadata(default));

    public static readonly DependencyProperty RefreshCommandProperty =
        DependencyProperty.Register(nameof(RefreshCommand), typeof(IAsyncRelayCommand), typeof(IncrementVerticalScrollControl), new PropertyMetadata(default, OnRefreshCommandChanged));

    public static readonly DependencyProperty ScrollPaddingProperty =
        DependencyProperty.Register(nameof(ScrollPadding), typeof(Thickness), typeof(IncrementVerticalScrollControl), new PropertyMetadata(new Thickness(20, 0, 20, 0)));

    private readonly LoadMoreGate _loadMoreGate = new();
    private readonly Microsoft.UI.Dispatching.DispatcherQueueHandler _executePendingItemsCheck;
    private bool _isControlLoaded;
    private bool _checkQueued;
    private bool _pendingFollowUp;
    private RefreshContainer? _refreshContainer;

    public IncrementVerticalScrollControl()
    {
        InitializeComponent();
        _executePendingItemsCheck = ExecutePendingItemsCheck;
        // The shared base detaches its own lifecycle hooks after the first unload.
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    public object Element
    {
        get => (object)GetValue(ElementProperty);
        set => SetValue(ElementProperty, value);
    }

    public ICommand LoadMoreCommand
    {
        get => (ICommand)GetValue(LoadMoreCommandProperty);
        set => SetValue(LoadMoreCommandProperty, value);
    }

    public IAsyncRelayCommand? RefreshCommand
    {
        get => (IAsyncRelayCommand?)GetValue(RefreshCommandProperty);
        set => SetValue(RefreshCommandProperty, value);
    }

    public Thickness ScrollPadding
    {
        get => (Thickness)GetValue(ScrollPaddingProperty);
        set => SetValue(ScrollPaddingProperty, value);
    }

    /// <summary>x:Bind helper: append failure + retry, hidden while a new append is running.</summary>
    public static Visibility AppendErrorFooterVisibility(bool hasAppendError, bool isAppending)
        => hasAppendError && !isAppending ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>x:Bind helper: quiet end line; never with an empty list, an error, or a running append.</summary>
    public static Visibility ExhaustedFooterVisibility(bool isExhausted, bool hasAppendError, bool isAppending, int itemCount)
        => isExhausted && !hasAppendError && !isAppending && itemCount > 0 ? Visibility.Visible : Visibility.Collapsed;

    public async Task DelayCheckItemsAsync()
    {
        await Task.Delay(500);
        CheckItemsCount(isFollowUp: true);

        // 布局较慢时新内容可能还没量出来，稍后再看一次；内容没有变化时这次检查不会发起加载.
        await Task.Delay(1500);
        CheckItemsCount(isFollowUp: true);
    }

    public void ResetScrollPosition()
    {
        if (View is null)
        {
            return;
        }

        View.ChangeView(0d, 0d, null);
    }

    public double GetScrollPosition()
    {
        if (View is null)
        {
            return 0;
        }

        return View.VerticalOffset;
    }

    private static void OnRefreshCommandChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((IncrementVerticalScrollControl)d).UpdateRefreshContainer();

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_isControlLoaded)
        {
            return;
        }

        _isControlLoaded = true;
        View.ViewChanged += OnViewChanged;
        View.SizeChanged += OnViewSizeChanged;
        UpdateRefreshContainer();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _isControlLoaded = false;
        _checkQueued = false;
        _pendingFollowUp = false;
        View.ViewChanged -= OnViewChanged;
        View.SizeChanged -= OnViewSizeChanged;
    }

    private void UpdateRefreshContainer()
    {
        if (Root is null || View is null)
        {
            return;
        }

        if (RefreshCommand is not null)
        {
            if (_refreshContainer is null)
            {
                var container = new RefreshContainer
                {
                    PullDirection = RefreshPullDirection.TopToBottom,
                };
                container.RefreshRequested += OnRefreshRequested;
                Root.Children.Remove(View);
                container.Content = View;
                Root.Children.Add(container);
                _refreshContainer = container;
            }
        }
        else if (_refreshContainer is not null)
        {
            var container = _refreshContainer;
            _refreshContainer = null;
            container.RefreshRequested -= OnRefreshRequested;
            container.Content = null;
            Root.Children.Remove(container);
            Root.Children.Add(View);
        }
    }

    private async void OnRefreshRequested(RefreshContainer sender, RefreshRequestedEventArgs args)
    {
        var deferral = args.GetDeferral();
        var command = RefreshCommand;
        try
        {
            if (!_isControlLoaded || command is null || !ReferenceEquals(sender, _refreshContainer))
            {
                return;
            }

            var canExecute = command.IsRunning || command.CanExecute(null);
            // CanExecute may synchronously change the binding or unload this control.
            if (!_isControlLoaded || !ReferenceEquals(command, RefreshCommand)
                || !ReferenceEquals(sender, _refreshContainer) || (!canExecute && !command.IsRunning))
            {
                return;
            }

            await RunRefreshCommandAsync(command);
        }
        catch (Exception ex)
        {
            // Observe the task here; ICommand.Execute would attach Toolkit's async-void rethrow.
            this.Get<ILogger<IncrementVerticalScrollControl>>().LogError(ex, "触摸下拉刷新失败.");
        }
        finally
        {
            // This invocation owns its deferral even if the binding changes or the control unloads.
            deferral.Complete();
        }

        if (_isControlLoaded && ReferenceEquals(command, RefreshCommand) && ReferenceEquals(sender, _refreshContainer))
        {
            CheckItemsCount(isFollowUp: false);
        }
    }

    private static async Task RunRefreshCommandAsync(IAsyncRelayCommand command)
    {
        if (command.IsRunning)
        {
            // Join the exact running task, never re-dispatch a shared header/VM refresh.
            var executionTask = command.ExecutionTask
                ?? throw new InvalidOperationException("正在刷新的命令未提供执行任务。");
            await executionTask;
            return;
        }

        await command.ExecuteAsync(null);
    }

    private void OnViewChanged(object? sender, ScrollViewerViewChangedEventArgs e)
    {
        CheckItemsCount(isFollowUp: false);
    }

    private void OnViewSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.NewSize.Width > 100)
        {
            CheckItemsCount(isFollowUp: false);
        }
    }

    private void CheckItemsCount(bool isFollowUp)
    {
        if (!_isControlLoaded)
        {
            return;
        }

        if (_checkQueued)
        {
            // 用户主动滚动或尺寸变化比跟进检查更强：一旦期间出现非跟进请求，本次合并检查按主动请求执行。
            if (!isFollowUp)
            {
                _pendingFollowUp = false;
            }

            return;
        }

        _checkQueued = true;
        _pendingFollowUp = isFollowUp;

        if (!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, _executePendingItemsCheck))
        {
            _checkQueued = false;
            _pendingFollowUp = false;
        }
    }

    private void ExecutePendingItemsCheck()
    {
        var isFollowUp = _pendingFollowUp;
        _checkQueued = false;
        _pendingFollowUp = false;

        // 页面被隐藏、窗口最小化或加载没有带来新内容时，内容高度不会变化，不能据此继续加载.
        if (_isControlLoaded
            && _loadMoreGate.TryEnter(View, View.Content as FrameworkElement, View.ExtentHeight, View.ViewportHeight, View.VerticalOffset, 1600, isFollowUp))
        {
            LoadMoreCommand?.Execute(default);
        }
    }
}
