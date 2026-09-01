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
        var removed = new List<CodeSymbol>();
        var added = new List<CodeSymbol>();

        foreach (var oldSymbol in oldSymbols)
        {
            if (!newById.TryGetValue(oldSymbol.Id, out var newSymbol))
            {
                removed.Add(oldSymbol);
                continue;
            }

            if (TracksChangedSource(oldSymbol.Kind) &&
                !StringComparer.Ordinal.Equals(oldSymbol.NormalizedSource, newSymbol.NormalizedSource))
            {
                items.Add(CreateChangedItem(oldSymbol, newSymbol));
            }
        }

        foreach (var newSymbol in newSymbols)
        {
            if (!oldById.ContainsKey(newSymbol.Id))
            {
                added.Add(newSymbol);
            }
        }

        PairSignatureChanges(removed, added, items);

        foreach (var oldSymbol in removed)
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
                null,
                oldSymbol.IsTest));
        }

        foreach (var newSymbol in added)
        {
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
                newSymbol.Source,
                newSymbol.IsTest));
        }

        return items
            .OrderBy(GetKindOrder)
            .ThenBy(item => item.DisplayName, StringComparer.Ordinal)
            .ToArray();
    }

    // A method or constructor whose parameter list changed gets a new id and would
    // otherwise show up as removed plus added. When a name maps to exactly one
    // removed and one added symbol the pair is unambiguous, so it is shown as one
    // change with old and new source side by side. Ambiguous cases (several
    // overloads changed at once) are left as removed plus added.
    private static void PairSignatureChanges(
        List<CodeSymbol> removed,
        List<CodeSymbol> added,
        List<DiffItem> items)
    {
        var removedByName = GroupByName(removed);
        var addedByName = GroupByName(added);

        foreach (var (name, removedGroup) in removedByName)
        {
            if (removedGroup.Count != 1 ||
                !addedByName.TryGetValue(name, out var addedGroup) ||
                addedGroup.Count != 1)
            {
                continue;
            }

            var oldSymbol = removedGroup[0];
            var newSymbol = addedGroup[0];
            items.Add(CreateChangedItem(oldSymbol, newSymbol));
            removed.Remove(oldSymbol);
            added.Remove(newSymbol);
        }
    }

    private static Dictionary<string, List<CodeSymbol>> GroupByName(IEnumerable<CodeSymbol> symbols)
    {
        var groups = new Dictionary<string, List<CodeSymbol>>(StringComparer.Ordinal);
        foreach (var symbol in symbols)
        {
            if (symbol.Kind is not (CodeSymbolKind.Method or CodeSymbolKind.Constructor))
            {
                continue;
            }

            var parameterListStart = symbol.Id.IndexOf('(');
            var name = parameterListStart < 0 ? symbol.Id : symbol.Id[..parameterListStart];
            var key = $"{symbol.Kind}:{name}";
            if (!groups.TryGetValue(key, out var group))
            {
                group = [];
                groups[key] = group;
            }

            group.Add(symbol);
        }

        return groups;
    }

    private static DiffItem CreateChangedItem(CodeSymbol oldSymbol, CodeSymbol newSymbol)
    {
        return new DiffItem(
            newSymbol.Id,
            DiffItemKind.Changed,
            newSymbol.Kind,
            newSymbol.DisplayName,
            oldSymbol.Path,
            newSymbol.Path,
            oldSymbol.StartLine,
            newSymbol.StartLine,
            oldSymbol.Source,
            newSymbol.Source,
            oldSymbol.IsTest || newSymbol.IsTest);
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
