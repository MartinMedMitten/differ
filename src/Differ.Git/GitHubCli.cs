using System.Diagnostics;

namespace Differ.Git;

public static class GitHubCli
{
    public static string? TryGetPullRequestBaseBranch(string pullRequestUrl)
    {
        try
        {
            var startInfo = new ProcessStartInfo("gh")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false
            };

            foreach (var argument in new[] { "pr", "view", pullRequestUrl, "--json", "baseRefName", "--jq", ".baseRefName" })
            {
                startInfo.ArgumentList.Add(argument);
            }

            using var process = Process.Start(startInfo);
            if (process is null)
            {
                return null;
            }

            var output = process.StandardOutput.ReadToEnd();
            process.StandardError.ReadToEnd();
            process.WaitForExit();

            if (process.ExitCode != 0)
            {
                return null;
            }

            var branch = output.Trim();
            return branch.Length == 0 ? null : branch;
        }
        catch
        {
            return null;
        }
    }
}
