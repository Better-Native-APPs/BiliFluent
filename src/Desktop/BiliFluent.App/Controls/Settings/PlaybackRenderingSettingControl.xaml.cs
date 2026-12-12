// Copyright (c) BiliFluent. All rights reserved.

using BiliCopilot.UI.Features.Playback;
using BiliCopilot.UI.Models.Constants;
using BiliCopilot.UI.Toolkits;

namespace BiliCopilot.UI.Controls.Settings;

public sealed partial class PlaybackRenderingSettingControl : SettingsPageControlBase
{
    private bool _loaded;

    public PlaybackRenderingSettingControl()
    {
        InitializeComponent();
        var unset = Text(StringNames.Unset);
        Configure<Anime4KMode>(Anime4KBox, PlaybackRenderingPreferences.Anime4KKey,
            [unset, Text(StringNames.Anime4KALow), Text(StringNames.Anime4KBLow), Text(StringNames.Anime4KCLow),
                Text(StringNames.Anime4KAALow), Text(StringNames.Anime4KBBLow), Text(StringNames.Anime4KCALow),
                Text(StringNames.Anime4KAHigh), Text(StringNames.Anime4KBHigh), Text(StringNames.Anime4KCHigh),
                Text(StringNames.Anime4KAAHigh), Text(StringNames.Anime4KBBHigh), Text(StringNames.Anime4KCAHigh)]);
        Configure<ArtCNNMode>(ArtCNNBox, PlaybackRenderingPreferences.ArtCNNKey,
            [unset, "C4F16", "C4F16 DN", "C4F16 DS", "C4F32", "C4F32 DN", "C4F32 DS", "Ani4K C4F32 i2", "AniSD C4F32 i4"]);
        Configure<Nnedi3Mode>(Nnedi3Box, PlaybackRenderingPreferences.Nnedi3Key,
            [unset, "NNS 32", "NNS 64", "NNS 128", "NNS 256"]);
        Configure<RavuMode>(RavuBox, PlaybackRenderingPreferences.RavuKey,
            [unset, "Lite AR R2", "Lite AR R3", "Lite AR R4", "Lite R2", "Lite R3", "Lite R4"]);
        Configure<VsrScale>(NvidiaVsrBox, PlaybackRenderingPreferences.NvidiaVsrKey,
            [unset, "1.5×", "2.0×", "3.0×", "4.0×"]);
    }

    protected override void OnControlLoaded()
    {
        var saved = ViewModel.ReadPlaybackRendering();
        Anime4KBox.SelectedIndex = (int)saved.Anime4K;
        ArtCNNBox.SelectedIndex = (int)saved.ArtCNN;
        Nnedi3Box.SelectedIndex = (int)saved.Nnedi3;
        RavuBox.SelectedIndex = (int)saved.Ravu;
        NvidiaVsrBox.SelectedIndex = (int)saved.NvidiaVsr;
        NvidiaVsrCard.Visibility = ViewModel.HasNvidiaGpu ? Visibility.Visible : Visibility.Collapsed;
        _loaded = true;
    }

    protected override void OnControlUnloaded() => _loaded = false;

    private void OnClearShadersClick(object sender, RoutedEventArgs e)
    {
        Anime4KBox.SelectedIndex = (int)Anime4KMode.None;
        ArtCNNBox.SelectedIndex = (int)ArtCNNMode.None;
        Nnedi3Box.SelectedIndex = (int)Nnedi3Mode.None;
        RavuBox.SelectedIndex = (int)RavuMode.None;
    }

    private void Configure<T>(ComboBox box, string key, string[] labels) where T : struct, Enum
    {
        var modes = Enum.GetValues<T>();
        box.ItemsSource = labels;
        box.SelectionChanged += (_, _) =>
        {
            var index = box.SelectedIndex;
            if (_loaded && index >= 0 && index < modes.Length)
                ViewModel.WritePlaybackRenderingMode(key, modes[index]);
        };
    }

    private static string Text(StringNames name) => ResourceToolkit.GetLocalizedString(name);
}
