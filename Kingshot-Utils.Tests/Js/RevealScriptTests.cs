using System.Diagnostics;
using System.Text.Json;

namespace Kingshot_Utils.Tests.Js;

/// <summary>js/k/reveal.js in a stub DOM with a fake clock: the count-up ends on the server's text, runs once, stays out of tables and does nothing under reduced motion.</summary>
public class RevealScriptTests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Kingshot-Utils.slnx")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }

    private static JsonElement Run(string scenario)
    {
        var node = NodeRuntime.Require();
        var psi = new ProcessStartInfo(node) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, StandardOutputEncoding = System.Text.Encoding.UTF8 };
        psi.ArgumentList.Add(Path.Combine(RepoRoot(), "Kingshot-Utils.Tests", "Js", "reveal-harness.js"));
        psi.ArgumentList.Add(Path.Combine(RepoRoot(), "Kingshot-Utils", "wwwroot", "js"));
        psi.ArgumentList.Add(scenario);
        using var p = Process.Start(psi)!;
        var stdout = p.StandardOutput.ReadToEnd();
        var stderr = p.StandardError.ReadToEnd();
        Assert.True(p.WaitForExit(30_000));
        Assert.True(p.ExitCode == 0, stdout + stderr);
        return JsonDocument.Parse(stdout).RootElement.Clone();
    }

    [NodeFact]
    public void Final_text_equals_server_text()
    {
        foreach (var c in Run("final").GetProperty("cases").EnumerateArray())
        {
            var text = c.GetProperty("text").GetString();
            Assert.Equal(text, c.GetProperty("final").GetString());
            Assert.NotEqual(text, c.GetProperty("first").GetString()); // it really started from zero
        }
    }

    [NodeFact]
    public void The_count_starts_at_zero_in_the_same_style()
    {
        var cases = Run("final").GetProperty("cases").EnumerateArray().ToDictionary(c => c.GetProperty("text").GetString()!, c => c.GetProperty("first").GetString());
        Assert.Equal("0", cases["1,234,567"]);
        Assert.Equal("0.0K", cases["12.5K"]);
        Assert.Equal("٠", cases["١٬٢٣٤٬٥٦٧"]);
        Assert.Equal("+٠٫٠ مليون", cases["+٣٫٥ مليون"]);
        Assert.Equal("+0%", cases["+12%"]);
    }

    [NodeFact]
    public void Ignored_inside_tables()
    {
        var r = Run("table");
        Assert.Equal(0, r.GetProperty("observers").GetInt32());
        Assert.Equal(1, r.GetProperty("writes").GetInt32());
    }

    [NodeFact]
    public void Only_plain_numbers_are_animated()
    {
        foreach (var c in Run("skip").GetProperty("cases").EnumerateArray())
        {
            Assert.Equal(0, c.GetProperty("watched").GetInt32());
            Assert.Equal(1, c.GetProperty("writes").GetInt32()); // times, versions, negatives, ranks, text and zero are never written to
        }
    }

    [NodeFact]
    public void No_op_under_reduced_motion()
    {
        var r = Run("reduced");
        Assert.Equal(0, r.GetProperty("observers").GetInt32());
        Assert.Equal(1, r.GetProperty("writes").GetInt32());
        Assert.Equal(0, r.GetProperty("drawObservers").GetInt32());
        Assert.Equal(JsonValueKind.Null, r.GetProperty("drawState").ValueKind);
        Assert.Equal(1, r.GetProperty("normal").GetInt32()); // the same markup is observed without the preference
    }

    [NodeFact]
    public void Runs_once()
    {
        var r = Run("once");
        Assert.Equal(r.GetProperty("before").GetInt32(), r.GetProperty("after").GetInt32());
        Assert.Equal(0, r.GetProperty("watched").GetInt32());
        Assert.Contains(0.3, r.GetProperty("thresholds").EnumerateArray().Select(t => t.GetDouble()));
    }

    [NodeFact]
    public void Duration_at_most_600ms()
    {
        foreach (var c in Run("final").GetProperty("cases").EnumerateArray())
            Assert.InRange(c.GetProperty("elapsed").GetDouble(), 1, 616); // 600 ms plus the last 16 ms frame step of the fake clock
    }

    [NodeFact]
    public void Duration_comes_from_the_css_token_and_never_exceeds_600ms()
    {
        var ms = Run("duration").GetProperty("ms").EnumerateArray().Select(m => m.GetDouble()).ToArray();
        Assert.InRange(ms[0], 600, 616);
        Assert.InRange(ms[1], 300, 316); // 0.3s
        Assert.InRange(ms[2], 600, 616); // 2000ms is capped
        Assert.InRange(ms[3], 300, 316);
    }

    [NodeFact]
    public void An_element_on_screen_at_load_starts_counting_inside_init()
    {
        var r = Run("aboveFold");
        Assert.Equal("0", r.GetProperty("afterInit").GetString()); // never the final number first, then a jump to zero
        Assert.Equal(0, r.GetProperty("watched").GetInt32());
        Assert.Equal("1,234,567", r.GetProperty("final").GetString());
        Assert.Equal(JsonValueKind.Null, r.GetProperty("label").ValueKind);
    }

    [NodeFact]
    public void A_below_the_fold_element_is_armed_with_the_real_value_for_assistive_tech_and_restored_on_print_hide_and_unload()
    {
        var r = Run("belowFold");
        Assert.Equal("0", r.GetProperty("armedText").GetString());
        Assert.Equal("1,234,567", r.GetProperty("label").GetString()); // the real value, in a visually hidden sibling
        Assert.Equal("k-stat__sr", r.GetProperty("srClass").GetString());
        Assert.Equal("true", r.GetProperty("ariaHidden").GetString()); // the animated number is hidden from screen readers
        Assert.Equal("1,234,567", r.GetProperty("finalAttr").GetString());
        Assert.Equal(1, r.GetProperty("watched").GetInt32());
        foreach (var name in new[] { "beforeprint", "pagehide", "hidden" })
        {
            var x = r.GetProperty("restored").GetProperty(name);
            Assert.Equal("1,234,567", x.GetProperty("text").GetString());
            Assert.Equal(JsonValueKind.Null, x.GetProperty("label").ValueKind); // sibling removed: no duplicate announcement
            Assert.Equal(JsonValueKind.Null, x.GetProperty("ariaHidden").ValueKind);
            Assert.Equal(JsonValueKind.Null, x.GetProperty("finalAttr").ValueKind);
        }
        Assert.Equal("0", r.GetProperty("visibleKeepsArmed").GetString());
        Assert.Equal("1,234", r.GetProperty("zeroRectFallback").GetString()); // never laid out: the bounded fallback restores it
        Assert.Equal("0", r.GetProperty("laidOutStaysArmed").GetString());
    }

    [NodeFact]
    public void Draw_arms_runs_on_view_and_gives_the_lines_back_afterwards()
    {
        var r = Run("draw");
        Assert.Equal("armed", r.GetProperty("armed").GetString());
        Assert.Equal("1", r.GetProperty("pathLength").GetString());
        Assert.Equal("running", r.GetProperty("running").GetString());
        Assert.Equal(JsonValueKind.Null, r.GetProperty("afterState").ValueKind); // a dashed series is not left with the draw's dash array
        Assert.Equal(JsonValueKind.Null, r.GetProperty("afterPathLength").ValueKind);
        Assert.Equal("running", r.GetProperty("tallRuns").GetString()); // 10% of a tall chart is half a screen
        Assert.Equal("armed", r.GetProperty("tinyWaits").GetString());
        Assert.Equal("running", r.GetProperty("aboveFoldDraw").GetString());
        Assert.Equal(JsonValueKind.Null, r.GetProperty("printState").ValueKind);
    }

    [NodeFact]
    public void A_wrapper_counts_each_plain_stat_value_inside_it_except_in_tables()
    {
        var r = Run("container");
        Assert.Equal(2, r.GetProperty("watched").GetInt32()); // 1,234 and 7.5K only: a time and a value in a table are left alone
        Assert.Equal(["0", "12:30", "99", "0.0K"], r.GetProperty("armed").EnumerateArray().Select(x => x.GetString()).ToArray());
        Assert.Equal(["1,234", "12:30", "99", "7.5K"], r.GetProperty("final").EnumerateArray().Select(x => x.GetString()).ToArray());
    }

    [NodeFact]
    public void A_wrapper_draws_the_sparklines_inside_it()
    {
        var r = Run("drawContainer");
        Assert.Equal("armed", r.GetProperty("armed").GetString());
        Assert.All(r.GetProperty("pathLengths").EnumerateArray(), p => Assert.Equal("1", p.GetString()));
        Assert.Equal("running", r.GetProperty("running").GetString());
    }

    [NodeFact]
    public void A_first_callback_below_30_percent_does_not_start_the_reveal_and_a_later_one_does()
    {
        var r = Run("ratio");
        Assert.Equal("0", r.GetProperty("afterLow").GetProperty("text").GetString()); // still armed
        Assert.Equal(1, r.GetProperty("afterLow").GetProperty("watched").GetInt32()); // still observed
        Assert.Equal(2, r.GetProperty("afterLow").GetProperty("frames").GetInt32()); // the original text and the zero form, nothing more
        Assert.Equal(0, r.GetProperty("afterHigh").GetProperty("watched").GetInt32());
        Assert.Equal("1,234", r.GetProperty("final").GetString());
        Assert.True(r.GetProperty("writes").GetInt32() > 10);
    }
}
