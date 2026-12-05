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
        Assert.Matches(@"<[^>]*class=""[^""]*\bk-num\b[^""]*""[^>]*>\s*1,204,300\s*<", up);
        Assert.Contains("class=\"k-stat\"", up);
        // The arrow is decoration; the word carries the direction.
        Assert.Matches(@"k-stat__delta[^>]*data-sign=""1""[^>]*>\s*<span aria-hidden=""true"">[^<]+</span>\s*<span class=""k-stat__sr"">Up</span>\s*\+12%", up);

        var down = await RenderAsync("/__test/k/stat-down");
        Assert.Matches(@"data-sign=""-1""[^>]*>\s*<span aria-hidden=""true"">[^<]+</span>\s*<span class=""k-stat__sr"">Down</span>\s*-3%", down);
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
        Assert.Matches(@"<img class=""k-avatar k-row__avatar""[^>]*src=""/img/a.png""[^>]*alt=""""", image);
        Assert.DoesNotContain("data-vt", image);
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
