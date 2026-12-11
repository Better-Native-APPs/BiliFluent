// Copyright (c) BiliFluent. All rights reserved.

using Richasy.BiliKernel.Models.Danmaku;
using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BiliCopilot.UI.Controls.Danmaku;

internal enum DanmakuFilterUpdate
{
    Applied,
    Empty,
    InvalidRegex,
    Duplicate,
    SaveFailed,
}

internal sealed record DanmakuFilterData
{
    public ImmutableArray<DanmakuFilterEntry> LocalRules { get; init; } = [];
    public string? CloudAccount { get; init; }
    public ImmutableArray<DanmakuFilterEntry> CloudRules { get; init; } = [];
}

[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Metadata, IgnoreReadOnlyProperties = true)]
[JsonSerializable(typeof(DanmakuFilterData))]
internal sealed partial class DanmakuFilterJsonContext : JsonSerializerContext
{
}

// The application dispatcher owns mutations. Readers capture one immutable policy per render pass.
internal sealed class DanmakuFilterStore
{
    private readonly string _path;
    private DanmakuFilterData _data;
    private DanmakuFilterPolicy _policy;
    private string? _account;

    internal DanmakuFilterStore(string path, string? account)
    {
        _path = path;
        _data = Read(path);
        _account = account;
        _policy = BuildPolicy();
    }

    internal DanmakuFilterPolicy Policy => Volatile.Read(ref _policy);
    internal ImmutableArray<DanmakuFilterEntry> LocalRules => _data.LocalRules;
    internal int? CloudCount => HasCloudSnapshot ? _data.CloudRules.Length : null;
    internal event EventHandler? Changed;

    private bool HasCloudSnapshot => _account is not null && _account == _data.CloudAccount;

    internal DanmakuFilterUpdate Add(string text, bool isRegex)
    {
        if (string.IsNullOrWhiteSpace(text)) return DanmakuFilterUpdate.Empty;
        if (!DanmakuFilterPolicy.TryNormalize(isRegex ? DanmakuFilterRuleType.Regex : DanmakuFilterRuleType.Keyword, text, out var entry))
        {
            return DanmakuFilterUpdate.InvalidRegex;
        }

        if (_data.LocalRules.Contains(entry, DanmakuFilterPolicy.EntryComparer)) return DanmakuFilterUpdate.Duplicate;
        return Save(_data with { LocalRules = _data.LocalRules.Add(entry) });
    }

    internal DanmakuFilterUpdate Remove(DanmakuFilterEntry entry)
    {
        var rules = _data.LocalRules.Remove(entry);
        return rules == _data.LocalRules ? DanmakuFilterUpdate.Applied : Save(_data with { LocalRules = rules });
    }

    internal DanmakuFilterUpdate ReplaceCloud(string account, IReadOnlyList<DanmakuFilterRule> rules)
    {
        if (_account != account) return DanmakuFilterUpdate.Applied;
        var normalized = Normalize(rules.Select(rule => new DanmakuFilterEntry(rule.Type, rule.Filter)), fromCloud: true);
        if (HasCloudSnapshot && normalized.SequenceEqual(_data.CloudRules, DanmakuFilterPolicy.EntryComparer)) return DanmakuFilterUpdate.Applied;
        return Save(_data with { CloudAccount = account, CloudRules = normalized });
    }

    internal void UseAccount(string? account)
    {
        if (_account == account) return;
        _account = account;
        Publish();
    }

    private DanmakuFilterUpdate Save(DanmakuFilterData data)
    {
        try
        {
            var temp = _path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(data, DanmakuFilterJsonContext.Default.DanmakuFilterData));
            File.Move(temp, _path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return DanmakuFilterUpdate.SaveFailed;
        }

        _data = data;
        Publish();
        return DanmakuFilterUpdate.Applied;
    }

    private void Publish()
    {
        Volatile.Write(ref _policy, BuildPolicy());
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private DanmakuFilterPolicy BuildPolicy()
    {
        var cloudRules = HasCloudSnapshot ? _data.CloudRules : [];
        return _data.LocalRules.IsEmpty && cloudRules.IsEmpty
            ? DanmakuFilterPolicy.Empty : new DanmakuFilterPolicy(_data.LocalRules.Concat(cloudRules));
    }

    private static DanmakuFilterData Read(string path)
    {
        try
        {
            var data = JsonSerializer.Deserialize(File.ReadAllText(path), DanmakuFilterJsonContext.Default.DanmakuFilterData);
            if (data is not null)
            {
                return data with
                {
                    LocalRules = Normalize(data.LocalRules, fromCloud: false),
                    CloudRules = Normalize(data.CloudRules, fromCloud: true),
                };
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // Missing, unreadable and malformed files start with an empty blocklist.
        }

        return new DanmakuFilterData();
    }

    private static ImmutableArray<DanmakuFilterEntry> Normalize(IEnumerable<DanmakuFilterEntry> entries, bool fromCloud)
    {
        var result = ImmutableArray.CreateBuilder<DanmakuFilterEntry>();
        var seen = new HashSet<DanmakuFilterEntry>(DanmakuFilterPolicy.EntryComparer);
        foreach (var entry in entries)
        {
            if (entry is not null && (fromCloud || entry.Type != DanmakuFilterRuleType.SenderHash)
                && DanmakuFilterPolicy.TryNormalize(entry.Type, entry.Text, out var normalized)
                && seen.Add(normalized))
            {
                result.Add(normalized);
            }
        }

        return result.ToImmutable();
    }
}
