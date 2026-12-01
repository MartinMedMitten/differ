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
        DiffTarget.WorkingTree => ResolveWorkingTree(),
        DiffTarget.RefRange range => ResolveRange(range),
        DiffTarget.SingleRef singleRef => ResolveSingleRef(singleRef),
        DiffTarget.PullRequest pullRequest => ResolvePullRequest(pullRequest),
        _ => throw new InvalidOperationException($"Unsupported diff target: {target}.")
    };

    // The working tree holds different changes on every branch, so the review state is
    // keyed by the checked-out branch. A single shared file would otherwise carry notes
    // and reviewed flags from one branch over to the next.
    private Comparison ResolveWorkingTree()
    {
        var head = git.TryGetCurrentBranch()
            ?? (git.TryResolveCommit("HEAD") is { } commit ? $"detached at {commit[..7]}" : null);

        return head is null
            ? new Comparison(ComparisonKind.WorkingTree, null, null, "working tree vs HEAD", "state")
            : new Comparison(
                ComparisonKind.WorkingTree, null, null, $"working tree vs HEAD ({head})", $"state-{ToSlug(head)}");
    }

    private Comparison ResolveRange(DiffTarget.RefRange range)
    {
        var baseCommit = ResolveCommitPreferRemote(range.BaseReference);
        var headCommit = ResolveCommitPreferRemote(range.HeadReference);
        if (range.UseMergeBase)
        {
            baseCommit = git.MergeBase(baseCommit, headCommit);
        }

        var label = $"{range.BaseReference}{(range.UseMergeBase ? "..." : "..")}{range.HeadReference}";
        return new Comparison(ComparisonKind.Commits, baseCommit, headCommit, label, ToSlug(label));
    }

    private Comparison ResolveSingleRef(DiffTarget.SingleRef singleRef)
    {
        var headCommit = ResolveCommitPreferRemote(singleRef.Reference);
        var defaultBranch = git.ResolveDefaultBranch();
        var baseCommit = git.MergeBase(ResolveCommitPreferRemote(defaultBranch), headCommit);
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

        var baseBranch = GitHubCli.TryGetPullRequestBaseBranch(pullRequest.Url)
            ?? git.GetRemoteDefaultBranch(remote);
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

    // A local branch (or an unfetched origin/* ref) can lag behind what is actually
    // pushed, which produces phantom diff items for changes that were later reverted.
    // Branch-like references are therefore fetched fresh from origin first; local
    // refs are only the fallback (unpushed branches, SHAs, tags, offline).
    private string ResolveCommitPreferRemote(string reference)
    {
        var branch = reference.StartsWith("origin/", StringComparison.Ordinal)
            ? reference["origin/".Length..]
            : reference;
        var fetchedRef = $"refs/differ/fetched-{branch.Replace('/', '-')}";

        if (git.TryFetch("origin", $"+refs/heads/{branch}:{fetchedRef}") &&
            git.TryResolveCommit(fetchedRef) is { } fetchedCommit)
        {
            return fetchedCommit;
        }

        return ResolveCommit(reference);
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
