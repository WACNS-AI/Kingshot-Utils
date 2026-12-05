using System.Net;
using System.Text.RegularExpressions;
using Kingshot_Utils.Components;
using Kingshot_Utils.TagHelpers;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Razor.TagHelpers;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.V2;

/// <summary>Test-only controller: renders each v2 content partial with fixed models so the real Razor output can be read.</summary>
public sealed class ContentProbeController : Controller
{
    [HttpGet("/__test/k/stat-up")]
    public IActionResult StatUp() =>
        PartialView("K/_Stat", new KStatVm("Might", "1,204,300", "+12%", 1, [1, 3, 2, 5, 4]));

    [HttpGet("/__test/k/stat-down")]
    public IActionResult StatDown() => PartialView("K/_Stat", new KStatVm("Kills", "88", "-3%", -1, null));

    [HttpGet("/__test/k/stat-plain")]
    public IActionResult StatPlain() => PartialView("K/_Stat", new KStatVm("Rank", "7", null, 0, null));

    [HttpGet("/__test/k/row")]
    public IActionResult Row() =>
        PartialView("K/_Row", new KRowVm("/players/7", new KAvatarVm(null, "مريم", 40), "مريم", "Kingdom 12", "9.1M", "player-7"));

    [HttpGet("/__test/k/row-image")]
    public IActionResult RowImage() =>
        PartialView("K/_Row", new KRowVm("/players/8", new KAvatarVm("/img/a.png", "Ann", 40), "Ann", null, null, null));

    [HttpGet("/__test/k/notice-error")]
    public IActionResult NoticeError() => PartialView("K/_Notice", new KNoticeVm("error", "Could not load", "/retry"));

    [HttpGet("/__test/k/notice-label")]
    public IActionResult NoticeLabel() => PartialView("K/_Notice", new KNoticeVm("warn", "Stale", "/retry", "Retry now"));

    [HttpGet("/__test/k/row-surrogate")]
    public IActionResult RowSurrogate() =>
        PartialView("K/_Row", new KRowVm("/p/1", new KAvatarVm(null, "\uD800x", 40), "x", null, null, null));

    [HttpGet("/__test/k/row-astral")]
    public IActionResult RowAstral() =>
        PartialView("K/_Row", new KRowVm("/p/2", new KAvatarVm(null, "\U0001D4D0b", 40), "x", null, null, null));

    [HttpGet("/__test/k/notice-info")]
    public IActionResult NoticeInfo() => PartialView("K/_Notice", new KNoticeVm("info", "Heads up", null));

    [HttpGet("/__test/k/empty")]
    public IActionResult Empty() => PartialView("K/_Empty", new KEmptyVm("Nothing here", "Add a player first.", "/players/add", "Add player"));

    [HttpGet("/__test/k/empty-bare")]
    public IActionResult EmptyBare() => PartialView("K/_Empty", new KEmptyVm("Nothing here", null, null, null));

    [HttpGet("/__test/k/empty-half")]
    public IActionResult EmptyHalf() => PartialView("K/_Empty", new KEmptyVm("Nothing here", null, "/x", null));

    [HttpGet("/__test/k/skeleton")]
    public IActionResult Skeleton() => PartialView("K/_Skeleton", 4);
}

public class ContentComponentTests
{
    private static SiteFactory NewFactory() =>
        new SiteFactory().ConfigureTestServices(s =>
            s.AddControllersWithViews().AddApplicationPart(typeof(ContentProbeController).Assembly)
        );

    private static async Task<string> RenderAsync(string path)
    {
        using var f = NewFactory();
        var res = await new UserSession(f).GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        // Razor encodes + and similar; read the markup as a browser would.
        return WebUtility.HtmlDecode(await res.Content.ReadAsStringAsync());
    }

    private static string CssDir => Path.Combine(Features.SiteCssTests.RepoRoot(), "Kingshot-Utils", "wwwroot", "css", "v2", "app");

    [Fact]
    public async Task Stat_value_is_text_and_delta_has_a_word_for_screen_readers()
    {
        var up = await RenderAsync("/__test/k/stat-up");
        Assert.Matches(@"<p class=""k-stat__value k-num""><span dir=""ltr"">1,204,300</span></p>", up);
        Assert.Contains("class=\"k-stat\"", up);
        // The arrow is decoration; the word carries the direction.
        Assert.Matches(@"k-stat__delta""[^>]*data-sign=""1""[^>]*>\s*<span class=""k-stat__delta-in"" dir=""ltr"">\s*<span aria-hidden=""true"">[^<]+</span>\s*<span class=""k-stat__sr"">Up</span>\s*\+12%", up);

        var down = await RenderAsync("/__test/k/stat-down");
        Assert.Matches(@"data-sign=""-1""[^>]*>\s*<span class=""k-stat__delta-in"" dir=""ltr"">\s*<span aria-hidden=""true"">[^<]+</span>\s*<span class=""k-stat__sr"">Down</span>\s*-3%", down);
        Assert.DoesNotContain("<svg", down);

        var plain = await RenderAsync("/__test/k/stat-plain");
        Assert.DoesNotContain("k-stat__delta", plain);
        Assert.DoesNotContain("k-spark", plain);
    }

    [Fact]
    public async Task Sparkline_is_hidden_with_text_alternative()
    {
        var html = await RenderAsync("/__test/k/stat-up");
        var svg = Regex.Match(html, @"<svg[^>]*class=""k-spark""[^>]*>.*?</svg>", RegexOptions.Singleline).Value;
        Assert.NotEmpty(svg);
        Assert.Contains("aria-hidden=\"true\"", svg);
        Assert.Contains("focusable=\"false\"", svg);
        Assert.Matches(@"<polyline[^>]*points=""[-\d., ]+""", svg);
        // The same trend in words, for those who cannot see the line.
        Assert.Matches(@"<span class=""k-stat__sr"">[^<]*5[^<]*1[^<]*4[^<]*</span>", html);
    }

    [Fact]
    public async Task Row_is_one_link_with_auto_dir_title()
    {
        var html = await RenderAsync("/__test/k/row");
        Assert.Single(Regex.Matches(html, "<a[ >]"));
        Assert.Matches(@"<a [^>]*class=""k-row""[^>]*href=""/players/7""|<a [^>]*href=""/players/7""[^>]*class=""k-row""", html);
        Assert.Contains("data-vt=\"player-7\"", html);
        Assert.Matches(@"<span class=""k-row__title"" dir=""auto"">مريم</span>", html);
        Assert.Contains("<span class=\"k-row__meta\" dir=\"auto\">Kingdom 12</span>", html);
        Assert.Contains("9.1M", html);
        // No image: an initial stands in, hidden from screen readers (the title already names the player).
        Assert.Matches(@"<span class=""k-avatar k-row__avatar""[^>]*aria-hidden=""true""", html);

        var image = await RenderAsync("/__test/k/row-image");
        Assert.Matches(@"<img class=""k-avatar k-row__avatar""[^>]*src=""/img/a.png""[^>]*alt=""""[^>]*style=""--k-avatar-size:40px""", image);
        Assert.DoesNotContain("data-vt", image);
    }

    [Fact]
    public async Task Row_with_half_a_surrogate_pair_in_the_name_still_renders()
    {
        var html = await RenderAsync("/__test/k/row-surrogate");
        Assert.Matches(@"<span class=""k-avatar k-row__avatar""[^>]*>\?</span>", html);
        // A name that starts with a whole character outside the BMP keeps it whole.
        Assert.Matches(@"<span class=""k-avatar k-row__avatar""[^>]*>" + char.ConvertFromUtf32(0x1D4D0) + "</span>", await RenderAsync("/__test/k/row-astral"));
    }

    [Fact]
    public async Task Stat_blocks_keep_the_reading_edge_in_arabic()
    {
        using var f = NewFactory();
        var session = new UserSession(f);
        session.SetCookie(".AspNetCore.Culture", "c=ar|uic=ar");
        var html = WebUtility.HtmlDecode(await (await session.GetAsync("/__test/k/stat-up")).Content.ReadAsStringAsync());
        // The page is read right to left; the number and the change are LTR islands inside blocks that are not themselves LTR.
        Assert.Matches(@"<p class=""k-stat__value k-num""><span dir=""ltr"">1,204,300</span></p>", html);
        Assert.DoesNotMatch(@"<p [^>]*dir=""ltr""", html);
        Assert.Contains("ارتفاع", html);
        var css = File.ReadAllText(Path.Combine(CssDir, "31-stat.css"));
        Assert.Matches(@"\.k-stat__delta\s*\{[^}]*text-align:\s*start", css);
    }

    [Fact]
    public async Task Notice_link_label_defaults_to_details_and_can_be_named()
    {
        Assert.Contains(">Details</a>", await RenderAsync("/__test/k/notice-error"));
        Assert.Contains(">Retry now</a>", await RenderAsync("/__test/k/notice-label"));
    }

    [Fact]
    public async Task Notice_error_is_an_alert_and_the_rest_are_status()
    {
        var error = await RenderAsync("/__test/k/notice-error");
        Assert.Contains("role=\"alert\"", error);
        Assert.Contains("k-notice--error", error);
        Assert.Contains("href=\"/retry\"", error);

        var info = await RenderAsync("/__test/k/notice-info");
        Assert.Contains("role=\"status\"", info);
        Assert.Contains("k-notice--info", info);
        Assert.DoesNotContain("<a", info);
    }

    [Fact]
    public async Task Empty_state_action_optional()
    {
        var full = await RenderAsync("/__test/k/empty");
        Assert.Contains("Nothing here", full);
        Assert.Contains("Add a player first.", full);
        Assert.Matches(@"<a [^>]*href=""/players/add""[^>]*>\s*Add player\s*</a>", full);

        var bare = await RenderAsync("/__test/k/empty-bare");
        Assert.Contains("class=\"k-empty\"", bare);
        Assert.DoesNotContain("<a", bare);
        Assert.DoesNotContain("k-empty__body", bare);

        // An action needs both its link and its label.
        Assert.DoesNotContain("<a", await RenderAsync("/__test/k/empty-half"));
    }

    [Fact]
    public async Task Skeleton_bars_are_hidden_and_a_status_line_says_loading()
    {
        var html = await RenderAsync("/__test/k/skeleton");
        Assert.Equal(4, Regex.Matches(html, @"class=""k-skel__bar""[^>]*aria-hidden=""true""").Count);
        Assert.Matches(@"role=""status""[^>]*>Loading…<", html);
    }

    [Theory]
    [InlineData("solid", "k-card")]
    [InlineData("glass", "k-card k-card--glass")]
    [InlineData("hero", "k-card k-card--hero")]
    public void Card_tag_helper_writes_a_div_with_the_kind_class(string kind, string classes)
    {
        var helper = new KCardTagHelper { Kind = kind };
        var output = new TagHelperOutput("k-card", [], (_, _) => Task.FromResult<TagHelperContent>(new DefaultTagHelperContent()));
        helper.Process(new TagHelperContext([], new Dictionary<object, object>(), "id"), output);
        Assert.Equal("div", output.TagName);
        Assert.Equal(classes, output.Attributes["class"].Value);
    }

    [Fact]
    public void Card_tag_helper_rejects_an_unknown_kind()
    {
        var helper = new KCardTagHelper { Kind = "neon" };
        var output = new TagHelperOutput("k-card", [], (_, _) => Task.FromResult<TagHelperContent>(new DefaultTagHelperContent()));
        Assert.Throws<InvalidOperationException>((Action)(() => helper.Process(new TagHelperContext([], new Dictionary<object, object>(), "id"), output)));
    }

    [Fact]
    public void Glass_has_a_solid_fallback()
    {
        var css = File.ReadAllText(Path.Combine(CssDir, "30-cards.css"));
        // The glass look is only added where backdrop-filter works; elsewhere the card stays an opaque surface.
        Assert.Matches(@"@supports\s+\(\(backdrop-filter:\s*blur\(1px\)\)\s+or\s+\(-webkit-backdrop-filter:\s*blur\(1px\)\)\)", css);
        var glass = css[css.IndexOf(".k-card--glass", StringComparison.Ordinal)..];
        Assert.Contains("var(--k-surface)", glass[..glass.IndexOf("@supports", StringComparison.Ordinal)]);
        var supported = glass[glass.IndexOf("@supports", StringComparison.Ordinal)..];
        Assert.Contains("var(--k-surface-glass)", supported);
        Assert.Contains("backdrop-filter", supported);
    }

    [Fact]
    public void Forced_colours_keep_the_skeleton_bars_and_the_notice_dot_visible()
    {
        var skel = File.ReadAllText(Path.Combine(CssDir, "35-skeleton.css"));
        Assert.Matches(@"@media \(forced-colors: active\)\s*\{\s*\.k-skel__bar\s*\{[^}]*border:[^;]*CanvasText", skel);
        var notice = File.ReadAllText(Path.Combine(CssDir, "33-notice.css"));
        Assert.Matches(@"@media \(forced-colors: active\)\s*\{\s*\.k-notice__dot\s*\{[^}]*forced-color-adjust:\s*none[^}]*Highlight", notice);
    }

    private static readonly string[] AllThemes = ["night", "day", "ember", "jade", "contrast"];

    private static Dictionary<string, string> ThemeTokens(string css, string id)
    {
        var m = Regex.Match(css, @"\[data-theme=""" + id + @"""\][^{]*\{([^}]*)\}");
        Assert.True(m.Success, "no theme " + id);
        return m.Groups[1].Value.Split(';').Select(d => d.Split(':', 2)).Where(p => p.Length == 2)
            .ToDictionary(p => p[0].Trim(), p => p[1].Trim());
    }

    private static (double R, double G, double B) Rgb(string hex)
    {
        var h = hex.TrimStart('#');
        return (Convert.ToInt32(h[..2], 16), Convert.ToInt32(h[2..4], 16), Convert.ToInt32(h[4..6], 16));
    }

    private static string Over((double R, double G, double B) top, double alpha, (double R, double G, double B) under) =>
        $"#{(int)Math.Round(top.R * alpha + under.R * (1 - alpha)):x2}{(int)Math.Round(top.G * alpha + under.G * (1 - alpha)):x2}{(int)Math.Round(top.B * alpha + under.B * (1 - alpha)):x2}";

    [Fact]
    public void Hero_text_clears_4_5_to_1_over_the_strongest_wash_in_every_theme()
    {
        var cards = File.ReadAllText(Path.Combine(CssDir, "30-cards.css"));
        var stat = File.ReadAllText(Path.Combine(CssDir, "31-stat.css"));
        var app = File.ReadAllText(Path.Combine(CssDir, "..", "..", "app.css"));
        // The strengths of the three washes, read from the CSS itself.
        var washes = Regex.Matches(cards, @"--k-card-wash-\d:\s*color-mix\(in srgb,\s*var\(--k-(aurora-\d)\)\s*(\d+)%").Select(m => (Token: "--k-" + m.Groups[1].Value, Alpha: int.Parse(m.Groups[2].Value) / 100d)).ToList();
        Assert.Equal(3, washes.Count);
        // The gradient stops that paint the number, and the other text colours a hero shows.
        var gradient = Regex.Match(stat, @"\.k-card--hero \.k-stat__value\s*\{[^}]*?background-image:\s*(linear-gradient\([^;]*\));").Groups[1].Value;
        // Stops are plain tokens or a colour-mix of two tokens (read here and mixed the same way the browser does, in sRGB).
        var stopColours = new List<Func<Dictionary<string, string>, string>>();
        foreach (Match stop in Regex.Matches(gradient, @"color-mix\(in srgb,\s*var\((--k-[a-z0-9-]+)\)\s*(\d+)%,\s*var\((--k-[a-z0-9-]+)\)\)|var\((--k-[a-z0-9-]+)\)"))
        {
            var m = stop;
            stopColours.Add(t => m.Groups[4].Success ? t[m.Groups[4].Value] : Over(Rgb(t[m.Groups[1].Value]), int.Parse(m.Groups[2].Value) / 100d, Rgb(t[m.Groups[3].Value])));
        }
        Assert.Equal(2, stopColours.Count);
        var texts = new List<Func<Dictionary<string, string>, string>>(stopColours);
        // The change colours a hero uses (its own rules), mixed the same way.
        var heroDeltas = Regex.Matches(stat, @"\.k-card--hero \.k-stat__delta[^{]*\{\s*color:\s*color-mix\(in srgb,\s*var\((--k-[a-z0-9-]+)\)\s*(\d+)%,\s*var\((--k-[a-z0-9-]+)\)\)");
        Assert.Equal(2, heroDeltas.Count);
        foreach (Match delta in heroDeltas)
        {
            var d = delta;
            texts.Add(t => Over(Rgb(t[d.Groups[1].Value]), int.Parse(d.Groups[2].Value) / 100d, Rgb(t[d.Groups[3].Value])));
        }
        foreach (var token in new[] { "--k-text", "--k-text-2" })
        {
            var tk = token;
            texts.Add(t => t[tk]);
        }

        foreach (var id in AllThemes)
        {
            var t = ThemeTokens(app, id);
            // Page-level heroes sit straight on the page; cards sit on the surface. The card is opaque, so the surface is
            // what is under the wash either way, but both are checked.
            foreach (var ground in new[] { "--k-surface", "--k-bg" })
            {
                // Worst case: all three washes at full strength on top of each other at one spot.
                var blend = Rgb(t[ground]);
                foreach (var (token, alpha) in washes)
                    blend = Rgb(Over(Rgb(t[token]), alpha, blend));
                var bg = $"#{(int)blend.R:x2}{(int)blend.G:x2}{(int)blend.B:x2}";
                foreach (var text in texts)
                {
                    var colour = text(t);
                    var ratio = ContrastMath.Ratio(colour, bg);
                    Assert.True(ratio >= 4.5, $"{id}: {colour} over the hero wash on {ground} ({bg}) is {ratio:0.00}:1, below 4.5:1");
                }
            }
        }
    }

    [Fact]
    public void Content_css_files_are_in_the_bundle()
    {
        var app = File.ReadAllText(Path.Combine(CssDir, "..", "..", "app.css"));
        foreach (var marker in new[] { ".k-card", ".k-stat", ".k-spark", ".k-row", ".k-notice", ".k-empty", ".k-skel" })
            Assert.Contains(marker, app);
    }

    [Fact]
    public void Spark_points_of_an_empty_series_are_empty() => Assert.Equal("", KSpark.Points([], 100, 20));

    [Fact]
    public void Spark_points_of_a_single_value_are_a_level_line_across_the_middle() =>
        Assert.Equal("0,10 100,10", KSpark.Points([5], 100, 20));

    [Fact]
    public void Spark_points_of_a_flat_series_are_a_level_line_across_the_middle() =>
        Assert.Equal("0,10 50,10 100,10", KSpark.Points([3, 3, 3], 100, 20));

    [Fact]
    public void Spark_points_run_low_to_high_with_the_highest_value_at_the_top()
    {
        // Two points of padding top and bottom keep the stroke inside the box.
        Assert.Equal("0,18 50,2 100,10", KSpark.Points([0, 10, 5], 100, 20));
    }

    [Fact]
    public void Spark_points_handle_negative_values()
    {
        Assert.Equal("0,18 50,10 100,2", KSpark.Points([-10, 0, 10], 100, 20));
    }

    [Fact]
    public void Spark_points_use_a_dot_whatever_the_culture()
    {
        var old = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("ar-EG");
            Assert.Equal("0,18 33.3,2 66.7,10 100,2", KSpark.Points([0, 10, 5, 10], 100, 20));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = old;
        }
    }
}
