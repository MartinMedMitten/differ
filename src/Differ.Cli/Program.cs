using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using Differ.Core;
using Differ.CSharp;

var command = args.FirstOrDefault() ?? "summary";

try
{
    var repoRoot = Git.Run("rev-parse", "--show-toplevel").Trim();
    Directory.SetCurrentDirectory(repoRoot);

    var diffBuilder = new GitStructuralDiffBuilder(new CSharpStructureAnalyzer(), new StructuralDiffEngine());
    var items = diffBuilder.Build().ToArray();

    switch (command)
    {
        case "summary":
            SummaryPrinter.Print(items);
            break;
        case "review":
            new ReviewConsoleApp(repoRoot, items, new ReviewStateStore()).Run();
            break;
        default:
            PrintUsage();
            Environment.ExitCode = 1;
            break;
    }
}
catch (Exception exception)
{
    Console.Error.WriteLine($"differ: {exception.Message}");
    Environment.ExitCode = 1;
}

static void PrintUsage()
{
    Console.WriteLine("Usage:");
    Console.WriteLine("  differ summary");
    Console.WriteLine("  differ review");
}

internal sealed class GitStructuralDiffBuilder(
    CSharpStructureAnalyzer analyzer,
    StructuralDiffEngine diffEngine)
{
    public IReadOnlyList<DiffItem> Build()
    {
        var changes = Git.GetChangedFiles();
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

            if (change.Status == GitFileStatus.Added)
            {
                var newSource = File.ReadAllText(change.Path);
                items.Add(CreateFileItem(change, DiffItemKind.NewFile, newSource: newSource));
                newSymbols.AddRange(analyzer.Analyze(change.Path, newSource));
                continue;
            }

            if (change.Status == GitFileStatus.Deleted)
            {
                var oldSource = Git.ShowHead(change.Path);
                items.Add(CreateFileItem(change, DiffItemKind.DeletedFile, oldSource: oldSource));
                oldSymbols.AddRange(analyzer.Analyze(change.Path, oldSource));
                continue;
            }

            var oldText = Git.ShowHead(change.Path);
            var newText = File.ReadAllText(change.Path);
            oldSymbols.AddRange(analyzer.Analyze(change.Path, oldText));
            newSymbols.AddRange(analyzer.Analyze(change.Path, newText));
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
            oldSource is null ? null : change.Path,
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

internal static class SummaryPrinter
{
    public static void Print(IReadOnlyCollection<DiffItem> items)
    {
        Console.WriteLine("AI Structural Diff Summary");
        Console.WriteLine();

        foreach (var group in items.GroupBy(item => item.Category).OrderBy(group => CategoryOrder(group.Key)))
        {
            Console.WriteLine($"{group.Key}: {group.Count()}");
        }

        Console.WriteLine();
        foreach (var item in items)
        {
            Console.WriteLine($"{Marker(item.Kind)} {item.DisplayName}");
        }
    }

    private static string Marker(DiffItemKind kind) => kind switch
    {
        DiffItemKind.Removed => "-",
        DiffItemKind.Added => "+",
        DiffItemKind.Changed => "~",
        DiffItemKind.NewFile => "N",
        DiffItemKind.DeletedFile => "D",
        _ => "?"
    };

    private static int CategoryOrder(string category) => category switch
    {
        "Removed" => 0,
        "Added" => 1,
        "New Files" => 2,
        "Changed" => 3,
        "Deleted Files" => 4,
        _ => 5
    };
}

internal sealed class ReviewConsoleApp(
    string repoRoot,
    IReadOnlyList<DiffItem> items,
    ReviewStateStore stateStore)
{
    private readonly ReviewState _state = stateStore.Load(repoRoot);
    private int _index;
    private int _detailScroll;
    private bool _onlyUnreviewed;

    public void Run()
    {
        Console.CursorVisible = false;
        try
        {
            while (true)
            {
                var visibleItems = GetVisibleItems().ToArray();
                if (_index >= visibleItems.Length)
                {
                    _index = Math.Max(0, visibleItems.Length - 1);
                }

                Render(visibleItems);
                var key = Console.ReadKey(intercept: true);

                if (key.Key is ConsoleKey.Q or ConsoleKey.Escape)
                {
                    stateStore.Save(repoRoot, _state);
                    return;
                }

                if (key.Key is ConsoleKey.DownArrow || key.KeyChar == 'j')
                {
                    MoveSelection(1, visibleItems.Length);
                }
                else if (key.Key is ConsoleKey.UpArrow || key.KeyChar == 'k')
                {
                    MoveSelection(-1, visibleItems.Length);
                }
                else if (key.KeyChar == 's')
                {
                    _detailScroll = GetDetailScroll(visibleItems, 1);
                }
                else if (key.KeyChar == 'w')
                {
                    _detailScroll = GetDetailScroll(visibleItems, -1);
                }
                else if (key.Key is ConsoleKey.PageDown)
                {
                    _detailScroll = GetDetailScroll(visibleItems, 6);
                }
                else if (key.Key is ConsoleKey.PageUp)
                {
                    _detailScroll = GetDetailScroll(visibleItems, -6);
                }
                else if (key.Key is ConsoleKey.Home)
                {
                    _detailScroll = 0;
                }
                else if (key.Key is ConsoleKey.End)
                {
                    _detailScroll = GetDetailScroll(visibleItems, int.MaxValue);
                }
                else if (key.Key is ConsoleKey.Spacebar && visibleItems.Length > 0)
                {
                    ToggleReviewed(visibleItems[_index]);
                    stateStore.Save(repoRoot, _state);
                }
                else if (key.KeyChar == 'u')
                {
                    _onlyUnreviewed = !_onlyUnreviewed;
                    _index = 0;
                    _detailScroll = 0;
                }
            }
        }
        finally
        {
            Console.CursorVisible = true;
            Console.Clear();
        }
    }

    private IEnumerable<DiffItem> GetVisibleItems()
    {
        return _onlyUnreviewed
            ? items.Where(item => !IsReviewed(item))
            : items;
    }

    private void ToggleReviewed(DiffItem item)
    {
        if (!_state.Items.TryGetValue(item.Id, out var itemState))
        {
            itemState = new ReviewItemState();
            _state.Items[item.Id] = itemState;
        }

        itemState.Reviewed = !itemState.Reviewed;
    }

    private bool IsReviewed(DiffItem item)
    {
        return _state.Items.TryGetValue(item.Id, out var itemState) && itemState.Reviewed;
    }

    private void MoveSelection(int delta, int itemCount)
    {
        var nextIndex = Math.Clamp(_index + delta, 0, Math.Max(0, itemCount - 1));
        if (nextIndex != _index)
        {
            _index = nextIndex;
            _detailScroll = 0;
        }
    }

    private int GetDetailScroll(IReadOnlyList<DiffItem> visibleItems, int delta)
    {
        if (visibleItems.Count == 0)
        {
            return 0;
        }

        var item = visibleItems[_index];
        var maxScroll = GetMaxDetailScroll(item);
        return delta == int.MaxValue
            ? maxScroll
            : Math.Clamp(_detailScroll + delta, 0, maxScroll);
    }

    private static int GetMaxDetailScroll(DiffItem item)
    {
        var viewportHeight = GetDetailViewportHeight();
        var oldMaxScroll = Math.Max(0, SplitLines(item.OldSource ?? "").Count() - viewportHeight);
        var newMaxScroll = Math.Max(0, SplitLines(item.NewSource ?? "").Count() - viewportHeight);
        return Math.Max(oldMaxScroll, newMaxScroll);
    }

    private void Render(IReadOnlyList<DiffItem> visibleItems)
    {
        Console.Clear();
        var reviewedCount = items.Count(IsReviewed);
        Console.WriteLine($"AI Structural Diff Review | {reviewedCount}/{items.Count} reviewed | u filter: {(_onlyUnreviewed ? "unreviewed" : "all")} | j/k change | w/s line scroll | PgUp/PgDn page | space reviewed | q quit");
        Console.WriteLine(new string('-', Math.Max(40, Console.WindowWidth - 1)));

        if (visibleItems.Count == 0)
        {
            Console.WriteLine("No changes to show.");
            return;
        }

        var item = visibleItems[_index];
        RenderList(visibleItems);
        Console.WriteLine();
        Console.WriteLine($"{item.Category} / {item.SymbolKind}: {item.DisplayName}");
        Console.WriteLine($"{FormatLocation(item.OldPath, item.OldStartLine)} -> {FormatLocation(item.NewPath, item.NewStartLine)}");
        Console.WriteLine(new string('-', Math.Max(40, Console.WindowWidth - 1)));
        RenderSideBySide(item.OldSource, item.NewSource, _detailScroll);
    }

    private void RenderList(IReadOnlyList<DiffItem> visibleItems)
    {
        var start = Math.Max(0, _index - 5);
        var end = Math.Min(visibleItems.Count, start + 11);

        for (var i = start; i < end; i++)
        {
            var item = visibleItems[i];
            var cursor = i == _index ? ">" : " ";
            var reviewed = IsReviewed(item) ? "x" : " ";
            Console.Write($"{cursor} [{reviewed}] ");
            WriteCategory(item.Kind, item.Category);
            Console.WriteLine($" {Shorten(item.DisplayName, Console.WindowWidth - item.Category.Length - 10)}");
        }
    }

    private static void RenderSideBySide(string? oldSource, string? newSource, int scroll)
    {
        var width = Math.Max(80, Console.WindowWidth);
        var columnWidth = (width - 5) / 2;
        var oldLines = SplitLines(oldSource ?? "").ToArray();
        var newLines = SplitLines(newSource ?? "").ToArray();
        var viewportHeight = GetDetailViewportHeight();
        var oldScroll = Math.Clamp(scroll, 0, Math.Max(0, oldLines.Length - viewportHeight));
        var newScroll = Math.Clamp(scroll, 0, Math.Max(0, newLines.Length - viewportHeight));
        var oldEnd = Math.Min(oldLines.Length, oldScroll + viewportHeight);
        var newEnd = Math.Min(newLines.Length, newScroll + viewportHeight);

        Console.WriteLine($"{Pad("OLD", columnWidth)}  |  NEW");
        Console.WriteLine($"{new string('-', columnWidth)}--+--{new string('-', columnWidth)}");

        if (oldScroll > 0 || newScroll > 0)
        {
            Console.WriteLine($"{Pad(FormatLinesAbove(oldScroll), columnWidth)}  |  {Shorten(FormatLinesAbove(newScroll), columnWidth)}");
        }

        for (var row = 0; row < viewportHeight; row++)
        {
            var oldIndex = oldScroll + row;
            var newIndex = newScroll + row;
            var oldLine = oldIndex < oldLines.Length ? oldLines[oldIndex] : "";
            var newLine = newIndex < newLines.Length ? newLines[newIndex] : "";
            WriteCodeCell(oldLine, columnWidth);
            Console.Write("  |  ");
            WriteCodeCell(newLine, columnWidth);
            Console.WriteLine();
        }

        var oldLinesBelow = Math.Max(0, oldLines.Length - oldEnd);
        var newLinesBelow = Math.Max(0, newLines.Length - newEnd);
        if (oldLinesBelow > 0 || newLinesBelow > 0)
        {
            Console.WriteLine($"{Pad(FormatLinesBelow(oldLinesBelow), columnWidth)}  |  {Shorten(FormatLinesBelow(newLinesBelow), columnWidth)}");
        }
    }

    private static string FormatLinesAbove(int count)
    {
        return count == 0 ? "" : $"... {count} lines above ...";
    }

    private static string FormatLinesBelow(int count)
    {
        return count == 0 ? "" : $"... {count} lines below ...";
    }

    private static int GetDetailViewportHeight()
    {
        return Math.Max(8, Console.WindowHeight - 18);
    }

    private static string FormatLocation(string? path, int? line)
    {
        if (path is null)
        {
            return "(none)";
        }

        return line is null ? path : $"{path}:{line}";
    }

    private static IEnumerable<string> SplitLines(string source)
    {
        return source.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
    }

    private static string Pad(string value, int width)
    {
        var shortened = Shorten(value, width);
        return shortened.PadRight(width);
    }

    private static string Shorten(string value, int width)
    {
        if (width <= 1)
        {
            return "";
        }

        return value.Length <= width ? value : value[..(width - 1)] + "~";
    }

    private static void WriteCodeCell(string value, int width)
    {
        var shortened = Shorten(value, width);
        Console.Write(CSharpHighlighter.Highlight(shortened));
        Console.Write(new string(' ', Math.Max(0, width - shortened.Length)));
    }

    private static void WriteCategory(DiffItemKind kind, string category)
    {
        if (Console.IsOutputRedirected)
        {
            Console.Write(category);
            return;
        }

        var color = kind switch
        {
            DiffItemKind.Removed or DiffItemKind.DeletedFile => "\u001b[38;5;203m",
            DiffItemKind.Added or DiffItemKind.NewFile => "\u001b[38;5;114m",
            DiffItemKind.Changed => "\u001b[38;5;221m",
            _ => "\u001b[38;5;245m"
        };

        Console.Write(color);
        Console.Write(category);
        Console.Write("\u001b[0m");
    }
}

internal static partial class CSharpHighlighter
{
    private const string Reset = "\u001b[0m";
    private const string Keyword = "\u001b[38;5;81m";
    private const string StringLiteral = "\u001b[38;5;180m";
    private const string Comment = "\u001b[38;5;102m";

    private static readonly HashSet<string> Keywords = new(StringComparer.Ordinal)
    {
        "abstract", "as", "async", "await", "base", "bool", "break", "case",
        "catch", "class", "const", "decimal", "default", "delegate", "do",
        "double", "else", "enum", "event", "false", "finally", "float", "for",
        "foreach", "get", "if", "in", "init", "int", "interface", "internal",
        "is", "long", "namespace", "new", "null", "object", "out", "override",
        "private", "protected", "public", "readonly", "record", "return", "set",
        "sealed", "static", "string", "struct", "switch", "this", "throw",
        "true", "try", "using", "var", "void", "while"
    };

    public static string Highlight(string line)
    {
        if (Console.IsOutputRedirected || string.IsNullOrEmpty(line))
        {
            return line;
        }

        var commentStart = line.IndexOf("//", StringComparison.Ordinal);
        if (commentStart >= 0)
        {
            return HighlightCode(line[..commentStart]) + Comment + line[commentStart..] + Reset;
        }

        return HighlightCode(line);
    }

    private static string HighlightCode(string line)
    {
        var result = new StringBuilder();
        var index = 0;

        while (index < line.Length)
        {
            if (line[index] == '"')
            {
                var end = FindStringEnd(line, index);
                result.Append(StringLiteral);
                result.Append(line[index..end]);
                result.Append(Reset);
                index = end;
                continue;
            }

            var match = WordRegex().Match(line, index);
            if (!match.Success || match.Index != index)
            {
                result.Append(line[index]);
                index++;
                continue;
            }

            var word = match.Value;
            if (Keywords.Contains(word))
            {
                result.Append(Keyword);
                result.Append(word);
                result.Append(Reset);
            }
            else
            {
                result.Append(word);
            }

            index += word.Length;
        }

        return result.ToString();
    }

    private static int FindStringEnd(string line, int start)
    {
        var escaped = false;
        for (var i = start + 1; i < line.Length; i++)
        {
            if (escaped)
            {
                escaped = false;
                continue;
            }

            if (line[i] == '\\')
            {
                escaped = true;
                continue;
            }

            if (line[i] == '"')
            {
                return i + 1;
            }
        }

        return line.Length;
    }

    [GeneratedRegex("[A-Za-z_][A-Za-z0-9_]*")]
    private static partial Regex WordRegex();
}

internal sealed record GitFileChange(GitFileStatus Status, string Path);

internal enum GitFileStatus
{
    Added,
    Modified,
    Deleted,
    Other
}

internal static class Git
{
    public static IReadOnlyList<GitFileChange> GetChangedFiles()
    {
        var output = Run("diff", "--name-status", "HEAD");
        var changes = new List<GitFileChange>();

        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = line.Split('\t', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length < 2)
            {
                continue;
            }

            var status = parts[0][0] switch
            {
                'A' => GitFileStatus.Added,
                'M' => GitFileStatus.Modified,
                'D' => GitFileStatus.Deleted,
                _ => GitFileStatus.Other
            };
            var path = parts[^1].Replace('/', Path.DirectorySeparatorChar);
            changes.Add(new GitFileChange(status, path));
        }

        return changes;
    }

    public static string ShowHead(string path)
    {
        var gitPath = path.Replace(Path.DirectorySeparatorChar, '/');
        return Run("show", $"HEAD:{gitPath}");
    }

    public static string Run(params string[] arguments)
    {
        var startInfo = new ProcessStartInfo("git")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };

        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Could not start git.");
        var output = process.StandardOutput.ReadToEnd();
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit();

        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(error.Trim());
        }

        return output;
    }
}
