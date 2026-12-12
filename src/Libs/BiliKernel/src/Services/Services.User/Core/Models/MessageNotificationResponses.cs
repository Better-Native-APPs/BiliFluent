// Copyright (c) Bili Copilot. All rights reserved.

using System.Text.Json.Serialization;

namespace Richasy.BiliKernel.Services.User.Core.Models;

internal sealed class UnreadResponse
{
    [JsonPropertyName("code")] public int? Code { get; set; }
    [JsonPropertyName("data")] public UnreadData? Data { get; set; }
}

internal sealed class UnreadData
{
    [JsonPropertyName("at")] public int? At { get; set; }
    [JsonPropertyName("reply")] public int? Reply { get; set; }
    [JsonPropertyName("like")] public int? Like { get; set; }
    [JsonPropertyName("sys_msg")] public int? System { get; set; }
}

internal sealed class PersonalUnreadResponse
{
    [JsonPropertyName("code")] public int? Code { get; set; }
    [JsonPropertyName("data")] public PersonalUnreadData? Data { get; set; }
}

internal sealed class PersonalUnreadData
{
    [JsonPropertyName("follow_unread")] public int? FollowUnread { get; set; }
    [JsonPropertyName("unfollow_unread")] public int? UnfollowUnread { get; set; }
}

internal sealed class SystemMessagesResponse
{
    [JsonPropertyName("code")] public int? Code { get; set; }
    [JsonPropertyName("data")] public List<SystemMessageData?>? Data { get; set; }
}

internal sealed class SystemMessageData
{
    [JsonPropertyName("id")] public long? Id { get; set; }
    [JsonPropertyName("cursor")] public long? Cursor { get; set; }
    [JsonPropertyName("title")] public string? Title { get; set; }
    [JsonPropertyName("content")] public string? Content { get; set; }
    [JsonPropertyName("time_at")] public string? TimeAt { get; set; }
}

internal sealed class MarkReadResponse
{
    [JsonPropertyName("code")] public int? Code { get; set; }
}

[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(UnreadResponse))]
[JsonSerializable(typeof(PersonalUnreadResponse))]
[JsonSerializable(typeof(SystemMessagesResponse))]
[JsonSerializable(typeof(MarkReadResponse))]
internal sealed partial class MessageNotificationJsonContext : JsonSerializerContext;
