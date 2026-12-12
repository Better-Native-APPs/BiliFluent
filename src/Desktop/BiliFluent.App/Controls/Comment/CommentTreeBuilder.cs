// Copyright (c) Bili Copilot. All rights reserved.

namespace BiliCopilot.UI.Controls.Comment;

internal static class CommentTreeBuilder
{
    public static IReadOnlyList<Node<T>> Build<T>(
        T root,
        IEnumerable<T> replies,
        Func<T, string> getId,
        Func<T, string?> getParentId,
        int maxVisualDepth = 3)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxVisualDepth, 1);

        var rootEntry = new Entry<T>(root);
        var byId = new Dictionary<string, Entry<T>>(StringComparer.Ordinal) { [getId(root)] = rootEntry };
        var entries = new List<Entry<T>> { rootEntry };
        foreach (var reply in replies)
        {
            var entry = new Entry<T>(reply);
            if (byId.TryAdd(getId(reply), entry))
            {
                entries.Add(entry);
            }
        }

        for (var i = 1; i < entries.Count; i++)
        {
            var entry = entries[i];
            var parentId = getParentId(entry.Item);
            entry.Parent = !string.IsNullOrEmpty(parentId) && parentId != "0" && byId.TryGetValue(parentId, out var parent)
                ? parent
                : rootEntry;
        }

        // A node reached twice on the same walk is in a cycle. Promote every cycle member
        // to a direct reply, while retaining links from non-cycle children.
        for (var i = 1; i < entries.Count; i++)
        {
            var entry = entries[i];
            while (entry.Parent is not null && entry.Visit == 0)
            {
                entry.Visit = i;
                entry = entry.Parent;
            }

            if (entry.Visit != i)
            {
                continue;
            }

            var cycleStart = entry;
            do
            {
                var next = entry.Parent!;
                entry.Parent = rootEntry;
                entry = next;
            }
            while (entry != cycleStart);
        }

        // Attach in input order so siblings keep the server's order, even when a
        // child came in before its parent. A stack avoids recursion on long chains.
        for (var i = 1; i < entries.Count; i++)
        {
            entries[i].Parent!.Children.Add(entries[i]);
        }

        var ordered = new List<Entry<T>>(entries.Count);
        var stack = new Stack<Entry<T>>();
        stack.Push(rootEntry);
        while (stack.TryPop(out var entry))
        {
            ordered.Add(entry);
            for (var i = entry.Children.Count - 1; i >= 0; i--)
            {
                var child = entry.Children[i];
                child.Depth = Math.Min(entry.Depth + 1, maxVisualDepth);
                stack.Push(child);
            }
        }

        var nodes = new Node<T>[ordered.Count];
        for (var i = ordered.Count - 1; i >= 0; i--)
        {
            var entry = ordered[i];
            nodes[i] = new Node<T>(entry.Item, entry.Depth, entry.DescendantCount);
            if (entry.Parent is { } parent)
            {
                parent.DescendantCount += entry.DescendantCount + 1;
            }
        }

        return nodes;
    }

    public static IEnumerable<T> GetVisibleReplies<T>(IReadOnlyList<Node<T>> tree, Func<T, bool> isCollapsed)
    {
        if (tree.Count == 0 || isCollapsed(tree[0].Item))
        {
            yield break;
        }

        for (var i = 1; i < tree.Count; i++)
        {
            var node = tree[i];
            yield return node.Item;
            if (isCollapsed(node.Item))
            {
                i += node.DescendantCount;
            }
        }
    }

    public static string FormatTimeAndLocation(string? relativeTime, string? locationLabel)
    {
        var time = relativeTime?.Trim();
        var location = NormalizeLocation(locationLabel);
        if (string.IsNullOrEmpty(time))
        {
            return location ?? string.Empty;
        }

        return string.IsNullOrEmpty(location) ? time : $"{time} · {location}";
    }

    private static string? NormalizeLocation(string? locationLabel)
    {
        var span = locationLabel.AsSpan().Trim();
        if (span.IsEmpty)
        {
            return null;
        }

        if (span.StartsWith("IP属地", StringComparison.OrdinalIgnoreCase))
        {
            span = span[4..].TrimStart();
        }
        else if (span.StartsWith("IP 属地", StringComparison.OrdinalIgnoreCase))
        {
            span = span[5..].TrimStart();
        }

        span = span.TrimStart('：', ':').Trim();
        return span.IsEmpty ? null : span.ToString();
    }

    internal readonly record struct Node<T>(T Item, int Depth, int DescendantCount);

    private sealed class Entry<T>(T item)
    {
        public T Item { get; } = item;

        public Entry<T>? Parent { get; set; }

        public List<Entry<T>> Children { get; } = [];

        public int Visit { get; set; }

        public int Depth { get; set; }

        public int DescendantCount { get; set; }
    }
}
