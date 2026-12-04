// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.ViewModels.Core;

namespace BiliCopilot.UI.Controls.Settings;

/// <summary>
/// 通知设置控件.
/// </summary>
public sealed partial class NotificationSettingControl : SettingsPageControlBase
{
    private Window? _window;
    private bool _windowWasInactive;

    /// <summary>
    /// Initializes a new instance of the <see cref="NotificationSettingControl"/> class.
    /// </summary>
    public NotificationSettingControl()
    {
        InitializeComponent();
        Loaded += OnCardLoaded;
        Unloaded += OnCardUnloaded;
    }

    private void OnCardLoaded(object sender, RoutedEventArgs e)
    {
        DetachWindow();
        _window = FindHostWindow();
        if (_window is not null)
        {
            _window.Activated += OnWindowActivated;
        }

        ViewModel?.RefreshNotificationSystemStatusCommand.Execute(default);
    }

    private void OnCardUnloaded(object sender, RoutedEventArgs e)
    {
        DetachWindow();
    }

    private void OnWindowActivated(object sender, WindowActivatedEventArgs args)
    {
        if (args.WindowActivationState == WindowActivationState.Deactivated)
        {
            _windowWasInactive = true;
            return;
        }

        if (!_windowWasInactive)
        {
            return;
        }

        _windowWasInactive = false;
        ViewModel?.RefreshNotificationSystemStatusCommand.Execute(default);
    }

    private void DetachWindow()
    {
        if (_window is not null)
        {
            _window.Activated -= OnWindowActivated;
            _window = null;
        }

        _windowWasInactive = false;
    }

    private Window? FindHostWindow()
    {
        var xamlRoot = XamlRoot;
        if (xamlRoot is null)
        {
            return null;
        }

        return this.Get<AppViewModel>().Windows.Find(w => w.Content?.XamlRoot == xamlRoot);
    }
}
