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

    [Fact]
    public void Working_tree_review_state_is_scoped_to_the_checked_out_branch()
    {
        WriteFile("Calculator.cs", OldCalculator);
        CommitAll("v1");
        var onMain = Resolve(null);

        _git.Run("checkout", "-q", "-b", "feature/rewrite");
        var onFeature = Resolve(null);

        Assert.Equal("state-main", onMain.StateSlug);
        Assert.Equal("state-feature-rewrite", onFeature.StateSlug);
        Assert.Contains("main", onMain.Label);
        Assert.Contains("feature/rewrite", onFeature.Label);
    }

    [Fact]
    public void Detached_head_working_tree_gets_its_own_review_state()
    {
        WriteFile("Calculator.cs", OldCalculator);
        CommitAll("v1");
        var head = _git.Run("rev-parse", "HEAD").Trim();
        _git.Run("checkout", "-q", "--detach", head);

        var comparison = Resolve(null);

        Assert.Equal($"state-detached-at-{head[..7]}", comparison.StateSlug);
    }

    [Fact]
    public void Untracked_files_show_their_added_symbols_in_the_working_tree()
    {
        WriteFile("Calculator.cs", OldCalculator);
        CommitAll("v1");
        WriteFile("Extra.cs", "namespace Demo;\n\npublic sealed class Extra\n{\n    public int Answer() => 42;\n}\n");

        var items = BuildDiff(null);

        var added = Assert.Single(items, item => item.Id == "Demo.Extra.Answer()");
        Assert.Equal(DiffItemKind.Added, added.Kind);
        Assert.Contains("42", added.NewSource);
    }

    [Fact]
    public void Untracked_files_that_git_ignores_stay_out_of_the_working_tree_diff()
    {
        WriteFile("Calculator.cs", OldCalculator);
        WriteFile(".gitignore", "Generated.cs\n");
        CommitAll("v1");
        WriteFile("Generated.cs", "namespace Demo;\n\npublic sealed class Generated\n{\n}\n");
        Directory.CreateDirectory(Path.Combine(_repoPath, ".differreview"));
        WriteFile(Path.Combine(".differreview", "state-main.json"), "{}\n");

        var items = BuildDiff(null);

        Assert.DoesNotContain(items, item => item.DisplayName.Contains("Generated"));
        Assert.DoesNotContain(items, item => item.DisplayName.Contains(".differreview"));
    }

    [Fact]
    public void Crlf_in_the_working_tree_is_not_reported_as_a_change()
    {
        const string documented = """
            namespace Demo;

            public sealed class Documented
            {
                /// <summary>
                /// Gammal event frÃ¥n log4net.
                /// </summary>
                public int Value() => 1;
            }
            """;

        WriteFile("Documented.cs", documented);
        CommitAll("v1");
        WriteFile("Documented.cs", documented.Replace("\n", "\r\n"));

        var items = BuildDiff(null);

        Assert.DoesNotContain(items, item => item.Kind == DiffItemKind.Changed);
    }


    [Fact]
    public void The_file_view_gives_one_whole_file_item_per_change_without_parsing()
    {
        WriteFile("Calculator.cs", OldCalculator);
        CommitAll("v1");
        _git.Run("checkout", "-q", "-b", "feature");
        WriteFile("Calculator.cs", NewCalculator);
        WriteFile("notes.txt", "added\n");
        CommitAll("v2");
        _git.Run("checkout", "-q", "main");

        var items = BuildFileDiff("main..feature");

        Assert.Equal(2, items.Count);

        var calculator = items.Single(item => item.DisplayName == "Calculator.cs");
        Assert.Equal(DiffItemKind.Changed, calculator.Kind);
        Assert.Equal(CodeSymbolKind.File, calculator.SymbolKind);
        Assert.Contains("return 2;", calculator.OldSource);
        Assert.Contains("return 20;", calculator.NewSource);

        var notes = items.Single(item => item.DisplayName == "notes.txt");
        Assert.Equal(DiffItemKind.NewFile, notes.Kind);
        Assert.Null(notes.OldSource);
        Assert.Contains("added", notes.NewSource);
    }

    [Fact]
    public void A_file_keeps_one_id_in_both_views()
    {
        WriteFile("notes.txt", "first\n");
        CommitAll("v1");
        _git.Run("checkout", "-q", "-b", "feature");
        WriteFile("notes.txt", "second\n");
        CommitAll("v2");
        _git.Run("checkout", "-q", "main");

        var structural = Assert.Single(BuildDiff("main..feature"));
        var file = Assert.Single(BuildFileDiff("main..feature"));

        Assert.Equal("file:notes.txt", structural.Id);
        Assert.Equal(structural.Id, file.Id);
    }

    [Fact]
    public void The_file_view_shows_a_deleted_file_with_its_old_content()
    {
        WriteFile("Calculator.cs", OldCalculator);
        CommitAll("v1");
        _git.Run("checkout", "-q", "-b", "feature");
        File.Delete(Path.Combine(_repoPath, "Calculator.cs"));
        CommitAll("v2");
        _git.Run("checkout", "-q", "main");

        var item = Assert.Single(BuildFileDiff("main..feature"));

        Assert.Equal(DiffItemKind.DeletedFile, item.Kind);
        Assert.Contains("return 2;", item.OldSource);
        Assert.Null(item.NewSource);
    }
    private Comparison Resolve(string? targetArgument) =>
        new ComparisonResolver(_git).Resolve(DiffTargetParser.Parse(targetArgument));

    private IReadOnlyList<DiffItem> BuildDiff(string? targetArgument)
    {
        var comparison = Resolve(targetArgument);
        var builder = new GitStructuralDiffBuilder(_git, new CSharpStructureAnalyzer(), new StructuralDiffEngine());
        return builder.Build(comparison);
    }

    private IReadOnlyList<DiffItem> BuildFileDiff(string? targetArgument)
    {
        var comparison = Resolve(targetArgument);
        var builder = new GitStructuralDiffBuilder(_git, new CSharpStructureAnalyzer(), new StructuralDiffEngine());
        return builder.BuildFileItems(comparison);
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
