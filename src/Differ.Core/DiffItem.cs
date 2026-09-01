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
    public string Category => Kind switch
    {
        DiffItemKind.Removed => "Removed",
        DiffItemKind.Added => "Added",
        DiffItemKind.NewFile => "New Files",
        DiffItemKind.DeletedFile => "Deleted Files",
        DiffItemKind.Changed => "Changed",
        _ => "Other"
    };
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
