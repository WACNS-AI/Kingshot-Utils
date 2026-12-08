using System.Diagnostics;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Kingshot_Utils.Features.Shell;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Features;
using Kingshot_Utils.Tests.Infrastructure;
using Kingshot_Utils.Tests.Js;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.V2;

/// <summary>Page morphs: the names shared by a list row and a detail hero, the CSS that turns navigation transitions on, and the script that names the clicked row.</summary>
public class TransitionTests
{
    private static string Css(string file) =>
        Regex.Replace(
            File.ReadAllText(Path.Combine(SiteCssTests.RepoRoot(), "Kingshot-Utils", "wwwroot", "css", file)).Replace("\r\n", "\n"),
            @"/\*.*?\*/",
            "",
            RegexOptions.Singleline
        );

    [Theory]
    [InlineData("player", "7", "k-hero-player-7")]
    [InlineData("Player", "AB7", "k-hero-player-ab7")]
    [InlineData("alliance", "a b", "k-hero-alliance-a-x20-b")]
    [InlineData("kingdom", "12\"><x", "k-hero-kingdom-12-x22--x3e--x3c-x")]
    public void Names_are_sanitised(string kind, string id, string expected)
    {
        var name = VtNames.Hero(kind, id);
        Assert.Equal(expected, name);
        Assert.Matches("^[a-z0-9-]+$", name);
    }

    [Fact]
    public void Different_ids_never_share_a_name()
    {
        string[] ids = ["a b", "a-b", "a_b", "a.b", "A-B", "ab", "a\u00e9", "a\u00c9x", "7", "07", ""];
        var seen = new Dictionary<string, string>();
        foreach (var id in ids)
        {
            var name = VtNames.Hero("player", id);
            // Case may collapse (the name is lower case by contract); other characters are escaped, not dropped.
            Assert.True(
                seen.TryAdd(name, id) || string.Equals(seen[name], id, StringComparison.OrdinalIgnoreCase),
                $"{id} collides with {seen.GetValueOrDefault(name)}"
            );
        }
        Assert.NotEqual(VtNames.Hero("player", "7"), VtNames.Hero("alliance", "7"));
        Assert.NotEqual(VtNames.Hero("player", "7") + VtNames.AvatarSuffix, VtNames.Hero("player", "7") + VtNames.NameSuffix);
    }

    [Fact]
    public void Css_has_navigation_auto_and_reduced_motion_off()
    {
        var css = Css("app.css");
        Assert.Matches(@"@view-transition\s*\{\s*navigation:\s*auto;?\s*\}", css);
        Assert.Contains("::view-transition-old(root)", css);
        Assert.Contains("::view-transition-new(root)", css);
        Assert.Matches(@"@media \(prefers-reduced-motion: reduce\)\s*\{\s*@view-transition\s*\{\s*navigation:\s*none;?\s*\}", css);
        Assert.Contains("navigation:auto", Css("app.min.css").Replace(" ", ""));
    }

    [NodeFact]
    public void An_aborted_transition_raises_no_unhandled_rejection()
    {
        // early.js (a classic script in <head>, so it is there before the first pagereveal) holds the listeners.
        var script = Path.Combine(SiteCssTests.RepoRoot(), "Kingshot-Utils", "wwwroot", "js", "early.js");
        var code =
            "let bad=0; process.on('unhandledRejection',()=>bad++); const L={};"
            + "globalThis.document={documentElement:{classList:{add(){}}}}; globalThis.addEventListener=(t,f)=>{(L[t]??=[]).push(f);};"
            + "(0,eval)(require('fs').readFileSync(process.argv[1],'utf8'));"
            + "if(!L.pageswap||!L.pagereveal) throw new Error('listeners missing');"
            + "const err=()=>Promise.reject(new Error('InvalidStateError: ViewTransition opt-in disabled'));"
            + "const t=()=>({ready:err(),finished:err(),updateCallbackDone:err()});"
            + "for (const type of ['pageswap','pagereveal']) { L[type].forEach(f=>{f({viewTransition:t()}); f({viewTransition:null}); f({}); f({viewTransition:{}});}); }"
            + "setTimeout(()=>console.log(bad),50);";
        var psi = new ProcessStartInfo(NodeRuntime.Require())
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        psi.ArgumentList.Add("-e");
        psi.ArgumentList.Add(code);
        psi.ArgumentList.Add(script);
        using var p = Process.Start(psi)!;
        var output = p.StandardOutput.ReadToEnd().Trim();
        var err = p.StandardError.ReadToEnd();
        Assert.True(p.WaitForExit(30_000));
        Assert.True(p.ExitCode == 0, err);
        Assert.Equal("0", output);
    }

    [NodeFact]
    public void Only_an_aborted_transition_rejection_nobody_can_reach_is_marked_handled()
    {
        // Chromium can drop the inbound transition at reveal with no viewTransition on pagereveal; its rejection then reaches
        // unhandledrejection, where early.js cancels it. Any other rejection, even another InvalidStateError, is left to report.
        var script = Path.Combine(SiteCssTests.RepoRoot(), "Kingshot-Utils", "wwwroot", "js", "early.js");
        var code =
            "const L={}; globalThis.document={documentElement:{classList:{add(){}}}}; globalThis.addEventListener=(t,f)=>{(L[t]??=[]).push(f);};"
            + "(0,eval)(require('fs').readFileSync(process.argv[1],'utf8'));"
            + "if(!L.unhandledrejection) throw new Error('listener missing');"
            + "const cancelled=(reason)=>{let c=false; const e={reason,preventDefault(){c=true;}}; L.unhandledrejection.forEach(f=>f(e)); return c;};"
            + "console.log(JSON.stringify(["
            + "cancelled(new DOMException('Transition was aborted because of invalid state. ViewTransition opt-in disabled','InvalidStateError')),"
            + "cancelled(new DOMException('The object is in an invalid state.','InvalidStateError')),"
            + "cancelled(new DOMException('Transition was aborted because of invalid state.','AbortError')),"
            + "cancelled(new Error('Transition was aborted because of invalid state.')),"
            + "cancelled({name:'InvalidStateError',message:'Transition was aborted'}),"
            + "cancelled(undefined)]));";
        var psi = new ProcessStartInfo(NodeRuntime.Require())
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        psi.ArgumentList.Add("-e");
        psi.ArgumentList.Add(code);
        psi.ArgumentList.Add(script);
        using var p = Process.Start(psi)!;
        var output = p.StandardOutput.ReadToEnd().Trim();
        var err = p.StandardError.ReadToEnd();
        Assert.True(p.WaitForExit(30_000));
        Assert.True(p.ExitCode == 0, err);
        Assert.Equal("[true,false,false,false,false,false]", output);
    }

    [NodeFact]
    public void The_script_names_rows_like_VtNames()
    {
        string[][] keys =
        [
            ["player", "7"],
            ["Alliance", "A b\u00e9"],
            ["kingdom", "12"],
            ["player", "x\"y"],
            ["player", "العرب"],
            ["player", "\U0001F600"],
            ["player", ""],
            ["player", " \t x y \t "],
        ];
        var script = Path.Combine(SiteCssTests.RepoRoot(), "Kingshot-Utils", "wwwroot", "js", "k", "transitions.js");
        var code =
            "import(`data:text/javascript;base64,${Buffer.from(require('fs').readFileSync(process.argv[1],'utf8')).toString('base64')}`)"
            + ".then(m=>console.log(JSON.stringify(JSON.parse(process.argv[2]).map(k=>m.heroName(k[0]+'-'+k[1])))))";
        var psi = new ProcessStartInfo(NodeRuntime.Require())
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        psi.ArgumentList.Add("-e");
        psi.ArgumentList.Add(code);
        psi.ArgumentList.Add(script);
        psi.ArgumentList.Add(JsonSerializer.Serialize(keys));
        using var p = Process.Start(psi)!;
        var output = p.StandardOutput.ReadToEnd();
        var err = p.StandardError.ReadToEnd();
        Assert.True(p.WaitForExit(30_000));
        Assert.True(p.ExitCode == 0, err);
        Assert.Equal(keys.Select(k => VtNames.Hero(k[0], k[1])), JsonSerializer.Deserialize<string[]>(output));
    }

    [Fact]
    public async Task The_shell_loads_the_script_as_a_module_without_inline_script()
    {
        using var f = new SiteFactory().ConfigureTestServices(s => s.AddShellProbes());
        var owner = await AdminSession.SignedInAsync(f);
        var res = await owner.GetAsync("/__test/k/app-shell");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var html = await res.Content.ReadAsStringAsync();
        Assert.Matches(@"<script type=""module"" src=""/js/k/transitions\.js\?v=", html);
    }
}
