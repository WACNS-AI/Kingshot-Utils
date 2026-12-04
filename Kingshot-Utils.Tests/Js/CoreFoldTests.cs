using System.Diagnostics;

namespace Kingshot_Utils.Tests.Js;

/// <summary>
/// A link or redirect to #id (a row or a fold) opens the closed folds around it and scrolls it into view, on load and on
/// hashchange, so a long list that starts closed is still reachable from an anchor.
/// </summary>
public class CoreFoldTests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Kingshot-Utils.slnx")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }

    [NodeFact]
    public void A_hash_opens_the_closed_folds_around_its_target_in_a_stub_dom()
    {
        var node = NodeRuntime.Require();
        var harness = Path.Combine(RepoRoot(), "Kingshot-Utils.Tests", "Js", "fold-harness.js");
        var jsRoot = Path.Combine(RepoRoot(), "Kingshot-Utils", "wwwroot", "js");
        var psi = new ProcessStartInfo(node)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        psi.ArgumentList.Add(harness);
        psi.ArgumentList.Add(jsRoot);
        using var p = Process.Start(psi)!;
        var output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
        Assert.True(p.WaitForExit(30_000));
        Assert.True(p.ExitCode == 0, output);
    }
}
