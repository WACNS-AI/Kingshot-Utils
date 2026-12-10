using System.Diagnostics;

namespace Kingshot_Utils.Tests.Js;

/// <summary>The header strip's dismiss (js/k/strip.js), driven in Node against a stub DOM and a stub localStorage (strip-harness.js lists the checks).</summary>
public class StripScriptTests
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
    public void A_dismissal_hides_the_strip_for_the_hours_then_it_returns_and_storage_failures_change_nothing()
    {
        var node = NodeRuntime.Require();
        var psi = new ProcessStartInfo(node) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        psi.ArgumentList.Add(Path.Combine(RepoRoot(), "Kingshot-Utils.Tests", "Js", "strip-harness.js"));
        psi.ArgumentList.Add(Path.Combine(RepoRoot(), "Kingshot-Utils", "wwwroot", "js"));
        using var p = Process.Start(psi)!;
        var output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
        Assert.True(p.WaitForExit(30_000));
        Assert.True(p.ExitCode == 0, output);
    }

    [NodeFact]
    public void Early_script_hides_a_dismissed_strip_before_the_first_paint()
    {
        // early.js reads the layout's meta (the dismiss hours) and ks_strip_hidden, and marks <html> k-strip-hidden while the dismissal lasts.
        var script = Path.Combine(RepoRoot(), "Kingshot-Utils", "wwwroot", "js", "early.js");
        var code =
            "const run=(hours,stored)=>{const c=new Set();"
            + "globalThis.document={documentElement:{classList:{add(n){c.add(n);}}},querySelector:(s)=>hours===null?null:{content:hours}};"
            + "globalThis.localStorage={getItem:(k)=>k==='ks_strip_hidden'?stored:null};globalThis.addEventListener=()=>{};"
            + "(0,eval)(require('fs').readFileSync(process.argv[1],'utf8'));return c.has('k-strip-hidden');};"
            + "const s=(h)=>String(Math.floor((Date.now()-h*3600000)/1000));"
            + "console.log(JSON.stringify([run('24',s(1)),run('24',s(25)),run('24',s(-1)),run('0',s(1)),run(null,s(1)),run('24',null)]));";
        var psi = new ProcessStartInfo(NodeRuntime.Require()) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        psi.ArgumentList.Add("-e");
        psi.ArgumentList.Add(code);
        psi.ArgumentList.Add(script);
        using var p = Process.Start(psi)!;
        var output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
        Assert.True(p.WaitForExit(30_000));
        Assert.Equal("[true,false,false,false,false,false]", output.Trim());
    }
}
