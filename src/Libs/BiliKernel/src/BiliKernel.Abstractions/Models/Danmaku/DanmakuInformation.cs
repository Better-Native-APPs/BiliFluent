// Copyright (c) Richasy. All rights reserved.
// Licensed under the MIT License.

namespace Richasy.BiliKernel.Models.Danmaku;

/// <summary>
/// 弹幕信息.
/// </summary>
public sealed class DanmakuInformation
{
    /// <summary>
    /// Initializes a new instance of the <see cref="DanmakuInformation"/> class.
    /// </summary>
    public DanmakuInformation(
        string id,
        string content,
        int mode,
        double startPosition,
        uint color,
        int fontSize)
        : this(id, content, mode, startPosition, color, fontSize, null)
    {
    }

    /// <summary>
    /// Initializes a danmaku with the sender hash supplied by the server.
    /// </summary>
    public DanmakuInformation(
        string id,
        string content,
        int mode,
        double startPosition,
        uint color,
        int fontSize,
        string? senderHash)
        : this(id, content, mode, startPosition, color, fontSize, senderHash, 0)
    {
    }

    /// <summary>
    /// Initializes a danmaku with the server's sender hash and weight.
    /// </summary>
    public DanmakuInformation(
        string id,
        string content,
        int mode,
        double startPosition,
        uint color,
        int fontSize,
        string? senderHash,
        int weight)
    {
        Id = id;
        Content = content;
        Mode = mode;
        StartPosition = startPosition;
        Color = color;
        FontSize = fontSize;
        SenderHash = senderHash;
        Weight = weight;
    }

    /// <summary>
    /// 标识符.
    /// </summary>
    public string Id { get; }

    /// <summary>
    /// 内容.
    /// </summary>
    public string Content { get; }

    /// <summary>
    /// 弹幕模式.
    /// </summary>
    public int Mode { get; }

    /// <summary>
    /// 起始位置（秒）.
    /// </summary>
    public double StartPosition { get; }

    /// <summary>
    /// 弹幕颜色.
    /// </summary>
    public uint Color { get; }

    /// <summary>
    /// 文本字号.
    /// </summary>
    public int FontSize { get; }

    /// <summary>The hashed sender identifier, if supplied by the source.</summary>
    public string? SenderHash { get; }

    /// <summary>The server's smart block weight, or zero when unavailable.</summary>
    public int Weight { get; }

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is DanmakuInformation information && Id == information.Id;

    /// <inheritdoc/>
    public override int GetHashCode() => Id.GetHashCode();
}
