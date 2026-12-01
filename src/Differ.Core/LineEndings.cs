namespace Differ.Core;

public static class LineEndings
{
    // Git blobs hold LF while editors on Windows write CRLF back into the working
    // tree, and .gitattributes normalization hides that from 'git diff'. Differ
    // compares the two sides itself, so it normalizes on the way in. Without this,
    // every symbol whose canonical form keeps its original newlines - anything with
    // a doc comment, region, or block comment - shows up as changed on Windows.
    public static string Normalize(string text)
    {
        return text.Contains('\r', StringComparison.Ordinal)
            ? text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n')
            : text;
    }
}
