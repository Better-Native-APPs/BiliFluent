// Copyright (c) BiliFluent. All rights reserved.

using System.Net;

namespace Richasy.BiliKernel.Services.Search.Core;

internal static class SearchResultText
{
    internal static string Decode(string title)
        => WebUtility.HtmlDecode(title.Replace("<em class=\"keyword\">", string.Empty).Replace("</em>", string.Empty));
}
