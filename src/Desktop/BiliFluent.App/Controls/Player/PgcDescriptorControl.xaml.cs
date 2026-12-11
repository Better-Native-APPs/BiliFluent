// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.Toolkits;
using BiliCopilot.UI.ViewModels.Core;
using Microsoft.UI.Xaml.Documents;
using Richasy.BiliKernel.Models.Appearance;
using System.ComponentModel;

namespace BiliCopilot.UI.Controls.Player;

/// <summary>
/// PGC 播放器页面描述控件.
/// </summary>
public sealed partial class PgcDescriptorControl : PgcPlayerControlBase
{
    private PgcConnectorViewModel? _observed;

    /// <summary>
    /// Initializes a new instance of the <see cref="PgcDescriptorControl"/> class.
    /// </summary>
    public PgcDescriptorControl()
    {
        InitializeComponent();
        Loaded += (_, _) => Observe(ViewModel);
        Unloaded += (_, _) => Observe(null);
    }

    protected override void OnViewModelChanged(PgcConnectorViewModel? oldValue, PgcConnectorViewModel? newValue)
    {
        if (IsLoaded)
        {
            Observe(newValue);
        }
    }

    private void Observe(PgcConnectorViewModel? model)
    {
        if (_observed is not null)
        {
            _observed.PropertyChanged -= OnDescriptionChanged;
        }

        _observed = model;
        if (model is not null)
        {
            model.PropertyChanged += OnDescriptionChanged;
        }

        RenderDescription(model?.Description);
    }

    private void OnDescriptionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PgcConnectorViewModel.Description))
        {
            RenderDescription(_observed?.Description);
        }
    }

    private void RenderDescription(string? description)
    {
        if (DescriptionBlock is null)
        {
            return;
        }

        DescriptionBlock.Inlines.Clear();
        foreach (var segment in TextLinkParser.Parse(description, null, Array.Empty<TextLink>(), enableTimestamps: true))
        {
            if (segment.Destination is { } destination)
            {
                var link = new Hyperlink();
                var text = TextLinkParser.GetDisplayText(segment);
                link.Inlines.Add(new Run { Text = text });
                link.Click += (_, _) => _ = TextLinkNavigator.OpenAsync(destination, text, link, () => IsLoaded, source: this);
                DescriptionBlock.Inlines.Add(link);
            }
            else
            {
                DescriptionBlock.Inlines.Add(new Run { Text = segment.Text });
            }
        }
    }
}
