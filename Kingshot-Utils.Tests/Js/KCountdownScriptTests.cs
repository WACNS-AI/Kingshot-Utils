using System.Diagnostics;

namespace Kingshot_Utils.Tests.Js;

/// <summary>js/k/countdown.js in a stub DOM with a clock the harness moves (k-countdown-harness.js lists what each scenario checks).</summary>
public class KCountdownScriptTests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Kingshot-Utils.slnx")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }

    private static void RunScenario(string scenario)
    {
        var node = NodeRuntime.Require();
        var psi = new ProcessStartInfo(node)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        psi.ArgumentList.Add(Path.Combine(RepoRoot(), "Kingshot-Utils.Tests", "Js", "k-countdown-harness.js"));
        psi.ArgumentList.Add(Path.Combine(RepoRoot(), "Kingshot-Utils", "wwwroot", "js"));
        psi.ArgumentList.Add(scenario);
        using var p = Process.Start(psi)!;
        var output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
        Assert.True(p.WaitForExit(30_000));
        Assert.True(p.ExitCode == 0, output);
    }

    /// <summary>Only the digit that changed rolls; the next tick is due when the minute (or second) turns; the polite line follows the minute.</summary>
    [NodeFact]
    public void Rolls_only_changed_digits() => RunScenario("roll");

    /// <summary>With prefers-reduced-motion the new digit replaces the old one with no strip and no animation.</summary>
    [NodeFact]
    public void Reduced_motion_swaps_text() => RunScenario("reduced");

    /// <summary>Crossing zero reloads once (after its jitter); a page that loads already at zero, or with data-reload="0", does not reload.</summary>
    [NodeFact]
    public void Reaching_zero_reloads_once() => RunScenario("zero");

    /// <summary>The reload waits a random 0 to 3 seconds: the shortest draw fires at 0 ms, the longest at 3000 ms, never a reload before its timer.</summary>
    [NodeFact]
    public void Reload_jitter_stays_within_three_seconds()
    {
        RunScenario("zero");
        RunScenario("zero-late");
    }

    /// <summary>A repeating countdown (data-repeat) moves its target forward by whole periods at zero, keeps counting and never reloads.</summary>
    [NodeFact]
    public void Daily_reset_rolls_forward_without_reload() => RunScenario("repeat");

    /// <summary>A device clock a day wrong changes neither the digits at first paint nor the moment of the reload: data-now rules.</summary>
    [NodeFact]
    public void A_skewed_device_clock_does_not_change_the_digits() => RunScenario("skew");
}
