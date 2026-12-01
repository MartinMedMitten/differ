namespace Differ.Core;

// Renders the comments of one comparison as plain text. The raw state JSON holds
// only symbol ids and comment strings, so reading a review back - by a person or by
// an AI agent asked to answer the comments - needs the paths, line numbers, and the
// reviewed code pulled back alongside each note.
public static class ReviewCommentReport
{
    // Methods fit easily; whole-file items for unanalyzable files are the only ones
    // that hit this, and the location line says where the rest lives.
    public const int MaxSourceLines = 200;

    private const int RuleWidth = 72;

    public static IReadOnlyList<string> Build(
        string comparisonLabel,
        string stateFilePath,
        IReadOnlyList<DiffItem> items,
        ReviewState state)
    {
        var commented = items.Where(item => GetComment(state, item.Id) is not null).ToArray();
        var lines = new List<string>
        {
            $"Differ review comments | {comparisonLabel}",
            $"State file: {stateFilePath}",
            $"Comments: {commented.Length}"
        };

        for (var index = 0; index < commented.Length; index++)
        {
            AppendItem(lines, commented[index], state, index + 1, commented.Length);
        }

        AppendOrphans(lines, items, state);
        return lines;
    }

    private static void AppendItem(List<string> lines, DiffItem item, ReviewState state, int position, int total)
    {
        lines.Add("");
        lines.Add(new string('=', RuleWidth));
        lines.Add($"[{position}/{total}] {item.Category} / {item.SymbolKind} | {item.DisplayName}{(item.IsTest ? " [test]" : "")}");
        lines.Add($"Location: {item.OldLocation} -> {item.NewLocation}");
        lines.Add($"Reviewed: {(IsReviewed(state, item.Id) ? "yes" : "no")}");
        lines.Add($"Comment: {GetComment(state, item.Id)}");
        AppendSource(lines, "OLD", item.OldSource, item.OldPath);
        AppendSource(lines, "NEW", item.NewSource, item.NewPath);
    }

    private static void AppendSource(List<string> lines, string label, string? source, string? path)
    {
        if (source is null)
        {
            return;
        }

        lines.Add("");
        lines.Add($"--- {label} ---");

        var sourceLines = LineEndings.Normalize(source).Split('\n');
        foreach (var line in sourceLines.Take(MaxSourceLines))
        {
            lines.Add(line);
        }

        var hidden = sourceLines.Length - MaxSourceLines;
        if (hidden > 0)
        {
            lines.Add(path is null
                ? $"... {hidden} more lines ..."
                : $"... {hidden} more lines (see {path}) ...");
        }
    }

    // A comment survives in the state file after the change it was written on is gone
    // - the fix landed, or the symbol id moved - and dropping it silently would lose
    // the one thing the reviewer actually wrote.
    private static void AppendOrphans(List<string> lines, IReadOnlyList<DiffItem> items, ReviewState state)
    {
        var knownIds = items.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        var orphans = state.Items
            .Where(entry => !string.IsNullOrWhiteSpace(entry.Value.Comment) && !knownIds.Contains(entry.Key))
            .OrderBy(entry => entry.Key, StringComparer.Ordinal)
            .ToArray();

        if (orphans.Length == 0)
        {
            return;
        }

        lines.Add("");
        lines.Add(new string('=', RuleWidth));
        lines.Add($"Comments with no matching change in this comparison: {orphans.Length}");
        foreach (var orphan in orphans)
        {
            lines.Add($"- {orphan.Key}: {orphan.Value.Comment}");
        }
    }

    private static string? GetComment(ReviewState state, string id)
    {
        return state.Items.TryGetValue(id, out var itemState) && !string.IsNullOrWhiteSpace(itemState.Comment)
            ? itemState.Comment
            : null;
    }

    private static bool IsReviewed(ReviewState state, string id)
    {
        return state.Items.TryGetValue(id, out var itemState) && itemState.Reviewed;
    }
}
