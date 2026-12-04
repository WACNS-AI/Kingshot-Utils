using System.Diagnostics;

namespace Kingshot_Utils.Tests.Js;

/// <summary>
/// The top navigation tabs and the account button are native popovers: the browser closes them on Escape and an outside
/// click. site.js places a menu under its button where CSS anchor positioning is missing (both directions, kept on screen)
/// and closes it when Tab moves the focus out of it.
/// </summary>
public class SiteJsMenuTests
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
    public void Popover_menus_are_placed_without_anchoring_and_close_when_tab_leaves_in_a_stub_dom()
    {
        var node = NodeRuntime.Require();
        var harness = Path.Combine(RepoRoot(), "Kingshot-Utils.Tests", "Js", "menu-harness.js");
        var siteJs = Path.Combine(RepoRoot(), "Kingshot-Utils", "wwwroot", "js", "site.js");
        var psi = new ProcessStartInfo(node)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        psi.ArgumentList.Add(harness);
        psi.ArgumentList.Add(siteJs);
        using var p = Process.Start(psi)!;
        var output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
        Assert.True(p.WaitForExit(30_000));
        Assert.True(p.ExitCode == 0, output);
    }
}
