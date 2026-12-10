using System.Diagnostics;
using System.Text.Json;

namespace Kingshot_Utils.Tests.Js;

/// <summary>The roster's selection bar (js/features/alliance-roster.js): it shows from one tick, Compare needs two and at most the configured limit.</summary>
public class AllianceRosterScriptTests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Kingshot-Utils.slnx")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }

    private static JsonElement Run()
    {
        var psi = new ProcessStartInfo(NodeRuntime.Require()) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        psi.ArgumentList.Add(Path.Combine(RepoRoot(), "Kingshot-Utils.Tests", "Js", "alliance-roster-harness.js"));
        psi.ArgumentList.Add(Path.Combine(RepoRoot(), "Kingshot-Utils", "wwwroot", "js"));
        using var p = Process.Start(psi)!;
        var output = p.StandardOutput.ReadToEnd();
        var error = p.StandardError.ReadToEnd();
        Assert.True(p.WaitForExit(30_000));
        Assert.True(p.ExitCode == 0, output + error);
        return JsonDocument.Parse(output).RootElement.Clone();
    }

    [NodeFact]
    public void The_bar_is_hidden_with_nothing_ticked_and_compare_needs_two()
    {
        var r = Run();
        Assert.False(r.GetProperty("none").GetProperty("visible").GetBoolean());
        var one = r.GetProperty("one");
        Assert.True(one.GetProperty("visible").GetBoolean());
        Assert.False(one.GetProperty("canCompare").GetBoolean());
        Assert.Equal(1, one.GetProperty("count").GetInt32());
    }

    [NodeFact]
    public void Compare_links_the_ticked_ids_and_stops_past_the_limit()
    {
        var r = Run();
        var three = r.GetProperty("three");
        Assert.True(three.GetProperty("canCompare").GetBoolean());
        Assert.Equal("/players/compare?ids=1001,1002,1003", three.GetProperty("href").GetString());
        var seven = r.GetProperty("seven");
        Assert.True(seven.GetProperty("tooMany").GetBoolean());
        Assert.False(seven.GetProperty("canCompare").GetBoolean());
        Assert.Equal("/players/compare?ids=", seven.GetProperty("href").GetString());
    }
}
