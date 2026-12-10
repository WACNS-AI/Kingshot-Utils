using System.Diagnostics;
using System.Text.Json;

namespace Kingshot_Utils.Tests.Js;

/// <summary>The schedule page's soft refresh (js/features/schedule.js), driven in Node against a stub DOM.</summary>
public class ScheduleScriptTests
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
        psi.ArgumentList.Add(Path.Combine(RepoRoot(), "Kingshot-Utils.Tests", "Js", "schedule-harness.js"));
        psi.ArgumentList.Add(Path.Combine(RepoRoot(), "Kingshot-Utils", "wwwroot", "js"));
        using var p = Process.Start(psi)!;
        var output = p.StandardOutput.ReadToEnd();
        var error = p.StandardError.ReadToEnd();
        Assert.True(p.WaitForExit(30_000));
        Assert.True(p.ExitCode == 0, output + error);
        return JsonDocument.Parse(output).RootElement;
    }

    [NodeFact]
    public void The_refresh_swaps_the_fragment_in_keeps_open_folds_and_the_scroll_and_skips_an_unchanged_answer()
    {
        var r = Run();
        Assert.Equal(60_000, r.GetProperty("firstDelay").GetInt32());
        Assert.Equal("<ul>new</ul>", r.GetProperty("swappedHtml").GetString());
        Assert.Equal(1, r.GetProperty("swappedEvents").GetInt32());
        Assert.True(r.GetProperty("openKept").GetBoolean());
        Assert.Equal("[0,120]", r.GetProperty("scrollKept").GetString());
        Assert.Equal(60_000, r.GetProperty("nextDelay").GetInt32());
        Assert.Equal(1, r.GetProperty("writesAfterSame").GetInt32());
    }

    [NodeFact]
    public void A_hidden_tab_or_a_failed_fetch_changes_nothing_and_zero_seconds_starts_no_timer()
    {
        var r = Run();
        Assert.Equal(0, r.GetProperty("hiddenFetches").GetInt32());
        Assert.Equal(1, r.GetProperty("hiddenRetries").GetInt32());
        Assert.Equal(0, r.GetProperty("failedWrites").GetInt32());
        Assert.Equal(1, r.GetProperty("failedRetries").GetInt32());
        Assert.Equal(0, r.GetProperty("zeroTimers").GetInt32());
    }
}
