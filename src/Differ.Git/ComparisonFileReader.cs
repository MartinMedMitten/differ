using Differ.Core;

namespace Differ.Git;

// Reads full file contents for the two sides of a comparison, for views that
// want to show a symbol in its whole-file context. Binary files, very large
// files, and read failures come back as null so callers can fall back.
public sealed class ComparisonFileReader(GitClient git, Comparison comparison)
{
    public string? ReadOldFile(string path)
    {
        return Guard(() => comparison.Kind == ComparisonKind.WorkingTree
            ? git.Show("HEAD", path)
            : git.Show(comparison.BaseCommit!, path));
    }

    public string? ReadNewFile(string path)
    {
        return Guard(() =>
        {
            if (comparison.Kind == ComparisonKind.WorkingTree)
            {
                var root = git.WorkingDirectory ?? Directory.GetCurrentDirectory();
                return LineEndings.Normalize(File.ReadAllText(Path.Combine(root, path)));
            }

            return git.Show(comparison.HeadCommit!, path);
        });
    }

    private static string? Guard(Func<string> read)
    {
        try
        {
            var text = read();
            return text.Length > 512_000 || text.Contains('\0') ? null : text;
        }
        catch
        {
            return null;
        }
    }
}
