// Copyright (c) BiliFluent. All rights reserved.

namespace BiliCopilot.UI.Toolkits;

[Flags]
internal enum PlayerSideSection
{
    None = 0,
    Information = 1,
    Comments = 2,
    Related = 4,
}

internal static class PlayerSideSectionPolicy
{
    public static PlayerSideSection Parse(int value)
        => (PlayerSideSection)value & (PlayerSideSection.Information | PlayerSideSection.Comments | PlayerSideSection.Related);

    public static bool IsVisible(PlayerSideSection hidden, PlayerSideSection section) => (hidden & section) == 0;

    public static PlayerSideSection SetVisibility(PlayerSideSection hidden, PlayerSideSection section, bool isVisible)
        => isVisible ? hidden & ~section : hidden | section;

    public static bool CanAutoPlayRelated(PlayerSideSection hidden, bool autoPlayEnabled)
        => autoPlayEnabled && IsVisible(hidden, PlayerSideSection.Related);
}
