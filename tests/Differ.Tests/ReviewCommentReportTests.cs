using Differ.Core;

namespace Differ.Tests;

public sealed class ReviewCommentReportTests
{
    [Fact]
    public void Report_carries_location_code_and_comment_for_every_commented_change()
    {
        var items = new[]
        {
            Item("Demo.Calculator.Add(int, int)", DiffItemKind.Changed, oldSource: "return a - b;", newSource: "return a + b;"),
            Item("Demo.Calculator.Unused()", DiffItemKind.Removed, oldSource: "return 0;", newSource: null)
        };

        var state = new ReviewState();
        state.Items["Demo.Calculator.Add(int, int)"] = new ReviewItemState { Reviewed = true, Comment = "varför inte decimal?" };

        var report = string.Join("\n", ReviewCommentReport.Build("working tree vs HEAD (main)", ".differreview/state-main.json", items, state));

        Assert.Contains("Comments: 1", report, StringComparison.Ordinal);
        Assert.Contains("State file: .differreview/state-main.json", report, StringComparison.Ordinal);
        Assert.Contains("[1/1] Changed / Method | Demo.Calculator.Add(int, int)", report, StringComparison.Ordinal);
        Assert.Contains("Location: src/Demo/Calculator.cs:10 -> src/Demo/Calculator.cs:12", report, StringComparison.Ordinal);
        Assert.Contains("Reviewed: yes", report, StringComparison.Ordinal);
        Assert.Contains("Comment: varför inte decimal?", report, StringComparison.Ordinal);
        Assert.Contains("--- OLD ---\nreturn a - b;", report, StringComparison.Ordinal);
        Assert.Contains("--- NEW ---\nreturn a + b;", report, StringComparison.Ordinal);

        // An uncommented change is not part of a review report.
        Assert.DoesNotContain("Demo.Calculator.Unused()", report, StringComparison.Ordinal);
    }

    [Fact]
    public void Only_the_side_that_exists_is_printed()
    {
        var items = new[] { Item("Demo.Calculator.Unused()", DiffItemKind.Removed, oldSource: "return 0;", newSource: null) };
        var state = new ReviewState();
        state.Items["Demo.Calculator.Unused()"] = new ReviewItemState { Comment = "den här behövs väl?" };

        var report = string.Join("\n", ReviewCommentReport.Build("label", "state.json", items, state));

        Assert.Contains("--- OLD ---", report, StringComparison.Ordinal);
        Assert.DoesNotContain("--- NEW ---", report, StringComparison.Ordinal);
        Assert.Contains("Reviewed: no", report, StringComparison.Ordinal);
    }

    [Fact]
    public void Long_sources_are_capped_and_point_at_the_file()
    {
        var source = string.Join("\n", Enumerable.Range(1, ReviewCommentReport.MaxSourceLines + 7).Select(line => $"line {line}"));
        var items = new[] { Item("Demo.Calculator.Add(int, int)", DiffItemKind.Changed, oldSource: null, newSource: source) };
        var state = new ReviewState();
        state.Items["Demo.Calculator.Add(int, int)"] = new ReviewItemState { Comment = "lång" };

        var report = string.Join("\n", ReviewCommentReport.Build("label", "state.json", items, state));

        Assert.Contains($"line {ReviewCommentReport.MaxSourceLines}", report, StringComparison.Ordinal);
        Assert.DoesNotContain($"line {ReviewCommentReport.MaxSourceLines + 1}", report, StringComparison.Ordinal);
        Assert.Contains("... 7 more lines (see src/Demo/Calculator.cs) ...", report, StringComparison.Ordinal);
    }

    [Fact]
    public void A_comment_whose_change_is_gone_is_reported_instead_of_dropped()
    {
        var items = new[] { Item("Demo.Calculator.Add(int, int)", DiffItemKind.Changed, oldSource: "a", newSource: "b") };
        var state = new ReviewState();
        state.Items["Demo.Calculator.Removed()"] = new ReviewItemState { Comment = "fixad sedan dess" };

        var report = string.Join("\n", ReviewCommentReport.Build("label", "state.json", items, state));

        Assert.Contains("Comments: 0", report, StringComparison.Ordinal);
        Assert.Contains("Comments with no matching change in this comparison: 1", report, StringComparison.Ordinal);
        Assert.Contains("- Demo.Calculator.Removed(): fixad sedan dess", report, StringComparison.Ordinal);
    }

    [Fact]
    public void A_state_entry_without_a_comment_is_not_an_orphan()
    {
        var state = new ReviewState();
        state.Items["Demo.Calculator.Gone()"] = new ReviewItemState { Reviewed = true };

        var report = string.Join("\n", ReviewCommentReport.Build("label", "state.json", [], state));

        Assert.DoesNotContain("no matching change", report, StringComparison.Ordinal);
    }

    private static DiffItem Item(string id, DiffItemKind kind, string? oldSource, string? newSource) =>
        new(
            id,
            kind,
            CodeSymbolKind.Method,
            id,
            oldSource is null ? null : "src/Demo/Calculator.cs",
            newSource is null ? null : "src/Demo/Calculator.cs",
            oldSource is null ? null : 10,
            newSource is null ? null : 12,
            oldSource,
            newSource);
}
