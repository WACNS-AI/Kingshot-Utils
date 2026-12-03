using System.Diagnostics;

namespace Kingshot_Utils.Tests.Js;

/// <summary>
/// site.js reloads a pending page after its Retry-After, but stops after 12 automatic reloads per URL (counted in
/// sessionStorage) and resets the count once that URL renders without the pending meta.
/// </summary>
public class SiteJsReloadCapTests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Kingshot-Utils.slnx")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }

    private static string SiteJs => Path.Combine(RepoRoot(), "Kingshot-Utils", "wwwroot", "js", "site.js");

    [Fact]
    public void Site_js_caps_automatic_reloads_with_guarded_session_storage()
    {
        var js = File.ReadAllText(SiteJs);
        Assert.Contains("var MAX_AUTO_RELOADS = 12;", js);
        Assert.Contains("reloads < MAX_AUTO_RELOADS", js);
        Assert.Contains("window.sessionStorage.removeItem(reloadKey)", js);
        // Every storage access sits in a try block (storage can be blocked or throw).
        var accesses = js.Split("window.sessionStorage.").Length - 1;
        Assert.Equal(4, accesses);
        Assert.True(js.Split("try {").Length - 1 >= accesses);
    }

    /// <summary>Behavioural check in Node when it is installed: 12 reloads, then none; a ready page resets the count.</summary>
    [Fact]
    public void Site_js_stops_after_12_reloads_in_a_stub_dom()
    {
        var node = FindNode();
        if (node is null)
            return; // Node is optional on build machines; the static test above still guards the cap.

        var harness = Path.Combine(RepoRoot(), "Kingshot-Utils.Tests", "Js", "reload-cap-harness.js");
        var psi = new ProcessStartInfo(node)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        psi.ArgumentList.Add(harness);
        psi.ArgumentList.Add(SiteJs);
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
    [Fact]
    public void Site_js_shows_stalled_message_after_cap()
    {
        var node = FindNode();
        if (node is null)
            return; // Node is optional on build machines.

        var harness = Path.Combine(RepoRoot(), "Kingshot-Utils.Tests", "Js", "reload-cap-harness.js");
        var psi = new ProcessStartInfo(node)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        psi.ArgumentList.Add(harness);
        psi.ArgumentList.Add(SiteJs);
        using var p = Process.Start(psi)!;
        var output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
        Assert.True(p.WaitForExit(30_000));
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
    [Fact]
    public void Site_js_refreshes_data_in_place_in_a_stub_dom()
    {
        var node = FindNode();
        if (node is null)
            return; // Node is optional on build machines.

        var harness = Path.Combine(RepoRoot(), "Kingshot-Utils.Tests", "Js", "refresh-in-place-harness.js");
        var psi = new ProcessStartInfo(node)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        psi.ArgumentList.Add(harness);
        psi.ArgumentList.Add(SiteJs);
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
    [Fact]
    public void Site_js_fetching_poller_in_a_stub_dom()
    {
        var node = FindNode();
        if (node is null)
            return; // Node is optional on build machines.

        var harness = Path.Combine(RepoRoot(), "Kingshot-Utils.Tests", "Js", "poller-harness.js");
        var psi = new ProcessStartInfo(node)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        psi.ArgumentList.Add(harness);
        psi.ArgumentList.Add(SiteJs);
        using var p = Process.Start(psi)!;
        var output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
        Assert.True(p.WaitForExit(30_000));
        Assert.True(p.ExitCode == 0, output);
    }

    /// <summary>
    /// The language select submits on a pointer or native-picker change, but not while a keyboard user arrows through
    /// the options (WCAG 3.2.2): that shows the Change button instead, and Enter on the select submits.
    /// </summary>
    [Fact]
    public void Site_js_language_switch_waits_for_keyboard_users_in_a_stub_dom()
    {
        var node = FindNode();
        if (node is null)
            return; // Node is optional on build machines.

        var harness = Path.Combine(RepoRoot(), "Kingshot-Utils.Tests", "Js", "language-switch-harness.js");
        var psi = new ProcessStartInfo(node)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        psi.ArgumentList.Add(harness);
        psi.ArgumentList.Add(SiteJs);
        using var p = Process.Start(psi)!;
        var output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
        Assert.True(p.WaitForExit(30_000));
        Assert.True(p.ExitCode == 0, output);
    }

    /// <summary>
    /// A [data-copy] button copies its value with the clipboard API, falls back to a textarea and execCommand, and
    /// announces the result in #copy-status either way.
    /// </summary>
    [Fact]
    public void Site_js_copies_values_in_a_stub_dom()
    {
        var node = FindNode();
        if (node is null)
            return; // Node is optional on build machines.

        var harness = Path.Combine(RepoRoot(), "Kingshot-Utils.Tests", "Js", "copy-harness.js");
        var psi = new ProcessStartInfo(node)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        psi.ArgumentList.Add(harness);
        psi.ArgumentList.Add(SiteJs);
        using var p = Process.Start(psi)!;
        var output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
        Assert.True(p.WaitForExit(30_000));
        Assert.True(p.ExitCode == 0, output);
    }

    /// <summary>A countdown added after load (an in-place refresh swaps content in) is still ticked by the one interval.</summary>
    [Fact]
    public void Site_js_ticks_countdowns_added_after_load()
    {
        var node = FindNode();
        if (node is null)
            return; // Node is optional on build machines.

        var harness = Path.Combine(RepoRoot(), "Kingshot-Utils.Tests", "Js", "countdown-harness.js");
        var psi = new ProcessStartInfo(node)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        psi.ArgumentList.Add(harness);
        psi.ArgumentList.Add(SiteJs);
        using var p = Process.Start(psi)!;
        var output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
        Assert.True(p.WaitForExit(30_000));
        Assert.True(p.ExitCode == 0, output);
    }

    private static string? FindNode()
    {
        var names = OperatingSystem.IsWindows() ? new[] { "node.exe" } : new[] { "node" };
        foreach (
            var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
        )
        {
            foreach (var n in names)
            {
                var full = Path.Combine(dir.Trim(), n);
                if (File.Exists(full))
                    return full;
            }
        }

        return null;
    }
}
