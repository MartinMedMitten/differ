namespace Aidiff.Core;

public sealed record CodeSymbol(
    string Id,
    CodeSymbolKind Kind,
    string DisplayName,
    string Path,
    int StartLine,
    string Source,
    string NormalizedSource);

public enum CodeSymbolKind
{
    File,
    Class,
    Interface,
    Record,
    Struct,
    Enum,
    Method,
    Constructor,
    Property,
    Field
}

