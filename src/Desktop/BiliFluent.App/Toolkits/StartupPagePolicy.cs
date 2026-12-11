// Copyright (c) BiliFluent. All rights reserved.

namespace BiliCopilot.UI.Toolkits;

internal enum StartupPageChoice
{
    RememberLast = 0,
    Popular = 1,
    Moment = 2,
    Video = 3,
    Live = 4,
    Anime = 5,
    Cinema = 6,
    Article = 7,
    Recommend = 8,
}

internal static class StartupPagePolicy
{
    public static StartupPageChoice Parse(int value)
        => Enum.IsDefined((StartupPageChoice)value) ? (StartupPageChoice)value : StartupPageChoice.RememberLast;

    public static string? ResolvePageKey(string? explicitPageKey, string? lastPageKey, IReadOnlyList<string> visiblePageKeys)
    {
        var requested = explicitPageKey ?? lastPageKey;
        return requested is not null && visiblePageKeys.Contains(requested, StringComparer.Ordinal)
            ? requested
            : visiblePageKeys.FirstOrDefault();
    }
}
