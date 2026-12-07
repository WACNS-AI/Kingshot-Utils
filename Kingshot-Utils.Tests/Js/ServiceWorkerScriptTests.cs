using System.Diagnostics;
using Kingshot_Utils.Features.Pwa;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Tests.Js;

/// <summary>
/// The generated service worker (S6-3) run in a stub worker scope: it keeps only versioned static files and the offline page, and
/// leaves pages, posts, other sites and every personal or admin path to the network. No database needed.
/// </summary>
public class ServiceWorkerScriptTests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Kingshot-Utils.slnx")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }

    private static PwaWorkerConfig Config(int timeout = 0, int max = 30) =>
        new("/offline", ["/offline", "/img/k/mark-on-dark.svg?v=a", "/img/k/icon-192.png?v=b"], timeout, max);

    [NodeFact]
    public void The_worker_keeps_only_static_files_and_the_offline_page() => RunHarness(null);

    [NodeFact]
    public void Install_fails_when_the_offline_page_cannot_be_saved_but_not_for_brand_images() => RunHarness("install");

    [NodeFact]
    public void Excluded_paths_are_never_answered_with_the_offline_page() => RunHarness("never");

    [NodeFact]
    public void An_update_does_not_take_over_open_pages() => RunHarness("takeover");

    [NodeFact]
    public void The_cache_write_is_tied_to_the_fetch_event_with_waitUntil() => RunHarness("waituntil");

    private static void RunHarness(string? mode)
    {
        var node = NodeRuntime.Require();
        var sw = Path.Combine(Path.GetTempPath(), $"ks-sw-{Guid.NewGuid():N}.js");
        File.WriteAllText(sw, PwaWorker.Render(Config()));
        try
        {
            var psi = new ProcessStartInfo(node) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            psi.ArgumentList.Add(Path.Combine(RepoRoot(), "Kingshot-Utils.Tests", "Js", "sw-harness.js"));
            psi.ArgumentList.Add(sw);
            if (mode is not null)
                psi.ArgumentList.Add(mode);
            using var p = Process.Start(psi)!;
            var output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
            Assert.True(p.WaitForExit(30_000));
            Assert.True(p.ExitCode == 0, output);
        }
        finally
        {
            File.Delete(sw);
        }
    }

    [Fact]
    public void Render_is_valid_javascript_with_the_settings_in_it()
    {
        var js = PwaWorker.Render(Config(timeout: 15000, max: 77));
        Assert.Contains("\"networkTimeoutMs\":15000", js);
        Assert.Contains("\"maxStaticEntries\":77", js);
        Assert.Contains("\"offlineUrl\":\"/offline\"", js);
        Assert.DoesNotContain("/*CONFIG*/", js);
        Assert.DoesNotContain("/*EXTENSIONS*/", js);
    }

    [Fact]
    public void Never_cached_paths_cover_admin_account_notifications_and_me()
    {
        foreach (var path in new[] { "/admin", "/account", "/notifications", "/me", "/api", "/sw" })
            Assert.Contains(path, PwaWorker.NeverCached);
        Assert.Contains("\"never\":[", PwaWorker.Render(Config()));
    }

    [Fact]
    public void Cache_version_changes_with_the_settings_and_the_precached_files()
    {
        static string Version(string js) => System.Text.RegularExpressions.Regex.Match(js, "\"cacheVersion\":\"([0-9a-f]+)\"").Groups[1].Value;
        var a = Version(PwaWorker.Render(Config()));
        Assert.Equal(a, Version(PwaWorker.Render(Config()))); // the same input names the same cache
        Assert.NotEqual(a, Version(PwaWorker.Render(Config(max: 31))));
        Assert.NotEqual(a, Version(PwaWorker.Render(Config() with { Precache = ["/offline"] })));
    }

    [Fact]
    public void The_switched_off_worker_removes_itself_and_its_caches()
    {
        Assert.Contains("registration.unregister()", PwaWorker.SelfRemoving);
        Assert.Contains("caches.delete", PwaWorker.SelfRemoving);
        Assert.DoesNotContain("'fetch'", PwaWorker.SelfRemoving); // it answers no requests
        _ = new SiteSettings().PwaEnabled;
    }

    [Fact]
    public void Page_script_registers_the_worker_and_never_shows_a_banner()
    {
        var js = File.ReadAllText(Path.Combine(RepoRoot(), "Kingshot-Utils", "wwwroot", "js", "k", "pwa.js"));
        Assert.Contains("register(\"/sw.js\"", js);
        Assert.Contains("e.preventDefault()", js); // the browser's own install bar is held back
        Assert.Contains("beforeinstallprompt", js);
        Assert.Contains("import(\"./pwa-install.js\")", js); // the install logic is loaded only when the browser offers an install
        Assert.True(new FileInfo(Path.Combine(RepoRoot(), "Kingshot-Utils", "wwwroot", "js", "k", "pwa.js")).Length < 700);
    }
}
