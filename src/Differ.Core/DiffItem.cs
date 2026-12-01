namespace Differ.Core;

public sealed record DiffItem(
    string Id,
    DiffItemKind Kind,
    CodeSymbolKind SymbolKind,
    string DisplayName,
    string? OldPath,
    string? NewPath,
    int? OldStartLine,
    int? NewStartLine,
    string? OldSource,
    string? NewSource,
    bool IsTest = false)
{
    public string OldLocation => FormatLocation(OldPath, OldStartLine);

    public string NewLocation => FormatLocation(NewPath, NewStartLine);

    public string Category => Kind switch
    {
        DiffItemKind.Removed => "Removed",
        DiffItemKind.Added => "Added",
        DiffItemKind.NewFile => "New Files",
        DiffItemKind.DeletedFile => "Deleted Files",
        DiffItemKind.Changed => "Changed",
        _ => "Other"
    };

    private static string FormatLocation(string? path, int? line)
    {
        if (path is null)
        {
            return "(none)";
        }

        return line is null ? path : $"{path}:{line}";
    }
}

public enum DiffItemKind
{
    Removed,
    Added,
    Changed,
    NewFile,
    DeletedFile,
    Unclassified
}
