// Copyright (c) BiliFluent. All rights reserved.

using Richasy.BiliKernel.Models.Danmaku;
using System.Text.Json;

namespace Richasy.BiliKernel.Services.Media.Core;

internal static class DanmakuFilterRuleParser
{
    internal static IReadOnlyList<DanmakuFilterRule>? Parse(string content)
    {
        try
        {
            using var document = JsonDocument.Parse(content);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("code", out var code) || code.ValueKind != JsonValueKind.Number
                || !code.TryGetInt32(out var status) || status != 0
                || !root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object
                || !data.TryGetProperty("rule", out var rules))
            {
                return null;
            }

            if (rules.ValueKind == JsonValueKind.Null) return [];
            if (rules.ValueKind != JsonValueKind.Array) return null;
            var result = new List<DanmakuFilterRule>();
            foreach (var rule in rules.EnumerateArray())
            {
                if (rule.ValueKind != JsonValueKind.Object
                    || !rule.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.Number || !id.TryGetInt64(out var ruleId)
                    || !rule.TryGetProperty("type", out var type) || type.ValueKind != JsonValueKind.Number
                    || !type.TryGetInt32(out var kind) || kind is < 0 or > 2
                    || !rule.TryGetProperty("filter", out var filter) || filter.ValueKind != JsonValueKind.String
                    || filter.GetString() is not { } text || string.IsNullOrWhiteSpace(text))
                {
                    continue;
                }

                result.Add(new DanmakuFilterRule(ruleId, (DanmakuFilterRuleType)kind, text));
            }

            return result;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
