// Copyright (c) BiliFluent. All rights reserved.

using System.Collections.ObjectModel;
using System.Globalization;
using Richasy.BiliKernel.Models.Media;

namespace BiliCopilot.UI.Features.Playback.Interaction;

internal sealed record StoryNodeEntry(long EdgeId, long Cid, string? Title, string? ChosenOptionText,
    int QuestionIndex, IReadOnlyDictionary<string, double> VarsSnapshot);

internal sealed record InteractiveVisibleVariable(string Id, string Name, double Value)
{
    internal string FormattedValue => FormatValue(Value);

    internal static string FormatValue(double value)
    {
        if (!double.IsFinite(value)) return "0";
        var rounded = Math.Round(value);
        if (Math.Abs(value - rounded) < 1e-9 && rounded is >= -1e15 and <= 1e15)
            return ((long)rounded).ToString(CultureInfo.InvariantCulture);
        return value.ToString("0.##", CultureInfo.InvariantCulture);
    }
}

internal sealed record InteractiveTransition(InteractiveEdgeInfo Edge, long Cid, InteractiveChoice? Choice = null, int? HistoryIndex = null);

internal sealed record InteractivePrompt(InteractiveQuestion? Question, IReadOnlyList<InteractiveChoice> Choices,
    bool IsEnding, long OpenedAt, long Duration);

internal readonly record struct InteractiveStep(InteractiveChoice? AutoChoice, bool Pause, double Countdown);

internal sealed class InteractiveGraphSession(string videoId, long graphVersion, string? buvid = null)
{
    private readonly List<StoryNodeEntry> _route = [];
    private readonly Dictionary<string, double> _vars = new(StringComparer.Ordinal);
    private readonly List<(string Key, string Name)> _visibleDefinitions = [];
    private IReadOnlyList<InteractiveVisibleVariable> _visibleVariables = [];
    private int _questionIndex;
    private bool _pauseIssued;

    internal string VideoId { get; } = videoId;
    internal long GraphVersion { get; } = graphVersion;
    internal string? Buvid { get; private set; } = buvid;
    internal InteractiveEdgeInfo? Edge { get; private set; }
    internal InteractiveSkin? CurrentSkin { get; private set; }
    internal InteractivePrompt? Prompt { get; private set; }
    internal IReadOnlyList<StoryNodeEntry> LocalRouteHistory => _route.AsReadOnly();
    internal IReadOnlyList<InteractiveVisibleVariable> VisibleVariables => _visibleVariables;

    internal void Enter(InteractiveTransition transition)
    {
        var (edge, cid, choice, historyIndex) = transition;
        if (historyIndex is int index)
        {
            var entry = _route[index];
            _route.RemoveRange(index + 1, _route.Count - index - 1);
            _route[index] = entry with { ChosenOptionText = null };
            _vars.Clear();
            foreach (var (name, value) in entry.VarsSnapshot) _vars.Add(name, value);
            _questionIndex = entry.QuestionIndex;
        }
        else
        {
            if (choice is not null && _route.Count > 0)
            {
                _route[^1] = _route[^1] with { ChosenOptionText = choice.Option, QuestionIndex = _questionIndex };
                InteractiveExpressionEvaluator.TryApply(choice.NativeAction, _vars);
            }

            // The server supplies defaults on each edge. Keep our locally mutated normal values;
            // new visits take the random value sent for that edge, never a client-generated value.
            foreach (var variable in edge.HiddenVars ?? [])
            {
                if (string.IsNullOrWhiteSpace(variable.IdV2) || !double.IsFinite(variable.Value)) continue;
                var name = NormalizeVariableId(variable.IdV2);
                if (variable.Type == 2) _vars[name] = variable.Value;
                else _vars.TryAdd(name, variable.Value);
            }

            _questionIndex = 0;
            _route.Add(new(edge.EdgeId, cid, edge.Title, null, _questionIndex,
                new ReadOnlyDictionary<string, double>(new Dictionary<string, double>(_vars, StringComparer.Ordinal))));
        }

        if (!string.IsNullOrWhiteSpace(edge.Buvid)) Buvid = edge.Buvid;
        Edge = edge;
        if (edge.Skin is not null) CurrentSkin = edge.Skin;
        RefreshVisibleVariables(edge);
        Prompt = null;
        _pauseIssued = false;
    }

    private void RefreshVisibleVariables(InteractiveEdgeInfo edge)
    {
        if (edge.HiddenVars is { Count: > 0 } supplied)
        {
            _visibleDefinitions.Clear();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var variable in supplied)
            {
                if (variable.IsShow != 1 || string.IsNullOrWhiteSpace(variable.IdV2) || string.IsNullOrWhiteSpace(variable.Name)) continue;
                var key = NormalizeVariableId(variable.IdV2);
                if (seen.Add(key)) _visibleDefinitions.Add((key, variable.Name.Trim()));
            }
        }

        if (_visibleDefinitions.Count == 0)
        {
            _visibleVariables = [];
            return;
        }

        var list = new List<InteractiveVisibleVariable>(_visibleDefinitions.Count);
        foreach (var (key, name) in _visibleDefinitions)
        {
            var value = _vars.TryGetValue(key, out var current) && double.IsFinite(current) ? current : 0d;
            list.Add(new(key, name, value));
        }

        _visibleVariables = list.AsReadOnly();
    }

    private static string NormalizeVariableId(string id)
        => id.StartsWith('$') ? id : "$" + id;

    internal InteractiveStep Advance(double position, double duration, bool atEnd, long clockMilliseconds)
    {
        if (Edge is not { } edge) return default;
        DismissPromptOutsideWindow(position, duration, atEnd);
        if (Prompt is null)
        {
            while (edge.IsLeaf == 0 && _questionIndex < edge.Questions.Count)
            {
                var question = edge.Questions[_questionIndex];
                var choices = GetChoices(question);
                if (choices.Length == 0) { ++_questionIndex; continue; }

                // start_time_r is the remaining time in the segment, in milliseconds.
                if (!atEnd && (duration <= 0 || (duration - position) * 1000 > Math.Max(0, question.StartTimeR)))
                    return default;
                Prompt = new(question, choices, false, clockMilliseconds, question.Duration);
                break;
            }

            if (Prompt is null && atEnd) Prompt = new(null, [], true, clockMilliseconds, -1);
        }

        if (Prompt is not { } prompt) return default;
        var defaultChoice = prompt.Choices.FirstOrDefault(choice => choice.IsDefault == 1);
        if (prompt.Question?.Type == 0 && (defaultChoice ?? (prompt.Choices.Count == 1 ? prompt.Choices[0] : null)) is { } automatic)
            return new(automatic, true, 0);

        var remaining = prompt.Duration > 0
            ? Math.Clamp(1d - ((double)clockMilliseconds - prompt.OpenedAt) / prompt.Duration, 0, 1)
            : 0;
        if (prompt.Duration > 0 && remaining == 0 && defaultChoice is not null)
            return new(defaultChoice, true, 0);

        var pause = !_pauseIssued && (atEnd || prompt.Question?.PauseVideo == 1);
        _pauseIssued |= pause;
        return new(null, pause, remaining);
    }

    internal bool DismissPromptOutsideWindow(double position, double duration, bool atEnd)
    {
        if (Prompt is not { } active || atEnd) return false;
        var beforeQuestion = active.Question is { } question && duration > 0
            && (duration - position) * 1000 > Math.Max(0, question.StartTimeR) + 250;
        if (!active.IsEnding && !beforeQuestion) return false;

        // Rewinding cancels this visit's pause and countdown. Keep a small margin for position jitter.
        Prompt = null;
        _pauseIssued = false;
        return true;
    }

    private InteractiveChoice[] GetChoices(InteractiveQuestion question)
    {
        var available = question.Choices?.Where(choice => choice.Id > 0 && choice.Cid > 0).ToArray() ?? [];
        var visible = available.Where(choice => choice.IsHidden == 0 &&
            (string.IsNullOrWhiteSpace(choice.Condition)
                || !InteractiveExpressionEvaluator.TryEvaluate(choice.Condition, _vars, out var result)
                || result != 0)).ToArray();
        if (visible.Length > 0 || available.Length == 0) return visible;
        return [available.FirstOrDefault(choice => choice.IsDefault == 1) ?? available[0]];
    }

    // At a stale graph boundary an old edge ID is meaningless. Re-query the version and try only
    // the root, even if either of the two attempts was itself a root request.
    internal static async Task<(InteractiveGraphSession Session, InteractiveEdgeInfo Edge, bool Restarted)> ResolveEdgeAsync(
        InteractiveGraphSession session, long edgeId,
        Func<long, long, string?, CancellationToken, Task<InteractiveEdgeInfo>> fetchEdge,
        Func<CancellationToken, Task<long>> refreshVersion, CancellationToken cancellationToken)
    {
        try
        {
            return (session, await fetchEdge(session.GraphVersion, edgeId, session.Buvid, cancellationToken), false);
        }
        catch (InteractiveGraphException ex) when (ex.IsStaleGraphVersion)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var graphVersion = await refreshVersion(cancellationToken);
            var replacement = new InteractiveGraphSession(session.VideoId, graphVersion);
            var root = await fetchEdge(graphVersion, 0, null, cancellationToken);
            return (replacement, root, true);
        }
    }
}
