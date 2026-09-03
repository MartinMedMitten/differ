using System.Text;
using System.Text.RegularExpressions;
using Differ.Core;
using Differ.CSharp;
using Differ.Git;

var command = args.FirstOrDefault() ?? "summary";
var targetArgument = args.Skip(1).FirstOrDefault();

try
{
    // Legacy console code pages garble non-ASCII identifiers in the output.
    Console.OutputEncoding = Encoding.UTF8;
}
catch
{
    // Redirected or restricted consoles may refuse; output stays as-is.
}

try
{
    if (command is not ("summary" or "review"))
    {
        PrintUsage();
        Environment.ExitCode = 1;
        return;
    }

    var repoRoot = GitClient.DiscoverRepoRoot(Directory.GetCurrentDirectory());
    var git = new GitClient(repoRoot);
    var target = DiffTargetParser.Parse(targetArgument);
    var comparison = new ComparisonResolver(git).Resolve(target);
    var diffBuilder = new GitStructuralDiffBuilder(git, new CSharpStructureAnalyzer(), new StructuralDiffEngine());
    var items = diffBuilder.Build(comparison);

    switch (command)
    {
        case "summary":
            SummaryPrinter.Print(comparison.Label, items);
            break;
        case "review":
            new ReviewConsoleApp(repoRoot, comparison, items, new ReviewStateStore(), new ComparisonFileReader(git, comparison)).Run();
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
    Console.WriteLine("  differ summary [target]");
    Console.WriteLine("  differ review [target]");
    Console.WriteLine();
    Console.WriteLine("Target:");
    Console.WriteLine("  (none)                     working tree vs HEAD");
    Console.WriteLine("  <branch>                   the branch vs its merge-base with the default branch");
    Console.WriteLine("  <base>..<head>             two refs compared directly");
    Console.WriteLine("  <base>...<head>            head vs merge-base(base, head)");
    Console.WriteLine("  <github pull request url>  the PR head vs its base branch");
}

internal static class SummaryPrinter
{
    public static void Print(string comparisonLabel, IReadOnlyCollection<DiffItem> items)
    {
        Console.WriteLine($"AI Structural Diff Summary | {comparisonLabel}");
        Console.WriteLine();

        foreach (var group in items.GroupBy(item => item.Category).OrderBy(group => CategoryOrder(group.Key)))
        {
            Console.WriteLine($"{group.Key}: {group.Count()}");
        }

        Console.WriteLine();
        foreach (var item in items)
        {
            Console.WriteLine($"{Marker(item.Kind)} {item.DisplayName}{(item.IsTest ? "  [test]" : "")}");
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
    Comparison comparison,
    IReadOnlyList<DiffItem> items,
    ReviewStateStore stateStore,
    ComparisonFileReader fileReader)
{
    private const int ListHeight = 11;

    private enum ViewFilter
    {
        All,
        ChangedOnly,
        CommentedOnly
    }

    private readonly ReviewState _state = stateStore.Load(repoRoot, comparison.StateSlug);
    private int _index;
    private int _listScroll;
    private int _detailScroll;
    private bool _onlyUnreviewed;
    private bool _hideTests = true;
    private bool _wrapLines = true;
    private bool _highlightLines;
    private bool _showFullFile;
    private string? _fullFileItemId;
    private string? _fullFileOld;
    private string? _fullFileNew;
    private ViewFilter _viewFilter;
    private int _lastWidth;
    private int _lastHeight;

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
                    stateStore.Save(repoRoot, _state, comparison.StateSlug);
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
                    stateStore.Save(repoRoot, _state, comparison.StateSlug);
                }
                else if (key.KeyChar == 'u')
                {
                    _onlyUnreviewed = !_onlyUnreviewed;
                    _index = 0;
                    _listScroll = 0;
                    _detailScroll = -1;
                }
                else if (key.KeyChar is 'c' or 'C' && visibleItems.Length > 0)
                {
                    EditComment(visibleItems[_index]);
                    stateStore.Save(repoRoot, _state, comparison.StateSlug);
                }
                else if (key.KeyChar is 'f' or 'F')
                {
                    _viewFilter = (ViewFilter)(((int)_viewFilter + 1) % 3);
                    _index = 0;
                    _listScroll = 0;
                    _detailScroll = -1;
                }
                else if (key.KeyChar is 't' or 'T')
                {
                    _hideTests = !_hideTests;
                    _index = 0;
                    _listScroll = 0;
                    _detailScroll = -1;
                }
                else if (key.KeyChar is 'z' or 'Z')
                {
                    _wrapLines = !_wrapLines;
                    _detailScroll = -1;
                }
                else if (key.KeyChar is 'h' or 'H')
                {
                    _highlightLines = !_highlightLines;
                }
                else if (key.KeyChar is 'v' or 'V')
                {
                    _showFullFile = !_showFullFile;
                    _detailScroll = -1;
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
        var result = items.AsEnumerable();
        if (_hideTests)
        {
            result = result.Where(item => !item.IsTest);
        }

        if (_onlyUnreviewed)
        {
            result = result.Where(item => !IsReviewed(item));
        }

        return _viewFilter switch
        {
            ViewFilter.ChangedOnly => result.Where(item => item.Kind == DiffItemKind.Changed),
            ViewFilter.CommentedOnly => result.Where(item => GetComment(item) is not null),
            _ => result
        };
    }

    private string? GetComment(DiffItem item)
    {
        return _state.Items.TryGetValue(item.Id, out var itemState) &&
               !string.IsNullOrWhiteSpace(itemState.Comment)
            ? itemState.Comment
            : null;
    }

    private void SetComment(DiffItem item, string? comment)
    {
        if (!_state.Items.TryGetValue(item.Id, out var itemState))
        {
            if (comment is null)
            {
                return;
            }

            itemState = new ReviewItemState();
            _state.Items[item.Id] = itemState;
        }

        itemState.Comment = comment;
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
            // -1 means "auto": Render scrolls to the item's focus line in full-file
            // view, or to the top otherwise.
            _detailScroll = -1;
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

    // Full-file view: the sides are top-padded with blank lines so the symbol
    // starts on the same visual row in both columns, then all existing scroll,
    // wrap, and highlight machinery works unchanged on the padded content.
    private (string? OldSource, string? NewSource, bool FullFile) GetDetailSources(DiffItem item)
    {
        if (!_showFullFile)
        {
            return (item.OldSource, item.NewSource, false);
        }

        if (_fullFileItemId != item.Id)
        {
            _fullFileItemId = item.Id;
            _fullFileOld = item.OldPath is null ? null : fileReader.ReadOldFile(item.OldPath);
            _fullFileNew = item.NewPath is null ? null : fileReader.ReadNewFile(item.NewPath);
        }

        if (_fullFileOld is null && _fullFileNew is null)
        {
            return (item.OldSource, item.NewSource, false);
        }

        var oldStart = item.OldStartLine ?? 1;
        var newStart = item.NewStartLine ?? 1;
        var alignedStart = Math.Max(oldStart, newStart);
        return (
            PadTop(_fullFileOld, alignedStart - oldStart),
            PadTop(_fullFileNew, alignedStart - newStart),
            true);
    }

    private static string? PadTop(string? text, int blankLines)
    {
        return text is null || blankLines <= 0 ? text : new string('\n', blankLines) + text;
    }

    private static int FocusScroll(DiffItem item)
    {
        var alignedStart = Math.Max(item.OldStartLine ?? 1, item.NewStartLine ?? 1);
        return Math.Max(0, alignedStart - 4);
    }

    private int GetMaxDetailScroll(DiffItem item)
    {
        var viewportHeight = GetDetailViewportHeight(Math.Max(15, Console.WindowHeight));
        var (oldSource, newSource, _) = GetDetailSources(item);
        var oldLines = SplitLines(oldSource ?? "").ToArray();
        var newLines = SplitLines(newSource ?? "").ToArray();

        if (!_wrapLines)
        {
            var oldMaxScroll = Math.Max(0, oldLines.Length - viewportHeight);
            var newMaxScroll = Math.Max(0, newLines.Length - viewportHeight);
            return Math.Max(oldMaxScroll, newMaxScroll);
        }

        var columnWidth = (Math.Max(60, Console.WindowWidth) - 1 - 5) / 2;
        var rows = BuildWrappedRows(oldLines, newLines, columnWidth);
        return rows.Count <= viewportHeight ? 0 : rows[rows.Count - viewportHeight].Line;
    }

    private void Render(IReadOnlyList<DiffItem> visibleItems)
    {
        var width = Math.Max(60, Console.WindowWidth) - 1;
        var height = Math.Max(15, Console.WindowHeight);
        if (width != _lastWidth || height != _lastHeight)
        {
            Console.Clear();
            _lastWidth = width;
            _lastHeight = height;
        }

        EnsureCursorVisible(visibleItems.Count);

        var frame = new Frame(width);
        var reviewedCount = items.Count(IsReviewed);
        frame.Append(Shorten($"AI Structural Diff Review | {comparison.Label} | {reviewedCount}/{items.Count} reviewed | filter: {DescribeFilter()}", width));
        frame.EndLine();
        frame.Append(Shorten("j/k change | w/s line scroll | PgUp/PgDn page | space reviewed | c comment | u unreviewed | f filter | t tests | z wrap | h line diff | v full file | q quit", width));
        frame.EndLine();
        frame.Append(new string('-', width));
        frame.EndLine();

        if (visibleItems.Count == 0)
        {
            _detailScroll = 0;
            frame.Append("No changes to show.");
            frame.EndLine();
        }
        else
        {
            RenderList(frame, visibleItems);
            var item = visibleItems[_index];
            var (oldSource, newSource, fullFile) = GetDetailSources(item);
            if (_detailScroll < 0)
            {
                // Clamp the focus position to the real scroll range so content that
                // fits the viewport starts at the top instead of at the symbol line.
                _detailScroll = fullFile ? Math.Min(FocusScroll(item), GetMaxDetailScroll(item)) : 0;
            }

            frame.EndLine();
            frame.Append(Shorten($"{item.Category} / {item.SymbolKind}: {item.DisplayName}{(fullFile ? " | FULL FILE" : "")}", width));
            frame.EndLine();
            AppendLocations(frame, item, width);
            frame.EndLine();
            var comment = GetComment(item);
            frame.Append(AnsiComment, visibleLength: 0);
            frame.Append(Shorten(comment is null ? "" : $"Comment: {comment}", width));
            frame.Append(AnsiReset, visibleLength: 0);
            frame.EndLine();
            frame.Append(new string('-', width));
            frame.EndLine();
            var highlight = _highlightLines &&
                oldSource is not null &&
                newSource is not null;
            RenderSideBySide(frame, oldSource, newSource, _detailScroll, height, highlight);
        }

        frame.PadToHeight(height - 1);
        Console.SetCursorPosition(0, 0);
        Console.Write(frame.Build());
    }

    private string DescribeFilter()
    {
        var parts = new List<string>();
        if (_hideTests)
        {
            parts.Add("no tests");
        }

        if (_onlyUnreviewed)
        {
            parts.Add("unreviewed");
        }

        switch (_viewFilter)
        {
            case ViewFilter.ChangedOnly:
                parts.Add("changed");
                break;
            case ViewFilter.CommentedOnly:
                parts.Add("commented");
                break;
        }

        return parts.Count == 0 ? "all" : string.Join("+", parts);
    }

    private void EditComment(DiffItem item)
    {
        var (saved, text) = PromptComment(GetComment(item));
        if (saved)
        {
            SetComment(item, string.IsNullOrWhiteSpace(text) ? null : text.Trim());
        }

        ClearPromptRow();
    }

    private (bool Saved, string Text) PromptComment(string? existing)
    {
        var buffer = new StringBuilder(existing ?? "");
        Console.CursorVisible = true;
        try
        {
            while (true)
            {
                RenderPromptRow(buffer.ToString());
                var key = Console.ReadKey(intercept: true);

                if (key.Key is ConsoleKey.Enter)
                {
                    return (true, buffer.ToString());
                }

                if (key.Key is ConsoleKey.Escape)
                {
                    return (false, "");
                }

                if (key.Key is ConsoleKey.Backspace)
                {
                    if (buffer.Length > 0)
                    {
                        buffer.Length--;
                    }
                }
                else if (!char.IsControl(key.KeyChar))
                {
                    buffer.Append(key.KeyChar);
                }
            }
        }
        finally
        {
            Console.CursorVisible = false;
        }
    }

    private void RenderPromptRow(string text)
    {
        const string prefix = "Comment (Enter save, Esc cancel, empty clears): ";
        var row = Math.Min(Console.WindowHeight - 1, _lastHeight - 1);
        var available = Math.Max(10, _lastWidth - prefix.Length);
        var visible = text.Length <= available ? text : text[^available..];
        Console.SetCursorPosition(0, Math.Max(0, row));
        Console.Write((prefix + visible).PadRight(_lastWidth));
        Console.SetCursorPosition(Math.Min(_lastWidth - 1, prefix.Length + visible.Length), Math.Max(0, row));
    }

    private void ClearPromptRow()
    {
        var row = Math.Min(Console.WindowHeight - 1, _lastHeight - 1);
        Console.SetCursorPosition(0, Math.Max(0, row));
        Console.Write(new string(' ', Math.Max(0, _lastWidth)));
    }

    private void EnsureCursorVisible(int itemCount)
    {
        var maxScroll = Math.Max(0, itemCount - ListHeight);
        _listScroll = Math.Clamp(_listScroll, 0, maxScroll);
        if (_index < _listScroll)
        {
            _listScroll = _index;
        }
        else if (_index >= _listScroll + ListHeight)
        {
            _listScroll = _index - ListHeight + 1;
        }
    }

    private void RenderList(Frame frame, IReadOnlyList<DiffItem> visibleItems)
    {
        var end = Math.Min(visibleItems.Count, _listScroll + ListHeight);

        for (var i = _listScroll; i < _listScroll + ListHeight; i++)
        {
            if (i < end)
            {
                var item = visibleItems[i];
                var cursor = i == _index ? ">" : " ";
                var reviewed = IsReviewed(item) ? "x" : " ";
                frame.Append($"{cursor} [{reviewed}]");
                if (GetComment(item) is null)
                {
                    frame.Append(" ");
                }
                else
                {
                    frame.Append(AnsiComment, visibleLength: 0);
                    frame.Append("*");
                    frame.Append(AnsiReset, visibleLength: 0);
                }

                frame.Append(" ");
                frame.Append(CategoryColor(item.Kind), visibleLength: 0);
                frame.Append(item.Category);
                frame.Append(AnsiReset, visibleLength: 0);
                frame.Append(" ");
                frame.Append(Shorten(item.DisplayName, frame.Width - item.Category.Length - 11));
            }

            frame.EndLine();
        }

        var above = _listScroll;
        var below = Math.Max(0, visibleItems.Count - end);
        frame.Append(above > 0 || below > 0
            ? $"      {_index + 1}/{visibleItems.Count} | {above} above | {below} below"
            : $"      {_index + 1}/{visibleItems.Count}");
        frame.EndLine();
    }

    private void RenderSideBySide(Frame frame, string? oldSource, string? newSource, int scroll, int height, bool highlight)
    {
        var columnWidth = (frame.Width - 5) / 2;
        var oldLines = SplitLines(oldSource ?? "").ToArray();
        var newLines = SplitLines(newSource ?? "").ToArray();
        var viewportHeight = GetDetailViewportHeight(height);

        DiffLineKind[]? oldKinds = null;
        DiffLineKind[]? newKinds = null;
        if (highlight && (long)oldLines.Length * newLines.Length <= 4_000_000)
        {
            (oldKinds, newKinds) = LineDiff.Classify(oldLines, newLines);
        }

        frame.Append($"{Pad("OLD", columnWidth)}  |  NEW");
        frame.EndLine();
        frame.Append($"{new string('-', columnWidth)}--+--{new string('-', columnWidth)}");
        frame.EndLine();

        if (_wrapLines)
        {
            RenderWrappedRows(frame, oldLines, newLines, scroll, viewportHeight, columnWidth, oldKinds, newKinds);
        }
        else
        {
            RenderTruncatedRows(frame, oldLines, newLines, scroll, viewportHeight, columnWidth, oldKinds, newKinds);
        }
    }

    private static string? KindBackground(DiffLineKind[]? kinds, int line)
    {
        if (kinds is null || line < 0 || line >= kinds.Length)
        {
            return null;
        }

        return kinds[line] switch
        {
            DiffLineKind.Removed => AnsiRemovedLine,
            DiffLineKind.Added => AnsiAddedLine,
            _ => null
        };
    }

    // Both sides advance one logical source line at a time; a line that wraps deeper
    // on one side gets blank filler rows on the other, so OLD and NEW stay aligned.
    private static void RenderWrappedRows(
        Frame frame,
        string[] oldLines,
        string[] newLines,
        int scroll,
        int viewportHeight,
        int columnWidth,
        DiffLineKind[]? oldKinds,
        DiffLineKind[]? newKinds)
    {
        var rows = BuildWrappedRows(oldLines, newLines, columnWidth);
        var maxScroll = rows.Count <= viewportHeight ? 0 : rows[rows.Count - viewportHeight].Line;
        var clampedScroll = Math.Clamp(scroll, 0, maxScroll);
        var startRow = rows.FindIndex(row => row.Line >= clampedScroll);
        if (startRow < 0)
        {
            startRow = rows.Count;
        }

        frame.Append($"{Pad(FormatLinesAbove(clampedScroll), columnWidth)}  |  {Shorten(FormatLinesAbove(clampedScroll), columnWidth)}");
        frame.EndLine();

        var lastVisibleLine = clampedScroll - 1;
        for (var row = 0; row < viewportHeight; row++)
        {
            var rowIndex = startRow + row;
            var (oldChunk, newChunk, line) = rowIndex < rows.Count ? rows[rowIndex] : ("", "", -1);
            if (line >= 0)
            {
                lastVisibleLine = Math.Max(lastVisibleLine, line);
            }

            AppendCodeCell(frame, oldChunk, columnWidth, line < oldLines.Length ? KindBackground(oldKinds, line) : null);
            frame.Append("  |  ");
            AppendCodeCell(frame, newChunk, columnWidth, line < newLines.Length ? KindBackground(newKinds, line) : null);
            frame.EndLine();
        }

        var oldLinesBelow = Math.Max(0, oldLines.Length - lastVisibleLine - 1);
        var newLinesBelow = Math.Max(0, newLines.Length - lastVisibleLine - 1);
        frame.Append($"{Pad(FormatLinesBelow(oldLinesBelow), columnWidth)}  |  {Shorten(FormatLinesBelow(newLinesBelow), columnWidth)}");
        frame.EndLine();
    }

    private static void RenderTruncatedRows(
        Frame frame,
        string[] oldLines,
        string[] newLines,
        int scroll,
        int viewportHeight,
        int columnWidth,
        DiffLineKind[]? oldKinds,
        DiffLineKind[]? newKinds)
    {
        var oldScroll = Math.Clamp(scroll, 0, Math.Max(0, oldLines.Length - viewportHeight));
        var newScroll = Math.Clamp(scroll, 0, Math.Max(0, newLines.Length - viewportHeight));
        var oldEnd = Math.Min(oldLines.Length, oldScroll + viewportHeight);
        var newEnd = Math.Min(newLines.Length, newScroll + viewportHeight);

        frame.Append($"{Pad(FormatLinesAbove(oldScroll), columnWidth)}  |  {Shorten(FormatLinesAbove(newScroll), columnWidth)}");
        frame.EndLine();

        for (var row = 0; row < viewportHeight; row++)
        {
            var oldIndex = oldScroll + row;
            var newIndex = newScroll + row;
            var oldLine = oldIndex < oldLines.Length ? oldLines[oldIndex] : "";
            var newLine = newIndex < newLines.Length ? newLines[newIndex] : "";
            AppendCodeCell(frame, oldLine, columnWidth, KindBackground(oldKinds, oldIndex));
            frame.Append("  |  ");
            AppendCodeCell(frame, newLine, columnWidth, KindBackground(newKinds, newIndex));
            frame.EndLine();
        }

        var oldLinesBelow = Math.Max(0, oldLines.Length - oldEnd);
        var newLinesBelow = Math.Max(0, newLines.Length - newEnd);
        frame.Append($"{Pad(FormatLinesBelow(oldLinesBelow), columnWidth)}  |  {Shorten(FormatLinesBelow(newLinesBelow), columnWidth)}");
        frame.EndLine();
    }

    private static List<(string Old, string New, int Line)> BuildWrappedRows(
        string[] oldLines,
        string[] newLines,
        int columnWidth)
    {
        var rows = new List<(string, string, int)>();
        var lineCount = Math.Max(oldLines.Length, newLines.Length);

        for (var line = 0; line < lineCount; line++)
        {
            var oldChunks = line < oldLines.Length ? WrapLine(oldLines[line], columnWidth) : [""];
            var newChunks = line < newLines.Length ? WrapLine(newLines[line], columnWidth) : [""];
            var rowCount = Math.Max(oldChunks.Count, newChunks.Count);

            for (var chunk = 0; chunk < rowCount; chunk++)
            {
                rows.Add((
                    chunk < oldChunks.Count ? oldChunks[chunk] : "",
                    chunk < newChunks.Count ? newChunks[chunk] : "",
                    line));
            }
        }

        return rows;
    }

    private static List<string> WrapLine(string line, int width)
    {
        if (width < 1 || line.Length <= width)
        {
            return [line];
        }

        var chunks = new List<string>();
        for (var i = 0; i < line.Length; i += width)
        {
            chunks.Add(line.Substring(i, Math.Min(width, line.Length - i)));
        }

        return chunks;
    }

    // Built from (char)27 to keep raw escape characters out of the source file.
    private static readonly string AnsiReset = $"{(char)27}[0m";

    // Bold bright pink: unused by category colors and code highlighting, so comments stand out.
    private static readonly string AnsiComment = $"{(char)27}[1m{(char)27}[38;5;213m";

    // Bold orange: makes the file name pop while the directory part stays plain.
    private static readonly string AnsiFileName = $"{(char)27}[1m{(char)27}[38;5;208m";

    // Line-diff backgrounds for the h toggle: dark red for removed, dark green for added.
    private static readonly string AnsiRemovedLine = $"{(char)27}[48;5;52m";
    private static readonly string AnsiAddedLine = $"{(char)27}[48;5;22m";

    private static string CategoryColor(DiffItemKind kind) => kind switch
    {
        DiffItemKind.Removed or DiffItemKind.DeletedFile => $"{(char)27}[38;5;203m",
        DiffItemKind.Added or DiffItemKind.NewFile => $"{(char)27}[38;5;114m",
        DiffItemKind.Changed => $"{(char)27}[38;5;221m",
        _ => $"{(char)27}[38;5;245m"
    };

    // A background color replaces syntax highlighting for that cell: the highlighter
    // emits resets after every token, which would drop the background mid-line.
    private static void AppendCodeCell(Frame frame, string value, int width, string? background = null)
    {
        var shortened = Shorten(value, width);
        if (background is null)
        {
            frame.Append(CSharpHighlighter.Highlight(shortened), shortened.Length);
            frame.Append(new string(' ', Math.Max(0, width - shortened.Length)));
            return;
        }

        frame.Append(background, visibleLength: 0);
        frame.Append(shortened);
        frame.Append(new string(' ', Math.Max(0, width - shortened.Length)));
        frame.Append(AnsiReset, visibleLength: 0);
    }

    // Accumulates one full screen frame so it can be written in a single Console.Write
    // on top of the previous frame; every line is padded to the frame width so no
    // stale characters survive, which removes the need for Console.Clear() per frame.
    private sealed class Frame(int width)
    {
        private readonly StringBuilder _buffer = new();
        private int _visibleLength;
        private int _lines;

        public int Width { get; } = width;

        public void Append(string text) => Append(text, text.Length);

        public void Append(string text, int visibleLength)
        {
            _buffer.Append(text);
            _visibleLength += visibleLength;
        }

        public void EndLine()
        {
            if (_visibleLength < Width)
            {
                _buffer.Append(' ', Width - _visibleLength);
            }

            _buffer.Append('\n');
            _visibleLength = 0;
            _lines++;
        }

        public void PadToHeight(int lines)
        {
            while (_lines < lines)
            {
                EndLine();
            }
        }

        public string Build()
        {
            // Drop the trailing newline so writing the frame never scrolls the console.
            return _buffer.Length > 0 && _buffer[^1] == '\n'
                ? _buffer.ToString(0, _buffer.Length - 1)
                : _buffer.ToString();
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

    // The fixed chrome around the code view (two header lines, list, comment line,
    // indicators) is 24 lines, and the frame must stay within the window (plus the
    // bottom row reserved for the comment prompt) to avoid scroll-induced flicker.
    private static int GetDetailViewportHeight(int windowHeight)
    {
        return Math.Max(5, windowHeight - 25);
    }

    private static string FormatLocation(string? path, int? line)
    {
        if (path is null)
        {
            return "(none)";
        }

        return line is null ? path : $"{path}:{line}";
    }

    private static void AppendLocations(Frame frame, DiffItem item, int width)
    {
        var plain = $"{FormatLocation(item.OldPath, item.OldStartLine)} -> {FormatLocation(item.NewPath, item.NewStartLine)}";
        if (plain.Length > width)
        {
            frame.Append(Shorten(plain, width));
            return;
        }

        AppendLocation(frame, item.OldPath, item.OldStartLine);
        frame.Append(" -> ");
        AppendLocation(frame, item.NewPath, item.NewStartLine);
    }

    private static void AppendLocation(Frame frame, string? path, int? line)
    {
        if (path is null)
        {
            frame.Append("(none)");
            return;
        }

        var separatorIndex = path.LastIndexOf(Path.DirectorySeparatorChar);
        if (separatorIndex >= 0)
        {
            frame.Append(path[..(separatorIndex + 1)]);
        }

        frame.Append(AnsiFileName, visibleLength: 0);
        frame.Append(path[(separatorIndex + 1)..]);
        frame.Append(AnsiReset, visibleLength: 0);

        if (line is not null)
        {
            frame.Append($":{line}");
        }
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
