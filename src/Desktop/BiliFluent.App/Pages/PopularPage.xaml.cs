// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.Models.Constants;
using BiliCopilot.UI.ViewModels.View;
using Richasy.WinUIKernel.Share.Base;

namespace BiliCopilot.UI.Pages;

/// <summary>
/// 流行视频页.
/// </summary>
public sealed partial class PopularPage : PopularPageBase, IParameterPage
{
    private PopularSectionType? _startupSection;

    /// <summary>
    /// Initializes a new instance of the <see cref="PopularPage"/> class.
    /// </summary>
    public PopularPage() => InitializeComponent();

    /// <inheritdoc/>
    public void SetParameter(object? parameter)
        => _startupSection = parameter as PopularSectionType?;

    /// <inheritdoc/>
    protected override void OnPageLoaded()
    {
        var startupSection = _startupSection;
        _startupSection = null;
        ViewModel.InitializeCommand.Execute(startupSection);
    }
}

/// <summary>
/// 流行视频页面基类.
/// </summary>
public abstract class PopularPageBase : LayoutPageBase<PopularPageViewModel>
{
    /// <summary>
    /// Initializes a new instance of the <see cref="PopularPageBase"/> class.
    /// </summary>
    protected PopularPageBase() => ViewModel = this.Get<PopularPageViewModel>();
}
