using System.Diagnostics;

namespace Kingshot_Utils.Tests.Js;

/// <summary>The web push handlers of the service worker (S6-4) run in a stub worker scope. No database needed.</summary>
public class PushServiceWorkerScriptTests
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
    public void A_push_shows_the_notification_with_tag_language_and_direction() => Run("push");

    [NodeFact]
    public void A_push_without_a_payload_shows_the_generic_text() => Run("empty");

    [NodeFact]
    public void An_address_that_is_not_site_relative_opens_the_home_page() => Run("unsafe");

    [NodeFact]
    public void A_click_focuses_an_open_window_or_opens_the_page() => Run("click");

    [NodeFact]
    public void A_changed_subscription_is_renewed_with_the_old_endpoint_and_no_cookies() => Run("change");

    [NodeFact]
    public void The_card_turns_back_to_ask_when_the_server_refuses_the_per_visit_subscribe() => RunPage("refused-400");

    [NodeFact]
    public void The_card_stays_on_when_the_per_visit_budget_is_used_up() => RunPage("refused-429");

    [NodeFact]
    public void The_card_stays_on_when_the_server_accepts_the_per_visit_subscribe() => RunPage("refused-ok");

    [NodeFact]
    public void Signing_out_sends_the_browsers_push_endpoint_with_the_form() => RunPage("signout-with");

    [NodeFact]
    public void A_double_click_on_sign_out_still_sends_the_endpoint_once() => RunPage("signout-twice");

    [NodeFact]
    public void Signing_out_without_a_subscription_just_submits() => RunPage("signout-none");

    private static void RunPage(string mode)
    {
        var node = NodeRuntime.Require();
        var psi = new ProcessStartInfo(node) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        psi.ArgumentList.Add(Path.Combine(RepoRoot(), "Kingshot-Utils.Tests", "Js", "push-page-harness.js"));
        psi.ArgumentList.Add(Path.Combine(RepoRoot(), "Kingshot-Utils", "wwwroot", "js", "k"));
        psi.ArgumentList.Add(mode);
        using var p = Process.Start(psi)!;
        var output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
        Assert.True(p.WaitForExit(30_000));
        Assert.True(p.ExitCode == 0, output);
    }

    private static void Run(string mode)
    {
        var node = NodeRuntime.Require();
        var psi = new ProcessStartInfo(node) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        psi.ArgumentList.Add(Path.Combine(RepoRoot(), "Kingshot-Utils.Tests", "Js", "push-sw-harness.js"));
        psi.ArgumentList.Add(Path.Combine(RepoRoot(), "Kingshot-Utils", "wwwroot", "js", "k", "sw-push.js"));
        psi.ArgumentList.Add(mode);
        using var p = Process.Start(psi)!;
        var output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
        Assert.True(p.WaitForExit(30_000));
        Assert.True(p.ExitCode == 0, output);
    }
}
