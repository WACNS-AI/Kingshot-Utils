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
        var psi = new ProcessStartInfo(node) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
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
    }

    [NodeFact]
    public void Ignored_inside_tables()
    {
        var r = Run("table");
        Assert.Equal(0, r.GetProperty("observed").GetInt32());
        Assert.Equal(1, r.GetProperty("writes").GetInt32());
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
        Assert.Equal(0.3, r.GetProperty("threshold").GetDouble());
        Assert.Equal(0, r.GetProperty("watched").GetInt32());
    }

    [NodeFact]
    public void Duration_at_most_600ms()
    {
        foreach (var c in Run("final").GetProperty("cases").EnumerateArray())
            Assert.InRange(c.GetProperty("elapsed").GetDouble(), 1, 616); // 600 ms plus the last 16 ms frame step of the fake clock
    }

    [NodeFact]
    public void Draw_arms_the_lines_then_runs_on_view()
    {
        var r = Run("draw");
        Assert.Equal("armed", r.GetProperty("armed").GetString());
        Assert.Equal("1", r.GetProperty("pathLength").GetString());
        Assert.Equal("running", r.GetProperty("running").GetString());
    }
}
