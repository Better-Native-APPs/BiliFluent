// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.Controls.Player;
using BiliCopilot.UI.Models.Constants;
using BiliCopilot.UI.Toolkits;
using System.Globalization;
using Richasy.MpvKernel.Core.Enums;

namespace BiliCopilot.UI.Controls.Core;

/// <summary>Localized names shared by the native player control bars.</summary>
internal static class PlayerAccessibilityNames
{
    public static string Title(string? title) => Label(StringNames.VideoTitleNameFormat, title);

    public static string UpName(string? name) => Label(StringNames.VideoUpNameFormat, name);

    public static string UpButton(string? name) => Label(StringNames.VideoUpButtonNameFormat, name);

    public static string Position(string? value) => Label(StringNames.PlayerPositionNameFormat, value);

    public static string Duration(string? value) => Label(StringNames.PlayerDurationNameFormat, value);

    public static string DurationSeconds(double value)
        => Duration(TimeSpan.FromSeconds(value).ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture));

    public static string PreviewPosition(double value)
        => Label(StringNames.PlayerPreviewPositionNameFormat, TimeSpan.FromSeconds(value).ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture));

    public static string Mute(bool isMuted)
        => ResourceToolkit.GetLocalizedString(isMuted ? StringNames.Unmute : StringNames.Mute);

    public static string PlayPause(bool isPlaying)
        => ResourceToolkit.GetLocalizedString(isPlaying ? StringNames.Pause : StringNames.Play);

    public static string PlaybackStatus(MpvPlayerState state, bool connecting, bool loading)
        => connecting ? ResourceToolkit.GetLocalizedString(StringNames.Connecting)
            : state is MpvPlayerState.Buffering or MpvPlayerState.Seeking
                ? CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "zh" ? "缓冲中" : "Buffering"
            : loading ? ResourceToolkit.GetLocalizedString(StringNames.Loading)
            : state == MpvPlayerState.Playing ? ResourceToolkit.GetLocalizedString(StringNames.PlayerPlayingStatus)
            : state == MpvPlayerState.Paused ? ResourceToolkit.GetLocalizedString(StringNames.PlayerPausedStatus)
            : state.ToString();

    public static string MuteStatus(bool isMuted)
        => ResourceToolkit.GetLocalizedString(isMuted ? StringNames.PlayerMutedStatus : StringNames.PlayerSoundOnStatus);

    public static string SwitchStatus(bool enabled)
        => ResourceToolkit.GetLocalizedString(enabled ? StringNames.PlayerEnabledStatus : StringNames.PlayerDisabledStatus);

    public static string Speed(double value)
        => $"{ResourceToolkit.GetLocalizedString(StringNames.PlaybackRate)}: {value.ToString("0.##", CultureInfo.CurrentCulture)}x";

    private static string Label(StringNames key, string? value)
        => VideoAccessibilityFormatter.FormatLabel(ResourceToolkit.GetLocalizedString(key), value);
}
