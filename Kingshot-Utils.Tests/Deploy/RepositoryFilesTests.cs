using System.Diagnostics;
using Kingshot_Utils.Tests.Infrastructure;

namespace Kingshot_Utils.Tests.Deploy;

/// <summary>Guards what the repository holds, by asking git for the files it tracks.</summary>
public class RepositoryFilesTests
{
    /// <summary>
    /// Test output (browser traces, screenshots, trx) is listed in .gitignore, but ignoring a folder does not untrack what
    /// is already in it: a merge on 2026-12-04 brought 18 old traces (27 MB) back after they had been removed, and from
    /// then on every CI job checked them out and every unit shard uploaded them again with its results.
    /// </summary>
    [Fact]
    public void No_test_output_is_committed()
    {
        var tracked = TrackedFiles();
        if (tracked is null)
        {
            // Not a git checkout (a source archive): nothing to ask. CI always tests a checkout, so there it must answer.
            Assert.False(Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true", "git ls-files failed in CI");
            return;
        }

        var output = tracked.Where(f => f.StartsWith("TestResults/", StringComparison.Ordinal) || f.Contains("/TestResults/")).ToList();

        Assert.True(
            output.Count == 0,
            $"{output.Count} test output file(s) are committed; remove them with 'git rm -r --cached TestResults': "
                + string.Join(", ", output.Take(5))
        );
    }

    /// <summary>Every path git tracks, with forward slashes; null when the folder is not a git checkout.</summary>
    private static List<string>? TrackedFiles()
    {
        var info = new ProcessStartInfo("git")
        {
            WorkingDirectory = RepoPaths.RepoRoot(),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        info.ArgumentList.Add("ls-files");
        info.ArgumentList.Add("-z");
        using var git = Process.Start(info);
        Assert.NotNull(git);
        var errors = git.StandardError.ReadToEndAsync();
        var listed = git.StandardOutput.ReadToEnd();
        git.WaitForExit();
        _ = errors.Result;
        return git.ExitCode == 0 ? listed.Split('\0', StringSplitOptions.RemoveEmptyEntries).ToList() : null;
    }
}
