// Copyright (c) BiliFluent. All rights reserved.

namespace Richasy.BiliKernel.Models.Danmaku;

/// <summary>Types of rule in the Bilibili danmaku blocklist.</summary>
public enum DanmakuFilterRuleType
{
    /// <summary>Case-insensitive keyword.</summary>
    Keyword = 0,

    /// <summary>Regular expression.</summary>
    Regex = 1,

    /// <summary>Hashed sender identifier.</summary>
    SenderHash = 2,
}

/// <summary>A rule from the account's cloud danmaku blocklist.</summary>
public sealed class DanmakuFilterRule(long id, DanmakuFilterRuleType type, string filter)
{
    /// <summary>The server's rule identifier.</summary>
    public long Id { get; } = id;

    /// <summary>The matching rule type.</summary>
    public DanmakuFilterRuleType Type { get; } = type;

    /// <summary>The server's rule text.</summary>
    public string Filter { get; } = filter;
}
