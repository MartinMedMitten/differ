using Differ.Core;

namespace Differ.Git;

public sealed class GitStructuralDiffBuilder(
    GitClient git,
    IStructureAnalyzer analyzer,
    StructuralDiffEngine diffEngine)
{
    public IReadOnlyList<DiffItem> Build(Comparison comparison)
    {
        return comparison.Kind == ComparisonKind.WorkingTree
            ? Build(
                git.GetChangedFiles("HEAD"),
                path => git.Show("HEAD", path),
                ReadWorkingTreeFile)
            : Build(
                git.GetChangedFiles(comparison.BaseCommit!, comparison.HeadCommit!),
                path => git.Show(comparison.BaseCommit!, path),
                path => git.Show(comparison.HeadCommit!, path));
    }

    private string ReadWorkingTreeFile(string path)
    {
        var root = git.WorkingDirectory ?? Directory.GetCurrentDirectory();
        return File.ReadAllText(Path.Combine(root, path));
    }

    private IReadOnlyList<DiffItem> Build(
        IReadOnlyList<GitFileChange> changes,
        Func<string, string> readOldFile,
        Func<string, string> readNewFile)
    {
        var items = new List<DiffItem>();
        var oldSymbols = new List<CodeSymbol>();
        var newSymbols = new List<CodeSymbol>();

        foreach (var change in changes)
        {
            if (!change.Path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            {
                items.Add(CreateFileItem(change, DiffItemKind.Unclassified));
                continue;
            }

            switch (change.Status)
            {
                case GitFileStatus.Added:
                {
                    var newSource = readNewFile(change.Path);
                    items.Add(CreateFileItem(change, DiffItemKind.NewFile, newSource: newSource));
                    newSymbols.AddRange(analyzer.Analyze(change.Path, newSource));
                    break;
                }
                case GitFileStatus.Deleted:
                {
                    var oldSource = readOldFile(change.Path);
                    items.Add(CreateFileItem(change, DiffItemKind.DeletedFile, oldSource: oldSource));
                    oldSymbols.AddRange(analyzer.Analyze(change.Path, oldSource));
                    break;
                }
                case GitFileStatus.Modified:
                case GitFileStatus.Renamed:
                {
                    var oldPath = change.OldPath ?? change.Path;
                    var oldText = readOldFile(oldPath);
                    var newText = readNewFile(change.Path);
                    oldSymbols.AddRange(analyzer.Analyze(oldPath, oldText));
                    newSymbols.AddRange(analyzer.Analyze(change.Path, newText));
                    break;
                }
                default:
                    items.Add(CreateFileItem(change, DiffItemKind.Unclassified));
                    break;
            }
        }

        items.AddRange(diffEngine.Compare(oldSymbols, newSymbols));

        return items
            .OrderBy(GetKindOrder)
            .ThenBy(item => item.DisplayName, StringComparer.Ordinal)
            .ToArray();
    }

    private static DiffItem CreateFileItem(
        GitFileChange change,
        DiffItemKind kind,
        string? oldSource = null,
        string? newSource = null)
    {
        return new DiffItem(
            $"file:{kind}:{change.Path}",
            kind,
            CodeSymbolKind.File,
            change.Path,
            oldSource is null ? null : change.OldPath ?? change.Path,
            newSource is null ? null : change.Path,
            null,
            null,
            oldSource,
            newSource);
    }

    private static int GetKindOrder(DiffItem item) => item.Kind switch
    {
        DiffItemKind.Removed => 0,
        DiffItemKind.Added => 1,
        DiffItemKind.NewFile => 2,
        DiffItemKind.Changed => 3,
        DiffItemKind.DeletedFile => 4,
        _ => 5
    };
}
