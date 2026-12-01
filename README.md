# Differ

Prototype for an AI-oriented structural diff reviewer.

The first slice focuses on C#. By default it compares the current Git working tree against `HEAD`, but it can also compare branches, commit ranges, and GitHub pull requests without checking anything out.

## Commands

```bash
dotnet run --project src/Differ.Cli -- summary [target]
dotnet run --project src/Differ.Cli -- review [target]
dotnet run --project src/Differ.Cli -- comments [target]
```

Targets:

```text
(none)                     working tree vs HEAD
<branch>                   the branch vs its merge-base with the default branch
<base>..<head>             two refs compared directly
<base>...<head>            head vs merge-base(base, head)
<github pull request url>  the PR head vs its base branch
```

Examples:

```bash
dotnet run --project src/Differ.Cli -- review feature/login
dotnet run --project src/Differ.Cli -- review main..feature/login
dotnet run --project src/Differ.Cli -- review https://github.com/owner/repo/pull/123
```

Branch and PR review never touches the working tree, so you do not need to check the branch out. Branch and range targets are resolved against freshly fetched state from `origin` whenever the branch exists there, so a stale local branch never produces phantom diffs; local refs are only the fallback (unpushed branches, SHAs, tags, offline). PR review fetches `refs/pull/N/head` from the matching remote; the PR base branch is resolved with the `gh` CLI when it is installed, otherwise the remote's default branch is used as the base.

`summary` prints grouped structural changes.

`review` opens a simple keyboard-driven review loop:

- Up/Down or `j`/`k`: move between changes
- `w`/`s`: scroll the current source view one line at a time
- `W`/`S` (shift): jump to the previous/next block of differing lines within the current view (works in the full-file view too)
- PageUp/PageDown: scroll the current source view faster
- Home/End: jump to top/bottom of the current source view
- Space: mark/unmark reviewed
- `c`: comment on the current change (Enter saves, Esc cancels, empty text clears); commented items are marked `*` in the list
- `u`: toggle unreviewed-only filter
- `f`: cycle the view filter: all -> only Changed -> only commented (combines with `u`)
- `m`: toggle the file view — the escape hatch out of the structural view. Every changed file becomes one item with its whole old/new content and no parsing at all, so nothing is hidden by how Differ classified a change. The test filter does not apply there (test detection needs parsed symbols), and the header says `AI File Diff Review`
- `t`: toggle test code visibility (hidden by default)
- `z`: toggle line wrap in the source columns (on by default); with wrap off, long lines are truncated with `~`
- `h`: toggle line-level diff highlighting on the current Changed item (off by default): removed lines get a dark red background on the OLD side, added lines dark green on the NEW side
- `v`: toggle full-file view: both sides show the whole file, scrolled to the current change, with the symbol start aligned across the columns (the earlier side is top-padded with blank lines); binary or very large files fall back to the symbol view
- Left/Right: move the divider between the source columns. Left collapses OLD so NEW fills the width, Right puts the split back, and Right again collapses NEW so OLD fills the width. The scroll position counts source lines, so the view stays on the same code as the columns resize, and line wrapping follows whichever side is visible
- `q` or Escape: quit

Review state is saved per comparison in:

```text
.differreview/<comparison>.json
```

`comments` prints the review back as plain text: every commented change with its category, location, reviewed flag, the comment, and the old/new source it was written on. The state file itself holds only symbol ids and comment strings, so this is the form to read a review in — including handing it to an AI agent and asking it to answer the comments:

```bash
dotnet run --project src/Differ.Cli -- comments
```

Source blocks are capped at 200 lines per side, with the location line pointing at the rest. Comments whose change is no longer part of the comparison — the fix landed, or the symbol id moved — are listed at the end instead of being dropped silently. Comments written in the file view (`m`) are covered too, so the report does not depend on which view they came from.

The working-tree comparison uses `state-<branch>.json` for the checked-out branch (`state-detached-at-<sha>.json` on a detached HEAD); a PR uses `pr-<number>.json`, and ranges use a sanitized form of the range, so marking things reviewed in one comparison never affects another. Because the working tree holds different changes on every branch, its state is per branch too: reviewed flags and comments from one branch never show up on the next. The review header names the branch the state belongs to.

## Current Behavior

- C# files are parsed with Roslyn.
- Types and members get stable ids based on namespace, containing type, name, and parameter types.
- Removed symbols are shown first.
- Added symbols are shown second.
- New and deleted C# files are represented by their added/removed symbols; a file-level item appears only when no symbols could be extracted (top-level statements, assembly attributes).
- Files Differ cannot analyze (non-C#) are listed under Other with a whole-file before/after view; binary and very large files are shown without content.
- The file view (`m` in `review`) applies that same whole-file treatment to every change, skipping Roslyn entirely. Its items are keyed by path alone, so a file carries one reviewed flag and one comment thread across both views and across status changes; its whole-file items are only built when the view is first opened, since reading every changed file costs a `git show` per file.
- The working-tree comparison also includes files that exist only on disk and are not staged yet; `git diff` never mentions those, but a review needs to see what was added. Files git ignores stay out, as does Differ's own `.differreview/` state.
- Line endings are normalized before comparing, so a file the editor rewrote as CRLF against an LF blob is not reported as changed.
- Changed methods, constructors, properties, and fields are shown with old/new source side by side.
- Whitespace-only changes (blank lines, indentation, line breaks) are not reported as changes; whitespace inside string literals still counts.
- A method or constructor whose parameter list changed is shown as one change with old/new side by side, as long as the pairing is unambiguous; when several overloads with the same name change at once they are listed as removed plus added.
- Test code is detected from attributes: `[TestFixture]`/`[TestClass]` on the type, or any `[Fact]`/`[Theory]`/`[Test]`/`[TestCase]`/`[TestCaseSource]`/`[TestMethod]`/`[DataTestMethod]` method in it — everything in such a type counts as test code, helpers included. The review view hides test changes by default (`t` shows them); `summary` marks them with `[test]`.
- Long source blocks scroll vertically in a synchronized side-by-side view.
- Change categories are color-coded in the review list.
- Changed classes are not shown just because their methods changed; classes are currently only useful as added/removed structural items.

## Known MVP Limits

- Rename detection for symbols is not implemented (file renames are followed, so a renamed file with unchanged content produces no noise).
- Renamed and moved methods appear as removed plus added.
- Untracked files are not included in the working-tree comparison.
- Enum members are not analyzed: adding, removing, or reordering values inside an enum produces no diff item.
- Events, indexers, operators, and delegates are not analyzed either, and type-level changes (base list, generic constraints, attributes) are not tracked.
- If `gh` is not installed, PR review assumes the PR targets the default branch.
