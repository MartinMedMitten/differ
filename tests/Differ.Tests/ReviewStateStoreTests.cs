using Differ.Core;

namespace Differ.Tests;

public sealed class ReviewStateStoreTests : IDisposable
{
    private readonly string _rootPath =
        Path.Combine(Path.GetTempPath(), $"differ-state-tests-{Guid.NewGuid():N}");

    public ReviewStateStoreTests()
    {
        Directory.CreateDirectory(_rootPath);
    }

    public void Dispose()
    {
        Directory.Delete(_rootPath, recursive: true);
    }

    [Fact]
    public void Comments_and_reviewed_flags_round_trip_per_comparison()
    {
        var store = new ReviewStateStore();
        var state = new ReviewState();
        state.Items["Demo.Calculator.Change()"] = new ReviewItemState
        {
            Reviewed = true,
            Comment = "borde använda decimal här"
        };

        store.Save(_rootPath, state, "pr-123");

        var loaded = store.Load(_rootPath, "pr-123");
        var item = loaded.Items["Demo.Calculator.Change()"];
        Assert.True(item.Reviewed);
        Assert.Equal("borde använda decimal här", item.Comment);

        var otherComparison = store.Load(_rootPath, "pr-124");
        Assert.Empty(otherComparison.Items);
    }
}
