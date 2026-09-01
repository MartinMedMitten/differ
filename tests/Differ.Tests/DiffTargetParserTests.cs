using Differ.Git;

namespace Differ.Tests;

public sealed class DiffTargetParserTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Empty_argument_is_working_tree(string? argument)
    {
        Assert.IsType<DiffTarget.WorkingTree>(DiffTargetParser.Parse(argument));
    }

    [Fact]
    public void Plain_name_is_a_single_ref()
    {
        var target = Assert.IsType<DiffTarget.SingleRef>(DiffTargetParser.Parse("feature/login"));
        Assert.Equal("feature/login", target.Reference);
    }

    [Fact]
    public void Two_dots_are_a_direct_range()
    {
        var target = Assert.IsType<DiffTarget.RefRange>(DiffTargetParser.Parse("main..feature"));
        Assert.Equal("main", target.BaseReference);
        Assert.Equal("feature", target.HeadReference);
        Assert.False(target.UseMergeBase);
    }

    [Fact]
    public void Three_dots_are_a_merge_base_range()
    {
        var target = Assert.IsType<DiffTarget.RefRange>(DiffTargetParser.Parse("main...feature"));
        Assert.Equal("main", target.BaseReference);
        Assert.Equal("feature", target.HeadReference);
        Assert.True(target.UseMergeBase);
    }

    [Fact]
    public void Missing_range_side_defaults_to_head()
    {
        var target = Assert.IsType<DiffTarget.RefRange>(DiffTargetParser.Parse("..feature"));
        Assert.Equal("HEAD", target.BaseReference);
        Assert.Equal("feature", target.HeadReference);
    }

    [Theory]
    [InlineData("https://github.com/MartinMedMitten/differ/pull/7")]
    [InlineData("https://github.com/MartinMedMitten/differ/pull/7/files")]
    [InlineData("https://github.com/MartinMedMitten/differ/pull/7?diff=split")]
    [InlineData("https://www.github.com/MartinMedMitten/differ/pull/7")]
    public void GitHub_pull_request_urls_are_recognized(string url)
    {
        var target = Assert.IsType<DiffTarget.PullRequest>(DiffTargetParser.Parse(url));
        Assert.Equal("MartinMedMitten", target.Owner);
        Assert.Equal("differ", target.Repository);
        Assert.Equal(7, target.Number);
    }
}
