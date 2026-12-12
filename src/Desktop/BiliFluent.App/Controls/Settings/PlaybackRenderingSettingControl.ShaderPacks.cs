// Copyright (c) BiliFluent. All rights reserved.

using BiliCopilot.UI.Features.Playback;
using BiliCopilot.UI.Models.Constants;
using CommunityToolkit.WinUI.Controls;
using Microsoft.UI.Xaml.Automation;
using Windows.System;

namespace BiliCopilot.UI.Controls.Settings;

public sealed partial class PlaybackRenderingSettingControl
{
    private sealed record PackCard(ShaderPack Pack, SettingsCard Card, ProgressBar Progress, Button Action);

    private readonly Dictionary<string, PackCard> _packCards = new(StringComparer.Ordinal);
    private string?[] _customFiles = [];
    private bool _refreshingCustomFiles;

    private void InitializeShaderPacks()
    {
        foreach (var pack in ShaderPackCatalog.Packs)
        {
            var title = Text(pack.Id switch
            {
                ShaderPackCatalog.Anime4K => StringNames.ShaderPackAnime4K,
                ShaderPackCatalog.ArtCNN => StringNames.ShaderPackArtCNN,
                ShaderPackCatalog.CuNNy => StringNames.ShaderPackCuNNy,
                _ => StringNames.ShaderPackClassic,
            });
            var progress = new ProgressBar { Maximum = 100, MinWidth = 120, Visibility = Visibility.Collapsed };
            AutomationProperties.SetName(progress, title);
            var action = new Button();
            action.Click += async (_, _) =>
            {
                if (ViewModel.GetShaderPackActivity(pack.Id)?.Cancellation is not null)
                    ViewModel.CancelShaderPackDownload(pack.Id);
                else
                    await ViewModel.ChangeShaderPackAsync(pack.Id, ShaderPackService.Shared.IsPackInstalled(pack.Id));
            };
            var content = new StackPanel { Spacing = 8 };
            content.Children.Add(progress);
            content.Children.Add(action);
            var card = new SettingsCard { Header = title, Content = content };
            _packCards.Add(pack.Id, new(pack, card, progress, action));
            ShaderPacksExpander.Items.Add(card);
        }
    }

    private void RefreshShaderPackCards()
    {
        foreach (var card in _packCards.Values)
            RefreshShaderPackCard(card);
        RefreshShaderTierAvailability();
    }

    private void OnShaderPackActivityChanged(string packId)
    {
        if (!_loaded || !_packCards.TryGetValue(packId, out var card)) return;
        RefreshShaderPackCard(card);
        if (ViewModel.GetShaderPackActivity(packId) is { Cancellation: null, Removing: false })
            RefreshShaderTierAvailability();
    }

    private void RefreshShaderPackCard(PackCard row)
    {
        var activity = ViewModel.GetShaderPackActivity(row.Pack.Id);
        var downloading = activity?.Cancellation is not null;
        var cancelling = activity?.Cancellation?.IsCancellationRequested == true;
        var removing = activity?.Removing == true;
        var installed = !downloading && !removing && ShaderPackService.Shared.IsPackInstalled(row.Pack.Id);
        var status = Text((downloading, cancelling, removing, installed) switch
        {
            (true, true, _, _) => StringNames.ShaderPackCancelling,
            (true, false, _, _) => StringNames.ShaderPackDownloading,
            (_, _, true, _) => StringNames.ShaderPackRemoving,
            (_, _, _, true) => StringNames.ShaderPackInstalled,
            _ => StringNames.ShaderPackNotInstalled,
        });
        if (activity?.Failed == true)
            status += $" · {Text(StringNames.ShaderPackFailed)}";
        row.Card.Description = string.Format(Text(StringNames.ShaderPackSizeStatus), row.Pack.ByteSize / (1024d * 1024d), status);
        row.Progress.Visibility = downloading ? Visibility.Visible : Visibility.Collapsed;
        row.Progress.Value = activity?.Percent ?? 0;
        row.Action.IsEnabled = !cancelling && !removing;
        row.Action.Content = Text(downloading ? StringNames.ShaderPackCancel : installed || removing ? StringNames.ShaderPackRemove : StringNames.ShaderPackDownload);
        AutomationProperties.SetName(row.Action, $"{row.Card.Header} · {row.Action.Content}");
    }

    private void RefreshShaderTierAvailability()
    {
        SetAvailability(Anime4KBox, Anime4KCard, ShaderPackCatalog.Anime4K, StringNames.ShaderAnime4KDescription, builtInTier: true);
        SetAvailability(ArtCNNBox, ArtCNNCard, ShaderPackCatalog.ArtCNN, StringNames.ShaderArtCNNDescription);
        SetAvailability(Nnedi3Box, Nnedi3Card, ShaderPackCatalog.Classic, StringNames.ShaderNnedi3Description);
        SetAvailability(RavuBox, RavuCard, ShaderPackCatalog.Classic, StringNames.ShaderRavuDescription, builtInTier: true);
        SetAvailability(CuNNyBox, CuNNyCard, ShaderPackCatalog.CuNNy, StringNames.ShaderCuNNyDescription);

        static void SetAvailability(ComboBox box, SettingsCard card, string packId, StringNames description, bool builtInTier = false)
        {
            var installed = ShaderPackService.Shared.IsPackInstalled(packId);
            for (var i = 1; i < box.Items.Count; i++)
                ((ComboBoxItem)box.Items[i]).IsEnabled = installed || (builtInTier && i == 1);
            card.Description = installed ? Text(description) :
                $"{Text(description)} {Text(builtInTier ? StringNames.ShaderPackMoreTiers : StringNames.ShaderPackRequired)}";
        }
    }

    private async void OnOpenCustomFolderClick(object sender, RoutedEventArgs e)
    {
        bool opened;
        try
        {
            var folder = await ShaderPackService.Shared.GetCustomShaderDirectoryAsync();
            opened = await Launcher.LaunchFolderAsync(folder);
        }
        catch (Exception) { opened = false; }
        CustomShaderCard.Description = Text(opened ? StringNames.ShaderCustomFolderDescription : StringNames.ShaderCustomFolderOpenFailed);
    }

    private void OnRefreshCustomShadersClick(object sender, RoutedEventArgs e) => RefreshCustomShaders();

    private void RefreshCustomShaders()
    {
        string[] files;
        try { files = ShaderPackService.Shared.ListCustomShaders(); }
        catch (IOException)
        {
            CustomShaderCard.Description = Text(StringNames.ShaderCustomFolderRefreshFailed);
            return;
        }
        catch (UnauthorizedAccessException)
        {
            CustomShaderCard.Description = Text(StringNames.ShaderCustomFolderRefreshFailed);
            return;
        }

        _refreshingCustomFiles = true;
        try
        {
            var selected = _preferences.CustomSelection.CustomShaderFile;
            _customFiles = [null, .. files];
            var labels = new List<string> { Text(StringNames.ShaderOff) };
            labels.AddRange(files);
            var selectedIndex = Array.FindIndex(_customFiles, name => string.Equals(name, selected, StringComparison.OrdinalIgnoreCase));
            if (selectedIndex < 0)
            {
                selectedIndex = _customFiles.Length;
                _customFiles = [.. _customFiles, selected];
                labels.Add(string.Format(Text(StringNames.ShaderCustomFileMissing), selected));
            }

            CustomShaderBox.ItemsSource = labels;
            CustomShaderBox.SelectedIndex = selectedIndex;
            CustomShaderCard.Description = Text(StringNames.ShaderCustomFolderDescription);
        }
        finally { _refreshingCustomFiles = false; }
    }

    private void OnCustomShaderChanged(object sender, SelectionChangedEventArgs e)
    {
        var index = CustomShaderBox.SelectedIndex;
        if (_loaded && !_refreshingCustomFiles && index >= 0 && index < _customFiles.Length)
            SaveCustom(_preferences.CustomSelection with { CustomShaderFile = _customFiles[index] });
    }
}
