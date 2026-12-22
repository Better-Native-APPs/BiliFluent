// Copyright (c) BiliFluent. All rights reserved.

using BiliCopilot.UI.ViewModels.Components;
using System.Collections.ObjectModel;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace BiliFluent.Mpv.RelayCheck;

/// <summary>Offline guards for native automation and unloaded comment subscribers.</summary>
internal static class UiaCommentChecks
{
    internal static void Run(Report report, Dictionary<string, string> options)
    {
        var root = options.GetValueOrDefault("root", Directory.GetCurrentDirectory());
        var sourceRoot = Path.Combine(root, "src");
        var sources = Directory.EnumerateFiles(sourceRoot, "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Split(Path.DirectorySeparatorChar).Any(part => part is "obj" or "bin" or "_build"))
            .Select(path => (Path: path, Text: File.ReadAllText(path)))
            .Where(source => !source.Path.Contains("RelayCheck", StringComparison.Ordinal))
            .ToArray();
        report.Check("UIA never force-creates peers", sources.All(source =>
            !Regex.IsMatch(source.Text, @"\bCreatePeerForElement\s*\(")));
        report.Check("UIA has no embedded card peers", sources.All(source =>
            !source.Text.Contains("EmbeddedCardAutomationPeer", StringComparison.Ordinal)));

        var eventCount = 0;
        var guarded = true;
        foreach (var (_, text) in sources)
        {
            var lastEvent = 0;
            foreach (Match match in Regex.Matches(text, @"\.RaiseAutomationEvent\(AutomationEvents\.LiveRegionChanged\)"))
            {
                eventCount++;
                var preceding = text[lastEvent..match.Index];
                guarded &= preceding.Contains("AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged)", StringComparison.Ordinal);
                lastEvent = match.Index + match.Length;
            }
        }
        report.Check("Every live event has a listener guard", guarded && eventCount == 6);
        report.Check("All custom peers expose partial CCW types", sources.All(source =>
            Regex.Matches(source.Text, @"[^\r\n]*class\s+\w+AutomationPeer[^\r\n]*")
                .All(match => match.Value.Contains("partial class", StringComparison.Ordinal))));

        string Read(string relative) => File.ReadAllText(Path.Combine(sourceRoot, relative));
        var main = Read("Desktop/BiliFluent.App/ViewModels/Components/CommentMainViewModel/CommentMainViewModel.cs");
        var clear = main[main.IndexOf("private void Clear()", StringComparison.Ordinal)..];
        var replacement = clear.IndexOf("Comments = new ObservableCollection<CommentDetailViewModel>()", StringComparison.Ordinal);
        var cleanup = clear.IndexOf("previousTop?.ClearCommand.Execute(default)", StringComparison.Ordinal);
        report.Check("Main reset replaces the source before detached cleanup",
            clear.Contains("var previousComments = Comments;", StringComparison.Ordinal)
            && clear.Contains("var previousSelected = SelectedItem;", StringComparison.Ordinal)
            && replacement >= 0 && cleanup > replacement
            && !clear.Contains("Comments.Clear(", StringComparison.Ordinal)
            && clear.Contains("CommentResetGuard.Run", StringComparison.Ordinal)
            && clear.Contains("LogWarning", StringComparison.Ordinal));
        var tree = Read("Desktop/BiliFluent.App/ViewModels/Components/CommentDetailViewModel/CommentDetailViewModel.Tree.cs");
        report.Check("Detail reset replaces both bound collections",
            tree.Contains("VisibleReplies = new(_visibleReplies)", StringComparison.Ordinal)
            && tree.Contains("Comments = new ObservableCollection<CommentItemViewModel>()", StringComparison.Ordinal)
            && !tree.Contains("Comments.Clear(", StringComparison.Ordinal)
            && !tree.Contains("_visibleReplies.Clear(", StringComparison.Ordinal));
        var overlay = Read("Desktop/BiliFluent.App/Controls/Core/PlayerOverlay.xaml.cs");
        report.Check("Overlay suppresses unchanged native properties",
            overlay.Contains("if (status == _lastAutomationStatus) return;", StringComparison.Ordinal)
            && overlay.Contains("_lastAutomationStatus = null;", StringComparison.Ordinal));

        var warnings = 0;
        var cleanups = 0;
        var previous = new ObservableCollection<Action>
        {
            () => throw new COMException("unloaded native subscriber", unchecked((int)0x80004005)),
            () => cleanups++,
        };
        var resets = 0;
        previous.CollectionChanged += (_, _) =>
        {
            resets++;
            throw new COMException("unloaded repeater", unchecked((int)0x80004005));
        };
        var current = previous;
        current = new ObservableCollection<Action>();
        foreach (var cleanupItem in previous)
            CommentResetGuard.Run(cleanupItem, _ => warnings++);
        report.Check("Replacement sends no Reset to old native subscriber",
            !ReferenceEquals(current, previous) && current.Count == 0 && previous.Count == 2 && resets == 0);
        report.Check("Detached COM failure warns and subsequent cleanup continues", warnings == 1 && cleanups == 1);
        var propagated = false;
        try
        {
            CommentResetGuard.Run(() => throw new InvalidOperationException("logic failure"), _ => warnings++);
        }
        catch (InvalidOperationException)
        {
            propagated = true;
        }
        report.Check("Reset guard does not hide unrelated logic failures", propagated && warnings == 1);
    }
}
