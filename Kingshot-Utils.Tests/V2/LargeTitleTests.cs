using System.Net;
using System.Text.RegularExpressions;
using Kingshot_Utils.Components;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.V2;

/// <summary>Test-only controller: renders the v2 page header with a fixed model so the real Razor output can be read.</summary>
public sealed class LargeTitleProbeController : Controller
{
    [HttpGet("/__test/k/page-header")]
    public IActionResult Header() => PartialView("K/_PageHeader", new KPageHeaderVm("Kingdom 12 overview", "A lead", "Updated 5 min ago"));
}

public class LargeTitleTests
{
    private static async Task<string> RenderAsync()
    {
        using var f = new SiteFactory().ConfigureTestServices(s =>
            s.AddControllersWithViews().AddApplicationPart(typeof(LargeTitleProbeController).Assembly)
        );
        var res = await new UserSession(f).GetAsync("/__test/k/page-header");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return WebUtility.HtmlDecode(await res.Content.ReadAsStringAsync());
    }

    private static string Css()
    {
        var path = Path.Combine(Features.SiteCssTests.RepoRoot(), "Kingshot-Utils", "wwwroot", "css", "v2", "app", "53-large-title.css");
        return Regex.Replace(File.ReadAllText(path).Replace("\r\n", "\n"), @"/\*.*?\*/", "", RegexOptions.Singleline);
    }

    // The text of the braces opened at the first "{" at or after the given index.
    private static string BlockFrom(string css, int at)
    {
        var open = css.IndexOf('{', at);
        var depth = 0;
        for (var i = open; i < css.Length; i++)
        {
            if (css[i] == '{') depth++;
            else if (css[i] == '}' && --depth == 0) return css[(open + 1)..i];
        }
        throw new InvalidOperationException("unbalanced braces");
    }

    [Fact]
    public async Task Exactly_one_h1()
    {
        var html = await RenderAsync();
        Assert.Single(Regex.Matches(html, "<h1[ >]"));
        Assert.Matches(@"<h1 class=""k-page-title""[^>]*>Kingdom 12 overview</h1>", html);
    }

    [Fact]
    public async Task Compact_copy_is_aria_hidden()
    {
        var html = await RenderAsync();
        var bar = Regex.Match(html, @"<div class=""k-title-bar""([^>]*)>(.*?)</div>", RegexOptions.Singleline);
        Assert.True(bar.Success, "no compact bar");
        Assert.Contains("aria-hidden=\"true\"", bar.Groups[1].Value);
        Assert.Contains("Kingdom 12 overview", bar.Groups[2].Value);
        Assert.DoesNotContain("<h1", bar.Groups[2].Value);
        Assert.DoesNotContain("<a ", bar.Groups[2].Value); // decorative: nothing focusable in it
    }

    [Fact]
    public void Has_supports_rule_and_fallback()
    {
        var css = Css();
        var supports = css.IndexOf("@supports (animation-timeline: scroll())", StringComparison.Ordinal);
        Assert.True(supports >= 0, "the tuck is gated on scroll-driven animation support");
        var gated = BlockFrom(css, supports);
        Assert.Contains("animation-timeline: scroll(", gated);
        Assert.Contains("animation-range", gated);

        // The ungated part is the fallback: no animation and no pill; the title scrolls away and the shell's top bar stays.
        var fallback = css.Remove(supports, css.IndexOf('{', supports) - supports + gated.Length + 2);
        Assert.DoesNotContain("animation-timeline", fallback);
        Assert.Matches(@"\.k-title-bar\s*\{[^}]*display\s*:\s*none", fallback);
        Assert.DoesNotMatch(@"\.k-page-header--tuck\s*\{[^}]*padding", fallback);
        // The pill only appears inside the gated block.
        Assert.Matches(@"\.k-title-bar\s*\{[^}]*display\s*:\s*flex", gated);
        // The compact bar copy truncates rather than wrapping or overflowing.
        Assert.Matches(@"\.k-title-bar-text\s*\{[^}]*text-overflow\s*:\s*ellipsis", fallback);
    }

    [Fact]
    public void Pill_offset_follows_a_topbar_of_guaranteed_height()
    {
        var css = Css();
        Assert.Matches(@"\.k-topbar\s*\{[^}]*block-size\s*:\s*var\(--k-topbar-h\)", css);
        Assert.Matches(@"inset-block-start\s*:\s*calc\(var\(--k-topbar-h\)", css);
    }

    [Fact]
    public void Pill_is_hidden_unless_the_scroll_animation_reveals_it()
    {
        var css = Css();
        var supports = css.IndexOf("@supports (animation-timeline: scroll())", StringComparison.Ordinal);
        var gated = BlockFrom(css, supports);
        // The pill's own style is opacity 0; if the scroll timeline is inactive (viewport grown for a full-page shot) it must stay hidden.
        Assert.Matches(@"\.k-title-bar\s*\{[^}]*opacity\s*:\s*0\s*;[^}]*animation-timeline", gated);
        // The keyframes only reveal it (a "from" with opacity 0 would show the pill whenever the animation does not run).
        var keyframes = BlockFrom(css, css.IndexOf("@keyframes k-title-tuck-in", StringComparison.Ordinal));
        Assert.Matches(@"to\s*\{[^}]*opacity\s*:\s*1", keyframes);
        Assert.DoesNotContain("from", keyframes);
        // Hidden or shown, the pill is decorative and holds nothing focusable, so it never catches taps meant for what is under it.
        Assert.Matches(@"\.k-title-bar\s*\{[^}]*pointer-events\s*:\s*none", css);
        Assert.DoesNotContain("pointer-events: auto", css);
    }

    [Fact]
    public void Reduced_motion_disables_tuck()
    {
        var css = Css();
        var supports = css.IndexOf("@supports (animation-timeline: scroll())", StringComparison.Ordinal);
        var gated = BlockFrom(css, supports);
        // The animations only run for people who have not asked for reduced motion; everyone else keeps the bar always shown.
        var media = gated.IndexOf("@media (prefers-reduced-motion: no-preference)", StringComparison.Ordinal);
        Assert.True(media >= 0, "the animations sit inside a no-preference query");
        var inner = BlockFrom(gated, media);
        Assert.Contains("animation-timeline", inner);
        Assert.DoesNotContain("animation-timeline", gated.Remove(media, gated.IndexOf('{', media) - media + inner.Length + 2));
    }
}
