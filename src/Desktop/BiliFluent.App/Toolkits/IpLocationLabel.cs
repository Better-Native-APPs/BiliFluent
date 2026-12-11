// Copyright (c) BiliFluent. All rights reserved.

using BiliCopilot.UI.Models.Constants;
using System.Globalization;

namespace BiliCopilot.UI.Toolkits;

internal static class IpLocationLabel
{
    public static string? Format(string? region)
        => region is null
            ? null
            : string.Format(CultureInfo.CurrentCulture, ResourceToolkit.GetLocalizedString(StringNames.IpLocationLabelTemplate), region);
}
