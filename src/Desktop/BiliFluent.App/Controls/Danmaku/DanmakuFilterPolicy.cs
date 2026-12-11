// Copyright (c) BiliFluent. All rights reserved.

using Richasy.BiliKernel.Models.Danmaku;
using System.Buffers;
using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Text.RegularExpressions;

namespace BiliCopilot.UI.Controls.Danmaku;

/// <summary>A normalized local or cloud blocklist entry.</summary>
public sealed record DanmakuFilterEntry(DanmakuFilterRuleType Type, string Text)
{
    /// <summary>Whether the entry is a regular expression.</summary>
    public bool IsRegex => Type == DanmakuFilterRuleType.Regex;
}

internal sealed class DanmakuFilterPolicy
{
    internal static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(50);
    internal static readonly IEqualityComparer<DanmakuFilterEntry> EntryComparer = new RuleComparer();
    internal static readonly DanmakuFilterPolicy Empty = new([]);

    private readonly SearchValues<string>? _keywords;
    private readonly ImmutableArray<Regex> _regexes;
    private readonly FrozenSet<string> _senderHashes;

    internal DanmakuFilterPolicy(IEnumerable<DanmakuFilterEntry> entries)
    {
        var keywords = new List<string>();
        var regexes = ImmutableArray.CreateBuilder<Regex>();
        var hashes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries.Distinct(EntryComparer))
        {
            switch (entry.Type)
            {
                case DanmakuFilterRuleType.Keyword:
                    keywords.Add(entry.Text);
                    break;
                case DanmakuFilterRuleType.Regex:
                    regexes.Add(new Regex(entry.Text, RegexOptions.Compiled | RegexOptions.CultureInvariant, RegexTimeout));
                    break;
                case DanmakuFilterRuleType.SenderHash:
                    hashes.Add(entry.Text);
                    break;
            }
        }

        if (keywords.Count > 0) _keywords = SearchValues.Create(keywords.ToArray(), StringComparison.OrdinalIgnoreCase);
        _regexes = regexes.ToImmutable();
        _senderHashes = hashes.ToFrozenSet(StringComparer.OrdinalIgnoreCase);
    }

    internal static bool IsWeightBlocked(int weight, int blockLevel)
        => weight > 0 && weight < blockLevel;

    internal bool IsBlocked(string text, string? senderHash = null)
    {
        if (senderHash is not null && _senderHashes.Contains(senderHash)) return true;
        if (_keywords is not null && text.AsSpan().ContainsAny(_keywords)) return true;
        foreach (var regex in _regexes)
        {
            try
            {
                if (regex.IsMatch(text)) return true;
            }
            catch (RegexMatchTimeoutException)
            {
                // A match that exceeded its budget is unknown; still try the other rules.
            }
        }

        return false;
    }

    internal static bool TryNormalize(DanmakuFilterRuleType type, string? text, out DanmakuFilterEntry entry)
    {
        entry = null!;
        if (string.IsNullOrWhiteSpace(text)) return false;
        if (type == DanmakuFilterRuleType.Regex)
        {
            try
            {
                // Keep regex text verbatim: whitespace at either end may be intentional.
                _ = new Regex(text, RegexOptions.CultureInvariant, RegexTimeout);
            }
            catch (ArgumentException)
            {
                return false;
            }
        }
        else if (type is DanmakuFilterRuleType.Keyword or DanmakuFilterRuleType.SenderHash)
        {
            text = text.Trim();
        }
        else
        {
            return false;
        }

        entry = new DanmakuFilterEntry(type, text);
        return true;
    }

    private sealed class RuleComparer : IEqualityComparer<DanmakuFilterEntry>
    {
        public bool Equals(DanmakuFilterEntry? x, DanmakuFilterEntry? y)
            => ReferenceEquals(x, y) || (x is not null && y is not null && x.Type == y.Type && Comparer(x.Type).Equals(x.Text, y.Text));

        public int GetHashCode(DanmakuFilterEntry obj) => HashCode.Combine(obj.Type, Comparer(obj.Type).GetHashCode(obj.Text));

        private static StringComparer Comparer(DanmakuFilterRuleType type)
            => type == DanmakuFilterRuleType.Regex ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;
    }
}
