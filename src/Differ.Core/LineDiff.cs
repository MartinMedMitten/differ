namespace Differ.Core;

public enum DiffLineKind
{
    Common,
    Removed,
    Added
}

public static class LineDiff
{
    // Classic longest-common-subsequence line matching: lines outside the LCS are
    // Removed on the old side and Added on the new side.
    public static (DiffLineKind[] OldLines, DiffLineKind[] NewLines) Classify(
        IReadOnlyList<string> oldLines,
        IReadOnlyList<string> newLines)
    {
        var oldCount = oldLines.Count;
        var newCount = newLines.Count;
        var lcs = new int[oldCount + 1, newCount + 1];

        for (var i = oldCount - 1; i >= 0; i--)
        {
            for (var j = newCount - 1; j >= 0; j--)
            {
                lcs[i, j] = StringComparer.Ordinal.Equals(oldLines[i], newLines[j])
                    ? lcs[i + 1, j + 1] + 1
                    : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);
            }
        }

        var oldKinds = new DiffLineKind[oldCount];
        var newKinds = new DiffLineKind[newCount];
        Array.Fill(oldKinds, DiffLineKind.Removed);
        Array.Fill(newKinds, DiffLineKind.Added);

        var oldIndex = 0;
        var newIndex = 0;
        while (oldIndex < oldCount && newIndex < newCount)
        {
            if (StringComparer.Ordinal.Equals(oldLines[oldIndex], newLines[newIndex]))
            {
                oldKinds[oldIndex] = DiffLineKind.Common;
                newKinds[newIndex] = DiffLineKind.Common;
                oldIndex++;
                newIndex++;
            }
            else if (lcs[oldIndex + 1, newIndex] >= lcs[oldIndex, newIndex + 1])
            {
                oldIndex++;
            }
            else
            {
                newIndex++;
            }
        }

        return (oldKinds, newKinds);
    }
}
