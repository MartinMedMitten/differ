using System.Diagnostics;
using System.Text;
using Differ.Core;

namespace Differ.Git;

public sealed class GitClient(string? workingDirectory = null)
{
    public string? WorkingDirectory { get; } = workingDirectory;

    public static string DiscoverRepoRoot(string startDirectory)
    {
        return new GitClient(startDirectory).Run("rev-parse", "--show-toplevel").Trim();
    }

    public string Run(params string[] arguments)
    {
        if (!TryRun(out var output, out var error, arguments))
        {
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(error)
                ? $"git {string.Join(" ", arguments)} failed."
                : error.Trim());
        }

        return output;
    }

    public bool TryRun(out string output, out string error, params string[] arguments)
    {
        var startInfo = new ProcessStartInfo("git")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            // Git emits UTF-8; without this, .NET decodes the streams with the
            // console code page, which turns non-ASCII identifiers into mojibake
            // on one side of the comparison and produces phantom diff items.
            StandardOutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            StandardErrorEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)
        };

        if (WorkingDirectory is not null)
        {
            startInfo.WorkingDirectory = WorkingDirectory;
        }

        // Keep non-ASCII paths readable instead of quoted octal escapes.
        startInfo.ArgumentList.Add("-c");
        startInfo.ArgumentList.Add("core.quotepath=false");
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Could not start git.");
        output = process.StandardOutput.ReadToEnd();
        error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        return process.ExitCode == 0;
    }

    public string? TryResolveCommit(string reference)
    {
        return TryRun(out var output, out _, "rev-parse", "--verify", "--quiet", $"{reference}^{{commit}}")
            ? output.Trim()
            : null;
    }

    public string? TryGetCurrentBranch()
    {
        return TryRun(out var output, out _, "symbolic-ref", "--short", "--quiet", "HEAD") &&
               output.Trim() is { Length: > 0 } branch
            ? branch
            : null;
    }

    public string MergeBase(string first, string second)
    {
        return Run("merge-base", first, second).Trim();
    }

    public void Fetch(string remote, string refSpec)
    {
        Run("fetch", "--quiet", remote, refSpec);
    }

    public bool TryFetch(string remote, string refSpec)
    {
        return TryRun(out _, out _, "fetch", "--quiet", remote, refSpec);
    }

    public string? GetRemoteDefaultBranch(string remote)
    {
        if (!TryRun(out var output, out _, "ls-remote", "--symref", remote, "HEAD"))
        {
            return null;
        }

        const string prefix = "ref: refs/heads/";
        foreach (var line in output.Split('\n'))
        {
            if (!line.StartsWith(prefix, StringComparison.Ordinal))
            {
                continue;
            }

            var end = line.IndexOf('\t', StringComparison.Ordinal);
            var branch = end > prefix.Length ? line[prefix.Length..end] : line[prefix.Length..];
            return branch.Trim();
        }

        return null;
    }

    public string Show(string committish, string path)
    {
        var gitPath = path.Replace(Path.DirectorySeparatorChar, '/');
        return LineEndings.Normalize(Run("show", $"{committish}:{gitPath}"));
    }

    public IReadOnlyList<GitFileChange> GetChangedFiles(string baseCommittish, string? headCommittish = null)
    {
        var output = headCommittish is null
            ? Run("diff", "--name-status", "-M", baseCommittish)
            : Run("diff", "--name-status", "-M", baseCommittish, headCommittish);

        var changes = new List<GitFileChange>();
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.TrimEnd('\r').Split('\t');
            if (parts.Length < 2)
            {
                continue;
            }

            changes.Add(parts[0][0] switch
            {
                'A' => new GitFileChange(GitFileStatus.Added, ToNativePath(parts[1])),
                'M' or 'T' => new GitFileChange(GitFileStatus.Modified, ToNativePath(parts[1])),
                'D' => new GitFileChange(GitFileStatus.Deleted, ToNativePath(parts[1])),
                'R' when parts.Length >= 3 => new GitFileChange(GitFileStatus.Renamed, ToNativePath(parts[2]), ToNativePath(parts[1])),
                'C' when parts.Length >= 3 => new GitFileChange(GitFileStatus.Added, ToNativePath(parts[2])),
                _ => new GitFileChange(GitFileStatus.Other, ToNativePath(parts[^1]))
            });
        }

        return changes;
    }

    // Files that are new on disk but not yet staged are part of "working tree vs
    // HEAD" even though 'git diff' never mentions them. Ignored files stay out.
    public IReadOnlyList<string> GetUntrackedFiles()
    {
        return Run("ls-files", "--others", "--exclude-standard")
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => ToNativePath(line.TrimEnd('\r')))
            .ToArray();
    }

    public string? FindRemoteFor(string owner, string repository)
    {
        var output = Run("remote", "-v");
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Split(['\t', ' '], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2 && UrlMatches(parts[1], owner, repository))
            {
                return parts[0];
            }
        }

        return null;
    }

    public string ResolveDefaultBranch()
    {
        if (TryRun(out var head, out _, "symbolic-ref", "--short", "refs/remotes/origin/HEAD"))
        {
            return head.Trim();
        }

        foreach (var candidate in new[] { "origin/main", "origin/master", "main", "master" })
        {
            if (TryResolveCommit(candidate) is not null)
            {
                return candidate;
            }
        }

        throw new InvalidOperationException(
            "Could not determine the default branch. Run 'git remote set-head origin --auto' " +
            "or pass an explicit base, e.g. 'differ review main..feature'.");
    }

    private static bool UrlMatches(string url, string owner, string repository)
    {
        var normalized = url.TrimEnd('/');
        if (normalized.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
        {
            normalized = normalized[..^4];
        }

        return normalized.EndsWith($"github.com/{owner}/{repository}", StringComparison.OrdinalIgnoreCase) ||
               normalized.EndsWith($"github.com:{owner}/{repository}", StringComparison.OrdinalIgnoreCase);
    }

    private static string ToNativePath(string gitPath) => gitPath.Replace('/', Path.DirectorySeparatorChar);
}

public sealed record GitFileChange(GitFileStatus Status, string Path, string? OldPath = null);

public enum GitFileStatus
{
    Added,
    Modified,
    Deleted,
    Renamed,
    Other
}
