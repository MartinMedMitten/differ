namespace Differ.Git;

public enum ComparisonKind
{
    WorkingTree,
    Commits
}

public sealed record Comparison(
    ComparisonKind Kind,
    string? BaseCommit,
    string? HeadCommit,
    string Label,
    string StateSlug);

public sealed class ComparisonResolver(GitClient git)
{
    public Comparison Resolve(DiffTarget target) => target switch
    {
        DiffTarget.WorkingTree => new Comparison(
            ComparisonKind.WorkingTree, null, null, "working tree vs HEAD", "state"),
        DiffTarget.RefRange range => ResolveRange(range),
        DiffTarget.SingleRef singleRef => ResolveSingleRef(singleRef),
        DiffTarget.PullRequest pullRequest => ResolvePullRequest(pullRequest),
        _ => throw new InvalidOperationException($"Unsupported diff target: {target}.")
    };

    private Comparison ResolveRange(DiffTarget.RefRange range)
    {
        var baseCommit = ResolveCommit(range.BaseReference);
        var headCommit = ResolveCommit(range.HeadReference);
        if (range.UseMergeBase)
        {
            baseCommit = git.MergeBase(baseCommit, headCommit);
        }

        var label = $"{range.BaseReference}{(range.UseMergeBase ? "..." : "..")}{range.HeadReference}";
        return new Comparison(ComparisonKind.Commits, baseCommit, headCommit, label, ToSlug(label));
    }

    private Comparison ResolveSingleRef(DiffTarget.SingleRef singleRef)
    {
        var headCommit = ResolveCommit(singleRef.Reference);
        var defaultBranch = git.ResolveDefaultBranch();
        var baseCommit = git.MergeBase(ResolveCommit(defaultBranch), headCommit);
        var label = $"{defaultBranch}...{singleRef.Reference}";
        return new Comparison(ComparisonKind.Commits, baseCommit, headCommit, label, ToSlug(label));
    }

    private Comparison ResolvePullRequest(DiffTarget.PullRequest pullRequest)
    {
        var remote = git.FindRemoteFor(pullRequest.Owner, pullRequest.Repository)
            ?? $"https://github.com/{pullRequest.Owner}/{pullRequest.Repository}.git";

        var headRef = $"refs/differ/pr-{pullRequest.Number}";
        git.Fetch(remote, $"+refs/pull/{pullRequest.Number}/head:{headRef}");
        var headCommit = ResolveCommit(headRef);

        var baseBranch = GitHubCli.TryGetPullRequestBaseBranch(pullRequest.Url);
        string baseTip;
        if (baseBranch is not null)
        {
            var baseRef = $"refs/differ/pr-{pullRequest.Number}-base";
            git.Fetch(remote, $"+refs/heads/{baseBranch}:{baseRef}");
            baseTip = ResolveCommit(baseRef);
        }
        else
        {
            baseBranch = git.ResolveDefaultBranch();
            baseTip = ResolveCommit(baseBranch);
        }

        var baseCommit = git.MergeBase(baseTip, headCommit);
        var label = $"PR #{pullRequest.Number} ({baseBranch}...head)";
        return new Comparison(ComparisonKind.Commits, baseCommit, headCommit, label, $"pr-{pullRequest.Number}");
    }

    private string ResolveCommit(string reference)
    {
        var commit = git.TryResolveCommit(reference) ?? git.TryResolveCommit($"origin/{reference}");
        return commit ?? throw new InvalidOperationException(
            $"Could not resolve '{reference}' (also tried 'origin/{reference}'). Fetch the branch or pass a valid ref.");
    }

    private static string ToSlug(string label)
    {
        return new string(label
            .Select(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_' ? c : '-')
            .ToArray());
    }
}
