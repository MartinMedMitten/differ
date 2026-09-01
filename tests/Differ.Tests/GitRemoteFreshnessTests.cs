using Differ.Core;
using Differ.CSharp;
using Differ.Git;

namespace Differ.Tests;

public sealed class GitRemoteFreshnessTests : IDisposable
{
    private const string WithoutExtra = """
        namespace Demo;

        public sealed class Calculator
        {
            public int Keep()
            {
                return 1;
            }
        }
        """;

    private const string WithExtra = """
        namespace Demo;

        public sealed class Calculator
        {
            public int Keep()
            {
                return 1;
            }

            public int Extra()
            {
                return 2;
            }
        }
        """;

    private readonly string _rootPath =
        Path.Combine(Path.GetTempPath(), $"differ-remote-tests-{Guid.NewGuid():N}");
    private readonly string _workPath;
    private readonly GitClient _git;

    public GitRemoteFreshnessTests()
    {
        var barePath = Path.Combine(_rootPath, "origin.git");
        _workPath = Path.Combine(_rootPath, "work");
        Directory.CreateDirectory(barePath);
        Directory.CreateDirectory(_workPath);

        new GitClient(barePath).Run("init", "-q", "--bare", "-b", "main");
        _git = new GitClient(_workPath);
        _git.Run("init", "-q", "-b", "main");
        _git.Run("remote", "add", "origin", barePath);
    }

    public void Dispose()
    {
        foreach (var file in Directory.EnumerateFiles(_rootPath, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(_rootPath, recursive: true);
    }

    [Fact]
    public void Prefers_the_pushed_branch_over_a_stale_local_branch()
    {
        WriteFile("Calculator.cs", WithoutExtra);
        CommitAll("v1");
        _git.Run("push", "-q", "-u", "origin", "main");

        _git.Run("checkout", "-q", "-b", "feature");
        WriteFile("Calculator.cs", WithExtra);
        CommitAll("add Extra");
        _git.Run("push", "-q", "origin", "feature");

        // While Extra is still on the pushed branch it must show up.
        Assert.Contains(BuildDiff("main..feature"), item =>
            item.Kind == DiffItemKind.Added && item.Id == "Demo.Calculator.Extra()");

        WriteFile("Calculator.cs", WithoutExtra);
        CommitAll("revert Extra");
        _git.Run("push", "-q", "origin", "feature");

        // The local branch still points at the commit that has Extra; the pushed
        // branch does not. The comparison must follow the pushed state.
        _git.Run("reset", "-q", "--hard", "HEAD~1");

        var items = BuildDiff("main..feature");

        Assert.DoesNotContain(items, item => item.Id == "Demo.Calculator.Extra()");
        Assert.Empty(items);
    }

    private IReadOnlyList<DiffItem> BuildDiff(string targetArgument)
    {
        var comparison = new ComparisonResolver(_git).Resolve(DiffTargetParser.Parse(targetArgument));
        var builder = new GitStructuralDiffBuilder(_git, new CSharpStructureAnalyzer(), new StructuralDiffEngine());
        return builder.Build(comparison);
    }

    private void WriteFile(string relativePath, string content)
    {
        File.WriteAllText(Path.Combine(_workPath, relativePath), content);
    }

    private void CommitAll(string message)
    {
        _git.Run("add", "-A");
        _git.Run(
            "-c", "user.name=Differ Tests",
            "-c", "user.email=differ@example.invalid",
            "-c", "commit.gpgsign=false",
            "commit", "-q", "-m", message);
    }
}
