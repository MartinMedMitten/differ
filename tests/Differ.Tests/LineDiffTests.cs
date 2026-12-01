using Differ.Core;

namespace Differ.Tests;

public sealed class LineDiffTests
{
    [Fact]
    public void Added_line_is_marked_on_the_new_side_only()
    {
        var (oldKinds, newKinds) = LineDiff.Classify(
            ["a", "b"],
            ["a", "x", "b"]);

        Assert.Equal([DiffLineKind.Common, DiffLineKind.Common], oldKinds);
        Assert.Equal([DiffLineKind.Common, DiffLineKind.Added, DiffLineKind.Common], newKinds);
    }

    [Fact]
    public void Removed_line_is_marked_on_the_old_side_only()
    {
        var (oldKinds, newKinds) = LineDiff.Classify(
            ["a", "x", "b"],
            ["a", "b"]);

        Assert.Equal([DiffLineKind.Common, DiffLineKind.Removed, DiffLineKind.Common], oldKinds);
        Assert.Equal([DiffLineKind.Common, DiffLineKind.Common], newKinds);
    }

    [Fact]
    public void Changed_line_is_removed_plus_added()
    {
        var (oldKinds, newKinds) = LineDiff.Classify(
            ["a", "old", "b"],
            ["a", "new", "b"]);

        Assert.Equal([DiffLineKind.Common, DiffLineKind.Removed, DiffLineKind.Common], oldKinds);
        Assert.Equal([DiffLineKind.Common, DiffLineKind.Added, DiffLineKind.Common], newKinds);
    }

    [Fact]
    public void Identical_sides_have_no_marks()
    {
        var (oldKinds, newKinds) = LineDiff.Classify(["a", "b"], ["a", "b"]);

        Assert.All(oldKinds, kind => Assert.Equal(DiffLineKind.Common, kind));
        Assert.All(newKinds, kind => Assert.Equal(DiffLineKind.Common, kind));
    }

    [Fact]
    public void Diff_block_starts_mark_the_first_line_of_each_contiguous_run()
    {
        var (oldKinds, newKinds) = LineDiff.Classify(
            ["a", "x1", "x2", "b", "c", "y", "d"],
            ["a", "b", "c", "z", "d"]);

        var starts = LineDiff.DiffBlockStarts(oldKinds, newKinds);

        // Rows 1-2 (removed x1/x2 vs shifted b/c on the new side) form one block;
        // the y/z difference forms the next.
        Assert.Equal(2, starts.Count);
        Assert.Equal(1, starts[0]);
        Assert.True(starts[1] > 2);
    }

    [Fact]
    public void Identical_sides_have_no_diff_blocks()
    {
        var (oldKinds, newKinds) = LineDiff.Classify(["a", "b"], ["a", "b"]);

        Assert.Empty(LineDiff.DiffBlockStarts(oldKinds, newKinds));
    }
}
