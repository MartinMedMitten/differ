namespace Differ.Core;

public sealed class StructuralDiffEngine
{
    public IReadOnlyList<DiffItem> Compare(
        IReadOnlyCollection<CodeSymbol> oldSymbols,
        IReadOnlyCollection<CodeSymbol> newSymbols)
    {
        var oldById = oldSymbols.ToDictionary(symbol => symbol.Id);
        var newById = newSymbols.ToDictionary(symbol => symbol.Id);
        var items = new List<DiffItem>();

        foreach (var oldSymbol in oldSymbols)
        {
            if (!newById.TryGetValue(oldSymbol.Id, out var newSymbol))
            {
                items.Add(new DiffItem(
                    oldSymbol.Id,
                    DiffItemKind.Removed,
                    oldSymbol.Kind,
                    oldSymbol.DisplayName,
                    oldSymbol.Path,
                    null,
                    oldSymbol.StartLine,
                    null,
                    oldSymbol.Source,
                    null));
                continue;
            }

            if (TracksChangedSource(oldSymbol.Kind) &&
                !StringComparer.Ordinal.Equals(oldSymbol.NormalizedSource, newSymbol.NormalizedSource))
            {
                items.Add(new DiffItem(
                    oldSymbol.Id,
                    DiffItemKind.Changed,
                    oldSymbol.Kind,
                    newSymbol.DisplayName,
                    oldSymbol.Path,
                    newSymbol.Path,
                    oldSymbol.StartLine,
                    newSymbol.StartLine,
                    oldSymbol.Source,
                    newSymbol.Source));
            }
        }

        foreach (var newSymbol in newSymbols)
        {
            if (oldById.ContainsKey(newSymbol.Id))
            {
                continue;
            }

            items.Add(new DiffItem(
                newSymbol.Id,
                DiffItemKind.Added,
                newSymbol.Kind,
                newSymbol.DisplayName,
                null,
                newSymbol.Path,
                null,
                newSymbol.StartLine,
                null,
                newSymbol.Source));
        }

        return items
            .OrderBy(GetKindOrder)
            .ThenBy(item => item.DisplayName, StringComparer.Ordinal)
            .ToArray();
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

    private static bool TracksChangedSource(CodeSymbolKind kind) => kind is
        CodeSymbolKind.Method or
        CodeSymbolKind.Constructor or
        CodeSymbolKind.Property or
        CodeSymbolKind.Field;
}
