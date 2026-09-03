using Differ.Core;
using Differ.CSharp;
using Differ.Git;

namespace Differ.Tests;

public sealed class GitRefComparisonTests : IDisposable
{
    private const string OldCalculator = """
        namespace Demo;

        public sealed class Calculator
        {
            public int Change()
            {
                return 2;
            }
        }
        """;

    private const string NewCalculator = """
        namespace Demo;

        public sealed class Calculator
        {
            public int Change()
            {
                return 20;
            }
        }
        """;

    private readonly string _repoPath =
        Path.Combine(Path.GetTempPath(), $"differ-tests-{Guid.NewGuid():N}");
    private readonly GitClient _git;

    public GitRefComparisonTests()
    {
        Directory.CreateDirectory(_repoPath);
        _git = new GitClient(_repoPath);
        _git.Run("init", "-q", "-b", "main");
    }

    public void Dispose()
    {
        foreach (var file in Directory.EnumerateFiles(_repoPath, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(_repoPath, recursive: true);
    }

    [Fact]
    public void Compares_two_branches_without_touching_the_working_tree()
    {
        WriteFile("Calculator.cs", OldCalculator);
        CommitAll("v1");
        _git.Run("checkout", "-q", "-b", "feature");
        WriteFile("Calculator.cs", NewCalculator);
        CommitAll("v2");
        _git.Run("checkout", "-q", "main");

        var items = BuildDiff("main..feature");

        var changed = Assert.Single(items, item => item.Kind == DiffItemKind.Changed);
        Assert.Equal("Demo.Calculator.Change()", changed.Id);
        Assert.Contains("return 2;", changed.OldSource);
        Assert.Contains("return 20;", changed.NewSource);
        Assert.Equal(OldCalculator, File.ReadAllText(Path.Combine(_repoPath, "Calculator.cs")));
    }

    [Fact]
    public void Merge_base_range_ignores_later_changes_on_the_base_branch()
    {
        WriteFile("Calculator.cs", OldCalculator);
        CommitAll("v1");
        _git.Run("checkout", "-q", "-b", "feature");
        WriteFile("Calculator.cs", NewCalculator);
        CommitAll("v2");
        _git.Run("checkout", "-q", "main");
        WriteFile("Other.cs", "namespace Demo;\n\npublic sealed class Other\n{\n}\n");
        CommitAll("main moves on");

        var items = BuildDiff("main...feature");

        Assert.DoesNotContain(items, item => item.DisplayName.Contains("Other"));
        Assert.Contains(items, item =>
            item.Kind == DiffItemKind.Changed && item.Id == "Demo.Calculator.Change()");
    }

    [Fact]
    public void Non_ascii_identifiers_survive_the_git_roundtrip()
    {
        const string source = """
            namespace Demo;

            internal static class Klockan
            {
                public static int Åtta = 8;
            }
            """;

        WriteFile("Klockan.cs", source);
        CommitAll("v1");

        Assert.Contains("Åtta", _git.Show("HEAD", "Klockan.cs"));
    }

    [Fact]
    public void Non_ascii_file_names_are_not_escaped()
    {
        WriteFile("Åfil.txt", "hej\n");
        CommitAll("v1");
        _git.Run("checkout", "-q", "-b", "feature");
        WriteFile("Åfil.txt", "hej igen\n");
        CommitAll("v2");
        _git.Run("checkout", "-q", "main");

        var changes = _git.GetChangedFiles("main", "feature");

        var change = Assert.Single(changes);
        Assert.Equal("Åfil.txt", change.Path);
    }

    [Fact]
    public void Non_cs_files_get_whole_file_content_under_other()
    {
        WriteFile("notes.txt", "first version\n");
        CommitAll("v1");
        _git.Run("checkout", "-q", "-b", "feature");
        WriteFile("notes.txt", "second version\n");
        CommitAll("v2");
        _git.Run("checkout", "-q", "main");

        var items = BuildDiff("main..feature");

        var item = Assert.Single(items);
        Assert.Equal(DiffItemKind.Unclassified, item.Kind);
        Assert.Contains("first version", item.OldSource);
        Assert.Contains("second version", item.NewSource);
    }

    [Fact]
    public void New_cs_file_with_types_has_no_file_item()
    {
        WriteFile("Calculator.cs", OldCalculator);
        CommitAll("v1");
        _git.Run("checkout", "-q", "-b", "feature");
        WriteFile("Extra.cs", "namespace Demo;\n\npublic sealed class Extra\n{\n}\n");
        CommitAll("add file");
        _git.Run("checkout", "-q", "main");

        var items = BuildDiff("main..feature");

        Assert.DoesNotContain(items, item => item.Kind == DiffItemKind.NewFile);
        Assert.Contains(items, item =>
            item.Kind == DiffItemKind.Added && item.Id == "Demo.Extra");
    }

    [Fact]
    public void New_cs_file_without_symbols_keeps_the_file_item()
    {
        WriteFile("Calculator.cs", OldCalculator);
        CommitAll("v1");
        _git.Run("checkout", "-q", "-b", "feature");
        WriteFile("Script.cs", "System.Console.WriteLine(\"hi\");\n");
        CommitAll("add script");
        _git.Run("checkout", "-q", "main");

        var items = BuildDiff("main..feature");

        var fileItem = Assert.Single(items, item => item.Kind == DiffItemKind.NewFile);
        Assert.Contains("WriteLine", fileItem.NewSource);
    }

    [Fact]
    public void Renamed_file_with_identical_content_yields_no_symbol_changes()
    {
        WriteFile("Calculator.cs", OldCalculator);
        CommitAll("v1");
        _git.Run("checkout", "-q", "-b", "feature");
        _git.Run("mv", "Calculator.cs", "Renamed.cs");
        CommitAll("rename only");
        _git.Run("checkout", "-q", "main");

        var items = BuildDiff("main..feature");

        Assert.DoesNotContain(items, item =>
            item.Kind is DiffItemKind.Added or DiffItemKind.Removed or DiffItemKind.Changed);
    }

    private IReadOnlyList<DiffItem> BuildDiff(string targetArgument)
    {
        var comparison = new ComparisonResolver(_git).Resolve(DiffTargetParser.Parse(targetArgument));
        var builder = new GitStructuralDiffBuilder(_git, new CSharpStructureAnalyzer(), new StructuralDiffEngine());
        return builder.Build(comparison);
    }

    private void WriteFile(string relativePath, string content)
    {
        File.WriteAllText(Path.Combine(_repoPath, relativePath), content);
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
