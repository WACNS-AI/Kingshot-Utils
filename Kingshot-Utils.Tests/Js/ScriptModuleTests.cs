using System.Diagnostics;

namespace Kingshot_Utils.Tests.Js;

/// <summary>
/// core.js reloads a pending page after its Retry-After, but stops after 12 automatic reloads per URL (counted in
/// sessionStorage) and resets the count once that URL renders without the pending meta.
/// </summary>
public class ScriptModuleTests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Kingshot-Utils.slnx")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }

    /// <summary>The scripts folder; each harness bundles the modules a page with its feature loads.</summary>
    private static string JsRoot => Path.Combine(RepoRoot(), "Kingshot-Utils", "wwwroot", "js");

    /// <summary>core.js with the helper it imports for the retry-after reload (the notice that shows the stalled text).</summary>
    private static string ReloadScripts =>
        File.ReadAllText(Path.Combine(JsRoot, "k", "core.js")) + File.ReadAllText(Path.Combine(JsRoot, "shared", "pending.js"));

    [Fact]
    public void Scripts_caps_automatic_reloads_with_guarded_session_storage()
    {
        var js = ReloadScripts;
        Assert.Contains("const MAX_AUTO_RELOADS = 12;", js);
        Assert.Contains("reloads < MAX_AUTO_RELOADS", js);
        Assert.Contains("window.sessionStorage.removeItem(reloadKey)", js);
        // Every storage access sits in a try block (storage can be blocked or throw).
        var accesses = js.Split("window.sessionStorage.").Length - 1;
        Assert.Equal(4, accesses);
        Assert.True(js.Split("try {").Length - 1 >= accesses);
    }

    /// <summary>Behavioural check in Node: 12 reloads, then none; a ready page resets the count.</summary>
    [NodeFact]
    public void Scripts_stops_after_12_reloads_in_a_stub_dom()
    {
        var node = NodeRuntime.Require();

        var harness = Path.Combine(RepoRoot(), "Kingshot-Utils.Tests", "Js", "reload-cap-harness.js");
        var psi = new ProcessStartInfo(node)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        psi.ArgumentList.Add(harness);
        psi.ArgumentList.Add(JsRoot);
        using var p = Process.Start(psi)!;
        var output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
        Assert.True(p.WaitForExit(30_000));
        Assert.True(p.ExitCode == 0, output);
        Assert.Contains("\"reloadsBeforeStop\":12", output);
    }

    /// <summary>
    /// After the cap the Pending notice stops promising a refresh: it shows its stalled text and a Reload button, and
    /// the button clears the count for the URL and reloads. Pages under the cap keep the usual sentence.
    /// </summary>
    [NodeFact]
    public void Scripts_shows_stalled_message_after_cap()
    {
        var node = NodeRuntime.Require();

        var harness = Path.Combine(RepoRoot(), "Kingshot-Utils.Tests", "Js", "reload-cap-harness.js");
        var psi = new ProcessStartInfo(node)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        psi.ArgumentList.Add(harness);
        psi.ArgumentList.Add(JsRoot);
        using var p = Process.Start(psi)!;
        var output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
        Assert.True(p.WaitForExit(30_000));
        Assert.True(p.ExitCode == 0, output);
        Assert.Contains("\"stalledTextShown\":true", output);
        Assert.Contains("\"reloadButtonVisible\":true", output);
        Assert.Contains("\"countAfterClick\":null", output);
        Assert.Contains("\"reloadedAfterClick\":true", output);
        Assert.Contains("\"earlyTextUnchanged\":true", output);
    }

    /// <summary>
    /// The refresh button updates the page in place: the POST runs in the background, &lt;main&gt; is swapped with the
    /// answer's, a page that asks to retry is navigated to instead, and a failed request falls back to the plain post.
    /// </summary>
    [NodeFact]
    public void Scripts_refreshes_data_in_place_in_a_stub_dom()
    {
        var node = NodeRuntime.Require();

        var harness = Path.Combine(RepoRoot(), "Kingshot-Utils.Tests", "Js", "refresh-in-place-harness.js");
        var psi = new ProcessStartInfo(node)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        psi.ArgumentList.Add(harness);
        psi.ArgumentList.Add(JsRoot);
        using var p = Process.Start(psi)!;
        var output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
        Assert.True(p.WaitForExit(30_000));
        Assert.True(p.ExitCode == 0, output);
    }

    /// <summary>
    /// The fetching poller in a stub DOM: a ready notice swaps the page in; a Refresh press that is still updating loads the page
    /// without its refreshed flag and cleans the address bar; three failed page fetches give up and show the button; a notice that
    /// is not found keeps its final text and stops polling.
    /// </summary>
    [NodeFact]
    public void Scripts_fetching_poller_in_a_stub_dom()
    {
        var node = NodeRuntime.Require();

        var harness = Path.Combine(RepoRoot(), "Kingshot-Utils.Tests", "Js", "poller-harness.js");
        var psi = new ProcessStartInfo(node)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        psi.ArgumentList.Add(harness);
        psi.ArgumentList.Add(JsRoot);
        using var p = Process.Start(psi)!;
        var output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
        Assert.True(p.WaitForExit(30_000));
        Assert.True(p.ExitCode == 0, output);
    }

    /// <summary>
    /// The language select submits on a pointer or native-picker change, but not while a keyboard user arrows through
    /// the options (WCAG 3.2.2): that shows the Change button instead, and Enter on the select submits.
    /// </summary>
    [NodeFact]
    public void Scripts_language_switch_waits_for_keyboard_users_in_a_stub_dom()
    {
        var node = NodeRuntime.Require();

        var harness = Path.Combine(RepoRoot(), "Kingshot-Utils.Tests", "Js", "language-switch-harness.js");
        var psi = new ProcessStartInfo(node)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        psi.ArgumentList.Add(harness);
        psi.ArgumentList.Add(JsRoot);
        using var p = Process.Start(psi)!;
        var output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
        Assert.True(p.WaitForExit(30_000));
        Assert.True(p.ExitCode == 0, output);
    }

    /// <summary>
    /// A [data-copy] button copies its value with the clipboard API, falls back to a textarea and execCommand, and
    /// announces the result in #copy-status either way.
    /// </summary>
    [NodeFact]
    public void Scripts_copies_values_in_a_stub_dom()
    {
        var node = NodeRuntime.Require();

        var harness = Path.Combine(RepoRoot(), "Kingshot-Utils.Tests", "Js", "copy-harness.js");
        var psi = new ProcessStartInfo(node)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        psi.ArgumentList.Add(harness);
        psi.ArgumentList.Add(JsRoot);
        using var p = Process.Start(psi)!;
        var output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
        Assert.True(p.WaitForExit(30_000));
        Assert.True(p.ExitCode == 0, output);
    }

    /// <summary>A countdown added after load (an in-place refresh swaps content in) is still ticked by the one interval.</summary>
    [NodeFact]
    public void Scripts_ticks_countdowns_added_after_load()
    {
        var node = NodeRuntime.Require();

        var harness = Path.Combine(RepoRoot(), "Kingshot-Utils.Tests", "Js", "countdown-harness.js");
        var psi = new ProcessStartInfo(node)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        psi.ArgumentList.Add(harness);
        psi.ArgumentList.Add(JsRoot);
        using var p = Process.Start(psi)!;
        var output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
        Assert.True(p.WaitForExit(30_000));
        Assert.True(p.ExitCode == 0, output);
    }

    /// <summary>
    /// A tab opened before a deploy swaps in a page that names the same modules with a newer ?v=: no second copy of a module the page
    /// already runs (core.js never), one tag for a module it lacks, and a sort module loaded twice wires a header once.
    /// </summary>
    [NodeFact]
    public void A_swap_never_loads_a_module_twice_and_sorting_wires_a_header_once()
    {
        var node = NodeRuntime.Require();

        var harness = Path.Combine(RepoRoot(), "Kingshot-Utils.Tests", "Js", "swap-dedupe-harness.js");
        var psi = new ProcessStartInfo(node)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        psi.ArgumentList.Add(harness);
        psi.ArgumentList.Add(JsRoot);
        using var p = Process.Start(psi)!;
        var output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
        Assert.True(p.WaitForExit(30_000));
        Assert.True(p.ExitCode == 0, output);
    }

    private void RunHarness(string name)
    {
        var node = NodeRuntime.Require();
        var psi = new ProcessStartInfo(node) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        psi.ArgumentList.Add(Path.Combine(RepoRoot(), "Kingshot-Utils.Tests", "Js", name));
        psi.ArgumentList.Add(JsRoot);
        using var p = Process.Start(psi)!;
        var output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
        Assert.True(p.WaitForExit(30_000));
        Assert.True(p.ExitCode == 0, output);
    }

    /// <summary>The paused-updates strip sits outside #main, so a swap must replace, add or remove it to match the fetched page.</summary>
    [NodeFact]
    public void A_swap_keeps_the_source_status_strip_in_step_with_the_fetched_page() => RunHarness("swap-strip-harness.js");

    /// <summary>A vote is shown as saved only for the 204 the server sends for a stored vote, never for a 200 gate page.</summary>
    [NodeFact]
    public void A_feedback_vote_counts_only_on_the_204_the_server_sends() => RunHarness("feedback-vote-harness.js");
}
