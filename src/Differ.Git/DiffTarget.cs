using System.Text.RegularExpressions;

namespace Differ.Git;

public abstract record DiffTarget
{
    public sealed record WorkingTree : DiffTarget;

    public sealed record SingleRef(string Reference) : DiffTarget;

    public sealed record RefRange(string BaseReference, string HeadReference, bool UseMergeBase) : DiffTarget;

    public sealed record PullRequest(string Owner, string Repository, int Number, string Url) : DiffTarget;
}

public static partial class DiffTargetParser
{
    public static DiffTarget Parse(string? argument)
    {
        if (string.IsNullOrWhiteSpace(argument))
        {
            return new DiffTarget.WorkingTree();
        }

        var trimmed = argument.Trim();
        var pullRequest = PullRequestUrlRegex().Match(trimmed);
        if (pullRequest.Success)
        {
            return new DiffTarget.PullRequest(
                pullRequest.Groups["owner"].Value,
                pullRequest.Groups["repo"].Value,
                int.Parse(pullRequest.Groups["number"].Value),
                trimmed);
        }

        var mergeBaseSeparator = trimmed.IndexOf("...", StringComparison.Ordinal);
        if (mergeBaseSeparator >= 0)
        {
            return CreateRange(trimmed, mergeBaseSeparator, separatorLength: 3, useMergeBase: true);
        }

        var directSeparator = trimmed.IndexOf("..", StringComparison.Ordinal);
        if (directSeparator >= 0)
        {
            return CreateRange(trimmed, directSeparator, separatorLength: 2, useMergeBase: false);
        }

        return new DiffTarget.SingleRef(trimmed);
    }

    private static DiffTarget.RefRange CreateRange(
        string argument,
        int separatorIndex,
        int separatorLength,
        bool useMergeBase)
    {
        var baseReference = argument[..separatorIndex];
        var headReference = argument[(separatorIndex + separatorLength)..];
        return new DiffTarget.RefRange(
            baseReference.Length == 0 ? "HEAD" : baseReference,
            headReference.Length == 0 ? "HEAD" : headReference,
            useMergeBase);
    }

    [GeneratedRegex(@"^https?://(?:www\.)?github\.com/(?<owner>[^/\s]+)/(?<repo>[^/\s]+)/pull/(?<number>\d+)(?:[/?#].*)?$")]
    private static partial Regex PullRequestUrlRegex();
}
