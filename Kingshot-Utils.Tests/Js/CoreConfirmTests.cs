using System.Diagnostics;

namespace Kingshot_Utils.Tests.Js;

/// <summary>
/// Escape backs out of a danger confirm (details.k-confirm) in k/core.js: the confirm holding the focus, else the last one open,
/// and the focus goes back to the confirm's own summary. Guards every delete and reset confirm on the site.
/// </summary>
public class CoreConfirmTests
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
    public void Escape_closes_a_confirm_and_returns_focus_to_its_summary_in_a_stub_dom()
    {
        var node = NodeRuntime.Require();
        var harness = Path.Combine(RepoRoot(), "Kingshot-Utils.Tests", "Js", "confirm-harness.js");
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
