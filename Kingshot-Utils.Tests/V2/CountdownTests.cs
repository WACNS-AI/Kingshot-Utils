using System.Net;
using System.Text.RegularExpressions;
using Kingshot_Utils.Components;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.V2;

/// <summary>Test-only controller: renders the countdown and the phase bar with fixed models.</summary>
public sealed class CountdownProbeController : Controller
{
    // The test clock is 2026-12-05 12:00 UTC; this is 2 days, 4 hours, 31 minutes and 9 seconds later.
    private static readonly DateTime Target = new(2026, 12, 7, 16, 31, 9, DateTimeKind.Utc);

    [HttpGet("/__test/k/countdown")]
    public IActionResult Countdown() => PartialView("K/_Countdown", new KCountdownVm(Target, false, "Ends in"));

    [HttpGet("/__test/k/countdown-seconds")]
    public IActionResult CountdownSeconds() => PartialView("K/_Countdown", new KCountdownVm(Target, true, "Ends in"));

    [HttpGet("/__test/k/countdown-past")]
    public IActionResult CountdownPast() =>
        PartialView("K/_Countdown", new KCountdownVm(new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc), true, "Ended"));

    // Reset every day at 00:00 UTC, first on 2026-12-01: with the clock at 2026-12-05 12:00 the next one is 12 hours away.
    [HttpGet("/__test/k/countdown-repeat")]
    public IActionResult CountdownRepeat() =>
        PartialView("K/_Countdown", new KCountdownVm(new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc), false, "Resets in", 86400));

    [HttpGet("/__test/k/countdown-quiet")]
    public IActionResult CountdownQuiet() => PartialView("K/_Countdown", new KCountdownVm(Target, true, "Reset in", Announce: false));

    [HttpGet("/__test/k/countdown-noreload")]
    public IActionResult CountdownNoReload() => PartialView("K/_Countdown", new KCountdownVm(Target, false, "Ends in", null, false));

    [HttpGet("/__test/k/phases")]
    public IActionResult Phases() =>
        PartialView(
            "K/_PhaseBar",
            new KPhaseBarVm([new KPhaseStep("Prep", "done"), new KPhaseStep("Battle", "now"), new KPhaseStep("Rewards", "next"), new KPhaseStep("Odd", "bogus")])
        );
}

public class CountdownTests
{
    private static SiteFactory NewFactory() =>
        new SiteFactory().ConfigureTestServices(s =>
        {
            s.AddControllersWithViews().AddApplicationPart(typeof(CountdownProbeController).Assembly);
            s.AddSingleton<TimeProvider>(new FakeTimeProvider(new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero)));
        });

    private static async Task<string> RenderAsync(string path, string? culture = null)
    {
        using var f = NewFactory();
        var session = new UserSession(f);
        if (culture is not null)
            session.SetCookie(".AspNetCore.Culture", $"c={culture}|uic={culture}");
        var res = await session.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return WebUtility.HtmlDecode(await res.Content.ReadAsStringAsync());
    }

    private static string Tile(string html, string unit) =>
        Regex.Match(html, $@"data-k-cd-val=""{unit}"">([^<]*)</b>").Groups[1].Value;

    [Fact]
    public async Task Server_renders_the_right_value_for_a_fixed_clock()
    {
        var html = await RenderAsync("/__test/k/countdown");
        Assert.Matches(@"<time class=""k-cd""[^>]*datetime=""2026-12-07T16:31:09Z""", html);
        Assert.Equal("02", Tile(html, "d"));
        Assert.Equal("04", Tile(html, "h"));
        Assert.Equal("31", Tile(html, "m"));
        Assert.DoesNotContain("data-k-cd-val=\"s\"", html);

        var withSeconds = await RenderAsync("/__test/k/countdown-seconds");
        Assert.Equal("09", Tile(withSeconds, "s"));
        Assert.Equal("31", Tile(withSeconds, "m"));

        // A target in the past reads zero rather than a negative number.
        var past = await RenderAsync("/__test/k/countdown-past");
        Assert.All(new[] { "d", "h", "m", "s" }, u => Assert.Equal("00", Tile(past, u)));
    }

    [Fact]
    public async Task Server_clock_and_zero_behaviour_are_written_for_the_script()
    {
        // The server's own now rides on the element, so the script never trusts the device clock.
        var once = await RenderAsync("/__test/k/countdown");
        Assert.Contains("data-now=\"2026-12-05T12:00:00.000Z\"", once);
        Assert.DoesNotContain("data-repeat", once);
        Assert.DoesNotContain("data-reload", once);

        // A repeating countdown counts to the next period (the period comes from the caller) and says so.
        var repeat = await RenderAsync("/__test/k/countdown-repeat");
        Assert.Contains("data-repeat=\"86400\"", repeat);
        Assert.Contains("datetime=\"2026-12-06T00:00:00Z\"", repeat);
        Assert.Equal("00", Tile(repeat, "d"));
        Assert.Equal("12", Tile(repeat, "h"));

        Assert.Contains("data-reload=\"0\"", await RenderAsync("/__test/k/countdown-noreload"));
    }

    [Fact]
    public async Task Tiles_readable_without_js()
    {
        var html = await RenderAsync("/__test/k/countdown");
        // Each tile is plain text with its unit name beside it, inside the time element; nothing needs the script to show.
        Assert.Matches(@"<b class=""k-cd__val k-num"" data-k-cd-val=""d"">02</b>\s*<small class=""k-cd__unit"" data-k-cd-unit>Days</small>", html);
        Assert.Matches(@"data-k-cd-val=""h"">04</b>\s*<small class=""k-cd__unit"" data-k-cd-unit>Hours</small>", html);
        Assert.Matches(@"data-k-cd-val=""m"">31</b>\s*<small class=""k-cd__unit"" data-k-cd-unit>Minutes</small>", html);
        Assert.DoesNotContain("hidden", Regex.Replace(html, "aria-hidden", ""));
        // The page that renders it asks for the script (the layout writes the tag; the partial names the module).
        Assert.Equal("k/countdown", Kingshot_Utils.Features.PageModules.KCountdown);
    }

    [Fact]
    public async Task Ticking_digits_are_not_announced()
    {
        var html = await RenderAsync("/__test/k/countdown-seconds");
        Assert.Matches(@"<time [^>]*aria-live=""off""", html);
        Assert.Matches(@"<span class=""k-cd__tiles"" aria-hidden=""true"">", html);
        // One polite line instead, naming the thing and the units but never the seconds.
        var line = Regex.Match(html, @"<span class=""k-sr"" role=""status"" aria-live=""polite""[^>]*data-k-cd-sr>([^<]*)</span>");
        Assert.True(line.Success, html);
        Assert.Equal("Ends in: Days 2, Hours 4, Minutes 31", line.Groups[1].Value);
    }

    [Fact]
    public async Task A_quiet_countdown_keeps_its_line_but_is_no_live_region()
    {
        var html = await RenderAsync("/__test/k/countdown-quiet");
        Assert.Matches(@"<span class=""k-sr"" dir=""auto"" data-k-cd-sr>Reset in: Days 2, Hours 4, Minutes 31</span>", html);
        Assert.DoesNotContain("role=\"status\"", html);
        Assert.DoesNotContain("aria-live=\"polite\"", html);
    }

    [Fact]
    public async Task Arabic_keeps_latin_digits_and_the_tiles_do_not_flip()
    {
        var html = await RenderAsync("/__test/k/countdown", "ar");
        Assert.Equal("02", Tile(html, "d"));
        Assert.Matches(@"<time [^>]*dir=""ltr""", html);
        Assert.Matches(@"data-k-cd-unit>[^<\x00-\x7F]+</small>", html);
        Assert.DoesNotMatch(@"[٠-٩]", html);
    }

    [Fact]
    public async Task Phase_bar_marks_current_step()
    {
        var html = await RenderAsync("/__test/k/phases");
        Assert.Matches(@"<ol class=""k-phase"" role=""list"">", html);
        var steps = Regex.Matches(html, @"<li class=""k-phase__step"" data-state=""(\w+)""([^>]*)>");
        Assert.Equal(new[] { "done", "now", "next", "next" }, steps.Select(m => m.Groups[1].Value).ToArray());
        // Only the current one is aria-current="step"; the others say their state in words.
        Assert.Single(Regex.Matches(html, @"aria-current=""step"""));
        Assert.Contains("data-state=\"now\" aria-current=\"step\"", html);
        // Every step, the current one too, says its state in words.
        Assert.Contains("<span class=\"k-sr\">Done</span>", html);
        Assert.Contains("<span class=\"k-sr\">Current</span>", html);
        Assert.Equal(2, Regex.Matches(html, "<span class=\"k-sr\">Upcoming</span>").Count);
        Assert.Matches(@"<span class=""k-phase__label"" dir=""auto"">Battle</span>", html);
    }

    [Fact]
    public void Countdown_css_has_the_roll_and_no_physical_directions()
    {
        var css = File.ReadAllText(Path.Combine(Features.SiteCssTests.RepoRoot(), "Kingshot-Utils", "wwwroot", "css", "v2", "app", "50-countdown.css"));
        Assert.Contains("translateY", css);
        Assert.Contains("@keyframes k-cd-roll", css);
        // Tiles start at a floor (a unit name never breaks mid-word) and grow to share the row; the row breaks only when the floors
        // plus the gaps no longer fit. No size containment: shrink-to-fit wrappers (calendar and sign-up rows) take their width
        // from the tiles, and containment would collapse them.
        Assert.Matches(@"\.k-cd__tile\s*\{[^}]*flex:\s*1 0 3\.75rem;[^}]*min-inline-size:\s*3\.75rem", css);
        Assert.Matches(@"\.k-cd__tiles\s*\{[^}]*flex-wrap:\s*wrap", css);
        Assert.DoesNotContain("container-type", css);
        Assert.DoesNotContain("@container", css);
        Assert.Matches(@"\.k-cd__unit\s*\{[^}]*overflow-wrap:\s*normal;[^}]*white-space:\s*nowrap", css);
        // The roll's fallback timer reads the animation's duration (the --k-dur-base token) instead of its own number.
        var js = File.ReadAllText(Path.Combine(Features.SiteCssTests.RepoRoot(), "Kingshot-Utils", "wwwroot", "js", "k", "countdown.js"));
        Assert.Contains("animationDuration", js);
        Assert.Contains("--k-dur-base", css);
    }
}
