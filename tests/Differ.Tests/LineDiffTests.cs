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
}
