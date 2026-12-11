// Copyright (c) Richasy. All rights reserved.
// Licensed under the MIT License.

using Richasy.BiliKernel.Models.Appearance;
using Richasy.BiliKernel.Models.User;

namespace Richasy.BiliKernel.Models.Comment;

/// <summary>
/// 评论信息.
/// </summary>
public sealed class CommentInformation
{
    /// <summary>Copied optional server evidence, excluded from legacy JSON.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public Richasy.BiliKernel.Models.Content.ContentMetadata? ContentMetadata { get; set; }

    /// <summary>
    /// Initializes a new instance of the <see cref="CommentInformation"/> class.
    /// </summary>
    /// <param name="id">评论 Id.</param>
    /// <param name="content">评论内容.</param>
    /// <param name="rootId">根评论 Id.</param>
    /// <param name="isTop">是否置顶.</param>
    /// <param name="user">发布者.</param>
    /// <param name="publishTime">发布时间.</param>
    /// <param name="communityInformation">社区信息.</param>
    public CommentInformation(
        string id,
        EmoteText content,
        string rootId,
        bool isTop,
        UserDetailProfile user,
        DateTimeOffset publishTime,
        CommentCommunityInformation? communityInformation = default)
    {
        Id = id;
        Content = content;
        RootId = rootId;
        IsTop = isTop;
        User = user;
        PublishTime = publishTime;
        CommunityInformation = communityInformation;
    }

    /// <summary>
    /// 评论 Id.
    /// </summary>
    public string Id { get; }

    /// <summary>
    /// 评论内容.
    /// </summary>
    public EmoteText Content { get; }

    /// <summary>
    /// 根评论 Id.
    /// </summary>
    public string RootId { get; }

    /// <summary>直接父评论 Id；平台未提供父评论时为空.</summary>
    public string? ParentId
    {
        get;
        set => field = value is "0" || value == Id ? null : value;
    }

    /// <summary>会话 Id；平台未提供会话时为空.</summary>
    public string? DialogId
    {
        get;
        set => field = value is "0" ? null : value;
    }

    /// <summary>主列表随顶层评论返回的回复预览.</summary>
    public IReadOnlyList<CommentInformation>? PreviewReplies { get; set; }

    /// <summary>作者是否为内容发布者；平台未提供所需信息时为空.</summary>
    public bool? IsUpAuthor { get; set; }

    /// <summary>
    /// 是否置顶.
    /// </summary>
    public bool IsTop { get; }

    /// <summary>
    /// 评论发布者.
    /// </summary>
    public UserDetailProfile User { get; }

    /// <summary>
    /// 发布时间.
    /// </summary>
    public DateTimeOffset PublishTime { get; }

    /// <summary>发布时平台公开的 IP 属地，缺失时为空.</summary>
    public string? IpLocation { get; set; }

    /// <summary>
    /// 社区信息.
    /// </summary>
    public CommentCommunityInformation? CommunityInformation { get; }

    /// <summary>
    /// 评论附带的投票. 正文里的 {vote:Id} 占位符已从 <see cref="Content"/> 中移除，没有投票时为 null.
    /// </summary>
    public CommentVote? Vote { get; set; }

    /// <summary>
    /// 评论区类型.
    /// </summary>
    public CommentTargetType CommentType { get; set; }

    /// <summary>
    /// 评论区 Id.
    /// </summary>
    public string CommentId { get; set; }

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is CommentInformation information && Id == information.Id;

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(Id);
}
