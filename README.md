# Aidiff

Prototype for an AI-oriented structural diff reviewer.

The first slice focuses on C# and compares the current Git working tree against `HEAD`.

## Commands

```bash
dotnet run --project src/Aidiff.Cli -- summary
dotnet run --project src/Aidiff.Cli -- review
```

`summary` prints grouped structural changes.

`review` opens a simple keyboard-driven review loop:

- Up/Down or `j`/`k`: move between changes
- `w`/`s`: scroll the current source view one line at a time
- PageUp/PageDown: scroll the current source view faster
- Home/End: jump to top/bottom of the current source view
- Space: mark/unmark reviewed
- `u`: toggle unreviewed-only filter
- `q` or Escape: quit

Review state is saved in:

```text
.aidiffreview/state.json
```

## Current Behavior

- C# files are parsed with Roslyn.
- Types and members get stable ids based on namespace, containing type, name, and parameter types.
- Removed symbols are shown first.
- Added symbols are shown second.
- New files are shown before changed members.
- Changed methods, constructors, properties, and fields are shown with old/new source side by side.
- Long source blocks scroll vertically in a synchronized side-by-side view.
- Change categories are color-coded in the review list.
- Changed classes are not shown just because their methods changed; classes are currently only useful as added/removed structural items.

## Known MVP Limits

- Rename detection is not implemented.
- Moved methods appear as removed plus added.
- Only Git working tree versus `HEAD` is supported.
- Non-C# file changes are listed as unclassified.
