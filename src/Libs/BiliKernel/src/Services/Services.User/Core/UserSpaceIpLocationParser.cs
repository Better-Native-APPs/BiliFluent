// Copyright (c) BiliFluent. All rights reserved.

using Richasy.BiliKernel.Models.User;
using System.Text.Json;

namespace Richasy.BiliKernel.Services.User.Core;

internal static class UserSpaceIpLocationParser
{
    public static string? Parse(JsonElement data)
    {
        var card = Get(data, "card");
        return ReadTags(Get(card, "space_tag")) ?? ReadTags(Get(card, "space_tag_bottom"));
    }

    private static string? ReadTags(JsonElement tags)
    {
        if (tags.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        foreach (var tag in tags.EnumerateArray())
        {
            if (Get(tag, "type") is { ValueKind: JsonValueKind.String } type && type.ValueEquals("location")
                && Get(tag, "title") is { ValueKind: JsonValueKind.String } title
                && IpLocationText.Normalize(title.GetString()) is { } region)
            {
                return region;
            }
        }

        return null;
    }

    private static JsonElement Get(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) ? value : default;
}
