// Copyright (c) BiliFluent. All rights reserved.
// Licensed under the MIT License.

using System.Text.Json.Serialization;

namespace Richasy.BiliKernel.Models.Media;

/// <summary>A node in a Stein interactive video graph.</summary>
public sealed class InteractiveEdgeInfo
{
    /// <summary>The ID of this edge in the graph.</summary>
    [JsonPropertyName("edge_id")] public long EdgeId { get; set; }
    /// <summary>The authored node title.</summary>
    [JsonPropertyName("title")] public string? Title { get; set; }
    /// <summary>Whether this node is an ending (1).</summary>
    [JsonPropertyName("is_leaf")] public int IsLeaf { get; set; }
    /// <summary>Optional visitor identifier to use for later requests in this graph.</summary>
    [JsonPropertyName("buvid")] public string? Buvid { get; set; }
    /// <summary>The optional nested question group.</summary>
    [JsonPropertyName("edges")] public InteractiveEdgeQuestions? Edges { get; set; }
    /// <summary>Variables supplied with this edge.</summary>
    [JsonPropertyName("hidden_vars")] public IReadOnlyList<InteractiveHiddenVar>? HiddenVars { get; set; }
    /// <summary>The route as reported by the server.</summary>
    [JsonPropertyName("story_list")] public IReadOnlyList<InteractiveStoryNode>? StoryList { get; set; }
    /// <summary>Optional metadata about upcoming segments.</summary>
    [JsonPropertyName("preload")] public InteractivePreload? Preload { get; set; }

    /// <summary>The coordinate basis for this edge's hotspots.</summary>
    [JsonIgnore] public InteractiveDimension? Dimension => Edges?.Dimension;
    /// <summary>The optional authored skin for this edge.</summary>
    [JsonIgnore] public InteractiveSkin? Skin => Edges?.Skin;
    /// <summary>Questions on this edge in authored order.</summary>
    [JsonIgnore] public IReadOnlyList<InteractiveQuestion> Questions => Edges?.Questions ?? [];
    /// <summary>Segments suggested for preload by the server.</summary>
    [JsonIgnore] public IReadOnlyList<InteractivePreloadVideo> PreloadVideos => Preload?.Videos ?? [];
}

/// <summary>Stein's nested question group.</summary>
public sealed class InteractiveEdgeQuestions
{
    /// <summary>The authored coordinate basis.</summary>
    [JsonPropertyName("dimension")] public InteractiveDimension? Dimension { get; set; }
    /// <summary>The questions scheduled for the current segment.</summary>
    [JsonPropertyName("questions")] public IReadOnlyList<InteractiveQuestion>? Questions { get; set; }
    /// <summary>The optional authored visual skin.</summary>
    [JsonPropertyName("skin")] public InteractiveSkin? Skin { get; set; }
}

/// <summary>Optional authored visual skin for Stein choices and HUD.</summary>
public sealed class InteractiveSkin
{
    /// <summary>The optional 619x372 sprite sheet image URL.</summary>
    [JsonPropertyName("choice_image")] public string? ChoiceImage { get; set; }
    /// <summary>The optional choice text color in RRGGBBAA hex format.</summary>
    [JsonPropertyName("title_text_color")] public string? TitleTextColor { get; set; }
    /// <summary>The optional choice text shadow color in RRGGBBAA hex format.</summary>
    [JsonPropertyName("title_shadow_color")] public string? TitleShadowColor { get; set; }
    /// <summary>The optional countdown bar color in RRGGBBAA hex format.</summary>
    [JsonPropertyName("progressbar_color")] public string? ProgressbarColor { get; set; }
    /// <summary>The optional countdown bar shadow color in RRGGBBAA hex format.</summary>
    [JsonPropertyName("progressbar_shadow_color")] public string? ProgressbarShadowColor { get; set; }
}

/// <summary>Coordinate basis of authored on-video choices.</summary>
public sealed class InteractiveDimension
{
    /// <summary>The authored width in pixels.</summary>
    [JsonPropertyName("width")] public double Width { get; set; }
    /// <summary>The authored height in pixels.</summary>
    [JsonPropertyName("height")] public double Height { get; set; }
    /// <summary>The display rotation in degrees.</summary>
    [JsonPropertyName("rotate")] public int Rotate { get; set; }
    /// <summary>The optional sample aspect ratio as width:height.</summary>
    [JsonPropertyName("sar")] public string? Sar { get; set; }
}

/// <summary>A timed or end-of-segment Stein prompt.</summary>
public sealed class InteractiveQuestion
{
    /// <summary>The authored question ID.</summary>
    [JsonPropertyName("id")] public long Id { get; set; }
    /// <summary>The prompt type: automatic (0), list (1), positioned (2), or timed (3).</summary>
    [JsonPropertyName("type")] public int Type { get; set; }
    /// <summary>The optional prompt title.</summary>
    [JsonPropertyName("title")] public string? Title { get; set; }
    /// <summary>The remaining segment time when the prompt opens, in milliseconds.</summary>
    [JsonPropertyName("start_time_r")] public long StartTimeR { get; set; }
    /// <summary>The selection timeout in milliseconds, or −1 for no limit.</summary>
    [JsonPropertyName("duration")] public long Duration { get; set; } = -1;
    /// <summary>Whether to pause playback when this prompt opens (1).</summary>
    [JsonPropertyName("pause_video")] public int PauseVideo { get; set; }
    /// <summary>The authored fade-in duration in milliseconds.</summary>
    [JsonPropertyName("fade_in_time")] public long FadeInTime { get; set; }
    /// <summary>The authored fade-out duration in milliseconds.</summary>
    [JsonPropertyName("fade_out_time")] public long FadeOutTime { get; set; }
    /// <summary>The available options before applying conditions.</summary>
    [JsonPropertyName("choices")] public IReadOnlyList<InteractiveChoice>? Choices { get; set; }
}

/// <summary>A future edge and the expressions and presentation associated with it.</summary>
public sealed class InteractiveChoice
{
    /// <summary>The destination edge ID.</summary>
    [JsonPropertyName("id")] public long Id { get; set; }
    /// <summary>The destination segment CID.</summary>
    [JsonPropertyName("cid")] public long Cid { get; set; }
    /// <summary>The authored choice label.</summary>
    [JsonPropertyName("option")] public string? Option { get; set; }
    /// <summary>The expression controlling whether the choice is visible.</summary>
    [JsonPropertyName("condition")] public string? Condition { get; set; }
    /// <summary>The variable assignments executed on selection.</summary>
    [JsonPropertyName("native_action")] public string? NativeAction { get; set; }
    /// <summary>Whether the author marked this as the default choice (1).</summary>
    [JsonPropertyName("is_default")] public int IsDefault { get; set; }
    /// <summary>Whether the author hid this choice (1).</summary>
    [JsonPropertyName("is_hidden")] public int IsHidden { get; set; }
    /// <summary>The optional horizontal hotspot coordinate.</summary>
    [JsonPropertyName("x")] public double? X { get; set; }
    /// <summary>The optional vertical hotspot coordinate.</summary>
    [JsonPropertyName("y")] public double? Y { get; set; }
    /// <summary>The authored text alignment and horizontal anchor.</summary>
    [JsonPropertyName("text_align")] public int? TextAlign { get; set; }
    /// <summary>The optional authored styling code.</summary>
    [JsonPropertyName("option_style")] public int? OptionStyle { get; set; }
}

/// <summary>A variable value supplied by the server, including authored random values.</summary>
public sealed class InteractiveHiddenVar
{
    /// <summary>The variable identifier used by Stein expressions.</summary>
    [JsonPropertyName("id_v2")] public string? IdV2 { get; set; }
    /// <summary>The optional display name.</summary>
    [JsonPropertyName("name")] public string? Name { get; set; }
    /// <summary>The variable type: normal (1) or server-randomized (2).</summary>
    [JsonPropertyName("type")] public int Type { get; set; }
    /// <summary>The value supplied by the server.</summary>
    [JsonPropertyName("value")] public double Value { get; set; }
    /// <summary>Whether the author intended this variable to be shown (1).</summary>
    [JsonPropertyName("is_show")] public int IsShow { get; set; }
}

/// <summary>A node reported in Stein's remote route history.</summary>
public sealed class InteractiveStoryNode
{
    /// <summary>The story node ID.</summary>
    [JsonPropertyName("node_id")] public long NodeId { get; set; }
    /// <summary>The graph edge ID, when supplied.</summary>
    [JsonPropertyName("edge_id")] public long EdgeId { get; set; }
    /// <summary>The segment CID.</summary>
    [JsonPropertyName("cid")] public long Cid { get; set; }
    /// <summary>The authored story node title.</summary>
    [JsonPropertyName("title")] public string? Title { get; set; }
    /// <summary>The server's saved position in milliseconds.</summary>
    [JsonPropertyName("start_pos")] public long StartPosition { get; set; }
    /// <summary>Whether the server marked this node as current (1).</summary>
    [JsonPropertyName("is_current")] public int IsCurrent { get; set; }
    /// <summary>The server's route cursor.</summary>
    [JsonPropertyName("cursor")] public int Cursor { get; set; }
    /// <summary>The optional node thumbnail URL.</summary>
    [JsonPropertyName("cover")] public string? Cover { get; set; }
}

/// <summary>Optional Stein look-ahead hints.</summary>
public sealed class InteractivePreload
{
    /// <summary>The segments suggested for preload.</summary>
    [JsonPropertyName("video")] public IReadOnlyList<InteractivePreloadVideo>? Videos { get; set; }
}

/// <summary>A candidate video segment to preload.</summary>
public sealed class InteractivePreloadVideo
{
    /// <summary>The video AID.</summary>
    [JsonPropertyName("aid")] public long Aid { get; set; }
    /// <summary>The segment CID.</summary>
    [JsonPropertyName("cid")] public long Cid { get; set; }
}
