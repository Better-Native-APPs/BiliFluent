// Copyright (c) Richasy. All rights reserved.
// Licensed under the MIT License.

using Bilibili.Main.Community.Reply.V1;
using Richasy.BiliKernel.Adapters;
using Richasy.BiliKernel.Models;
using Richasy.BiliKernel.Models.Comment;
using Richasy.BiliKernel.Models.Content;
using Richasy.BiliKernel.Models.User;

namespace Richasy.BiliKernel.Services.Comment.Core.Adapters;

internal static class CommentAdapter
{
    public static CommentView ToCommentView(this MainListReply reply, string targetId, CommentTargetType type)
    {
        var upMid = reply.SubjectControl?.UpMid ?? 0;
        var comments = reply.Replies.Select(p => ToMainListCommentInformation(p, targetId, type, upMid)).ToList();
        var top = reply.UpTop ?? reply.VoteTop;
        var topComment = top is null ? null : ToMainListCommentInformation(top, targetId, type, upMid);
        return new CommentView(comments, targetId, topComment, reply.Cursor.IsEnd, reply.Cursor.Next);
    }

    public static CommentView ToCommentView(this DetailListReply reply, string targetId, CommentTargetType type)
    {
        var upMid = reply.SubjectControl?.UpMid ?? 0;
        var comments = reply.Root.Replies.Select(r => ToCommentInformation(r, targetId, type, upMid)).ToList();
        var topComment = ToCommentInformation(reply.Root, targetId, type, upMid);
        return new CommentView(comments, targetId, topComment, reply.Cursor.IsEnd, reply.Cursor.Next);
    }

    private static CommentInformation ToMainListCommentInformation(ReplyInfo info, string targetId, CommentTargetType type, long upMid)
    {
        var comment = ToCommentInformation(info, targetId, type, upMid);
        if (info.Replies.Count > 0)
        {
            comment.PreviewReplies = info.Replies.Select(r => ToCommentInformation(r, targetId, type, upMid)).ToArray();
        }

        return comment;
    }

    private static CommentInformation ToCommentInformation(ReplyInfo info, string targetId, CommentTargetType type, long upMid)
    {
        var id = info.Id.ToString();
        var rootId = info.Root.ToString();
        var control = info.ReplyControl;
        var isTop = control is { IsAdminTop: true } or { IsUpTop: true };
        var publishTime = DateTimeOffset.FromUnixTimeSeconds(info.Ctime).ToLocalTime();
        var member = info.Member;
        var authorMid = info.Mid > 0 ? info.Mid : member.Mid;
        var userProfile = UserAdapterBase.CreateUserProfile(member.Mid, member.Name, member.Face, 96d);
        var profileDetail = new UserDetailProfile(userProfile, default, (int)Math.Max(0, Math.Min(int.MaxValue, member.Level)), member.VipType > 0, member.IsSeniorMember > 0);
        var communityInfo = new CommentCommunityInformation(id, info.Like, (int)Math.Max(0, Math.Min(int.MaxValue, info.Count)), control?.Action == 1);
        var content = info.Content.ToEmoteText();
        return new CommentInformation(id, content, rootId, isTop, profileDetail, publishTime, communityInfo)
        {
            CommentId = targetId,
            CommentType = type,
            ParentId = info.Parent.ToString(),
            DialogId = info.Dialog.ToString(),
            IsUpAuthor = upMid > 0 && authorMid > 0 ? authorMid == upMid : null,
            ContentMetadata = CopyMetadata(info.Content),
            IpLocation = IpLocationText.Normalize(control?.Location),
            Vote = info.Content.ToCommentVote(),
        };
    }

    private static ContentMetadata CopyMetadata(Bilibili.Main.Community.Reply.V1.Content content)
    {
        var links = new List<ContentLink>();
        foreach (var pair in content.Urls)
        {
            var url = pair.Value;
            links.Add(new ContentLink("Content.Urls", pair.Key, url.Title, url.AppUrlSchema, extraPresent: url.Extra is not null, goodsItemId: url.Extra?.GoodsItemId, originalText: url.PcUrl));
        }

        var rich = content.RichText;
        if (rich?.Note is { } note)
        {
            links.Add(new ContentLink("Content.RichText.Note", null, note.Summary, note.ClickUrl));
            foreach (var image in note.Images)
            {
                links.Add(new ContentLink("Content.RichText.Note.Images", null, null, image));
            }
        }

        if (rich?.Opus is { } opus)
        {
            links.Add(new ContentLink("Content.RichText.Opus", opus.OpusId.ToString(), opus.Oid.ToString(), null, (int)opus.OpusType));
            foreach (var module in opus.Modules)
            {
                if (module.ModuleDesc is { } desc)
                {
                    links.Add(new ContentLink("Content.RichText.Opus.ModuleDesc", null, desc.Text, desc.JumpUri));
                }
            }
        }

        return new ContentMetadata(null, null, links, null, richTextKind: rich is null ? null : (int)rich.ItemCase);
    }
}
