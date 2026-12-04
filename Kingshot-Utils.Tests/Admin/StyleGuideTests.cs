using System.Net;
using System.Text.RegularExpressions;
using Kingshot_Utils.Tests.Infrastructure;

namespace Kingshot_Utils.Tests.Admin;

public class StyleGuideTests
{
    private static readonly string[] Components =
    [
        "kc-panel",
        "kc-panel--gold",
        "kc-hero",
        "kc-sheen",
        "kc-section-title",
        "kc-btn",
        "kc-btn--ghost",
        "kc-btn--danger",
        "btn-primary",
        "btn-outline-primary",
        "kc-count",
        "kc-count-label",
        "kc-count-value",
        "kc-split",
        "kc-split-us",
        "kc-split-them",
        "kc-feed",
        "kc-feed-row",
        "kc-feed-icon--gold",
        "kc-feed-icon--ember",
        "kc-feed-icon--win",
        "kc-feed-icon--enemy",
        "kc-feed-icon--info",
        "kc-feed-title",
        "kc-feed-meta",
        "kc-tiles",
        "kc-tile",
        "kc-tile-icon--gold",
        "kc-tile-icon--ember",
        "kc-tile-icon--sage",
        "kc-tile-icon--crimson",
        "kc-tile-icon--violet",
        "kc-tile-icon--teal",
        "kc-chip",
        "kc-live",
        "kc-code",
        "kc-ember-field",
        "notice",
        "kc-rise",
        "kc-slide",
        "kc-sheen",
        "kc-pulse",
        "kc-bob",
        "kc-glint",
        "kc-ember",
        "kc-pager",
        "kc-pager-link",
        "kc-fold",
        "kc-fold-head",
        // The shared component set (stage 3): page header, buttons, field, choices, segmented, table, panel head, stats,
        // chip tones, notices, empty state, confirm and skeleton.
        "kc-page-head",
        "kc-page-eyebrow",
        "kc-page-title",
        "kc-page-lede",
        "kc-page-actions",
        "kc-page-status",
        "kc-btn--secondary",
        "kc-btn--sm",
        "kc-field",
        "kc-field-label",
        "kc-field-req",
        "kc-field-hint",
        "kc-field-error",
        "kc-input",
        "kc-select",
        "kc-check",
        "kc-check--switch",
        "kc-check-input",
        "kc-check-label",
        "kc-check-hint",
        "kc-choices",
        "kc-seg",
        "kc-seg-option",
        "kc-seg-input",
        "kc-seg-text",
        "kc-table-wrap",
        "kc-table",
        "kc-table-caption",
        "kc-num",
        "kc-mute",
        "kc-sort",
        "kc-sort-icon",
        "kc-panel-head",
        "kc-panel-title",
        "kc-stats",
        "kc-stat",
        "kc-stat-label",
        "kc-stat-value",
        "kc-stat-note--up",
        "kc-stat-note--down",
        "kc-chip--win",
        "kc-chip--info",
        "kc-chip--ember",
        "kc-chip--enemy",
        "kc-chip--mute",
        "notice--info",
        "notice--wait",
        "notice--warn",
        "notice--error",
        "kc-empty",
        "kc-empty-icon",
        "kc-empty-text",
        "kc-confirm",
        "kc-confirm--danger",
        "kc-confirm-body",
        "kc-confirm-question",
        "kc-skeleton",
        "kc-skeleton-line",
    ];

    /// <summary>The sections of the samples partial; the page renders each one twice, once per language.</summary>
    private static readonly string[] Sections =
    [
        "button",
        "button-disabled",
        "field",
        "check",
        "segmented",
        "table",
        "panel",
        "stat",
        "chip",
        "notice",
        "empty",
        "confirm",
        "skeleton",
        "fold",
        "pager",
        "vocabulary",
    ];

    [Fact]
    public async Task Owner_sees_every_component_in_english_and_arabic()
    {
        using var factory = new SiteFactory();
        var owner = await AdminSession.SignedInAsync(factory);

        var res = await owner.GetAsync("/admin/style");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var html = await res.Content.ReadAsStringAsync();

        var missing = Components
            .Where(name => !Regex.IsMatch(html, $@"class=""[^""]*(?<![\w-]){Regex.Escape(name)}(?![\w-])[^""]*"""))
            .ToList();
        Assert.True(missing.Count == 0, "missing: " + string.Join(", ", missing));
        Assert.Contains("lang=\"ar\"", html);
        Assert.Contains("--kc-delay:", html);
    }

    [Fact]
    public async Task Pager_sample_keeps_other_parameters_and_works_twice()
    {
        using var factory = new SiteFactory();
        var owner = await AdminSession.SignedInAsync(factory);

        var html = await (await owner.GetAsync("/admin/style?sgpage=3&keep=1")).Content.ReadAsStringAsync();
        Assert.Contains("Rows 51–75 of 312", html);
        var prev = Regex.Match(html, "<a [^>]*rel=\"prev\"[^>]*>").Value;
        Assert.Contains("href=\"/admin/style?keep=1&amp;sgpage=2\"", prev);
        Assert.Matches("aria-current=\"page\"[^>]*>3<", html);
        Assert.Contains("/admin/style?keep=1&amp;sgpage=4", html);
        Assert.Contains("/admin/style?sgpage=3&amp;keep=1&amp;sgother=2", html);

        var first = await (await owner.GetAsync("/admin/style")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("rel=\"prev\"", first);
        Assert.Matches("kc-pager-link kc-pager-edge kc-pager-flip is-disabled\" aria-disabled=\"true\"", first);

        owner.SetCookie(".AspNetCore.Culture", "c=ar|uic=ar");
        var arabic = await (await owner.GetAsync("/admin/style?sgpage=3&keep=1")).Content.ReadAsStringAsync();
        Assert.Contains("الصفوف 51–75 من 312", arabic);
        Assert.Contains("class=\"kc-pager-link kc-pager-edge kc-pager-flip\"", arabic);

        // The arrows are glyphs that the browser would mirror in RTL text; dir="ltr" keeps the CSS flip the only mirroring.
        AssertEdgesAreLtr(arabic, 16); // two pagers in each language's copy of the samples
        AssertEdgesAreLtr(first, 16);
    }

    private static void AssertEdgesAreLtr(string html, int expected)
    {
        var tags = Regex.Matches(html, "<(?:a|span) class=\"kc-pager-link kc-pager-edge[^>]*>").Select(m => m.Value).ToList();
        Assert.Equal(expected, tags.Count);
        Assert.All(tags, t => Assert.Contains("dir=\"ltr\"", t));
    }

    [Fact]
    public async Task Every_section_shows_in_the_page_language_then_in_the_other_one()
    {
        using var factory = new SiteFactory();
        var owner = await AdminSession.SignedInAsync(factory);

        var english = await (await owner.GetAsync("/admin/style")).Content.ReadAsStringAsync();
        AssertBothCopies(english, "en", "ar", "Buttons", "الأزرار");

        owner.SetCookie(".AspNetCore.Culture", "c=ar|uic=ar");
        var arabic = await (await owner.GetAsync("/admin/style")).Content.ReadAsStringAsync();
        AssertBothCopies(arabic, "ar", "en", "الأزرار", "Buttons");
    }

    private static void AssertBothCopies(string html, string here, string other, string hereWord, string otherWord)
    {
        var split = html.IndexOf("id=\"sg-other\"", StringComparison.Ordinal);
        Assert.True(split > 0, "no second-language copy");
        var (first, second) = (html[..split], html[split..]);
        foreach (var section in Sections)
        {
            Assert.Contains($"data-sg=\"{section}\"", first);
            Assert.Contains($"data-sg=\"{section}\"", second);
        }
        Assert.Contains($"<div lang=\"{here}\">", first);
        Assert.Contains($"<div lang=\"{other}\" dir=\"{(other == "ar" ? "rtl" : "ltr")}\">", second);
        Assert.Contains(hereWord, first);
        Assert.Contains(otherWord, second);
        // Ids carry the language, so the two copies never share one.
        Assert.Contains($"id=\"sg-{here}-kingdom\"", first);
        Assert.Contains($"id=\"sg-{other}-kingdom\"", second);
        var ids = Regex.Matches(html, "\\sid=\"([^\"]+)\"").Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(ids.Count, ids.Distinct().Count());
    }

    [Fact]
    public async Task Components_show_their_states()
    {
        using var factory = new SiteFactory();
        var owner = await AdminSession.SignedInAsync(factory);
        var html = await (await owner.GetAsync("/admin/style")).Content.ReadAsStringAsync();

        // Page header: the page's one h1, with an eyebrow, a lede, actions and the age line.
        Assert.Single(Regex.Matches(html, "<h1[ >]"));
        Assert.Matches("<h1 class=\"kc-page-title\" id=\"page-title\">Style guide</h1>", html);
        Assert.Contains("class=\"data-status\"", html);

        // Field: the invalid one names its error first, then its hint; the required mark is for the eye only.
        var kingdom = Element(html, "input", "id", "sg-en-kingdom");
        Assert.Equal("true", kingdom["aria-invalid"]);
        Assert.Equal("sg-en-kingdom-error sg-en-kingdom-hint", kingdom["aria-describedby"]);
        Assert.True(kingdom.ContainsKey("required"));
        Assert.Contains("<p class=\"kc-field-error\" id=\"sg-en-kingdom-error\">Enter a whole number from 1 to 9999.</p>", html);
        var mark = Element(html, "span", "class", "kc-field-req");
        Assert.Equal("true", mark["aria-hidden"]);
        var name = Element(html, "input", "id", "sg-en-name");
        Assert.False(name.ContainsKey("aria-invalid"));
        Assert.Equal("sg-en-name-hint", name["aria-describedby"]);
        Assert.True(Element(html, "input", "id", "sg-en-locked").ContainsKey("disabled"));

        // Disabled button and disabled link.
        var disabledButton = Elements(html, "button").First(a => HasClass(a, "kc-btn") && a.ContainsKey("disabled"));
        Assert.Equal("button", disabledButton["type"]);
        var disabledLink = Elements(html, "a").First(a => HasClass(a, "kc-btn--secondary") && a.ContainsKey("aria-disabled"));
        Assert.Equal("true", disabledLink["aria-disabled"]);
        Assert.Equal("link", disabledLink["role"]);
        Assert.False(disabledLink.ContainsKey("href"));

        // Switch, check box and radio: on, off, disabled and invalid.
        var publicSwitch = Element(html, "input", "id", "sg-en-public");
        Assert.Equal("switch", publicSwitch["role"]);
        Assert.True(publicSwitch.ContainsKey("checked"));
        Assert.True(Element(html, "input", "id", "sg-en-checksOff").ContainsKey("disabled"));
        Assert.Equal("radio", Element(html, "input", "id", "sg-en-utc")["type"]);
        var rules = Element(html, "input", "id", "sg-en-rules");
        Assert.Equal("true", rules["aria-invalid"]);
        Assert.Equal("sg-en-rules-error", rules["aria-describedby"]);
        Assert.Contains("<p class=\"kc-check-error\" id=\"sg-en-rules-error\">Tick this box to sign up.</p>", html);

        // Segmented: one chosen, one unavailable.
        Assert.True(Element(html, "input", "id", "sg-en-range-week").ContainsKey("checked"));
        Assert.True(Element(html, "input", "id", "sg-en-range-season").ContainsKey("disabled"));

        // Table: the sort hook's markup, numbers end-aligned, a missing value said in words.
        var table = Regex.Match(html, "<table [^>]*class=\"kc-table\"[^>]*>.*?</table>", RegexOptions.Singleline).Value;
        Assert.True(Element(table, "table", "class", "kc-table").ContainsKey("data-sortable"));
        var rankHead = Elements(table, "th").First(a => a.GetValueOrDefault("data-sort-first") == "ascending");
        Assert.Equal("num", rankHead["data-sort"]);
        Assert.Equal("none", rankHead["aria-sort"]);
        Assert.Equal("col", rankHead["scope"]);
        Assert.True(HasClass(rankHead, "kc-num"));
        Assert.Contains("<button type=\"button\" class=\"kc-sort\">", table);
        Assert.Contains("data-label=\"Level\">Not available</td>", table);
        // Every body and footer cell names its column for the phone cards.
        var rows = Regex.Match(table, "<tbody.*</tfoot>", RegexOptions.Singleline).Value;
        Assert.All(Elements(rows, "td"), td => Assert.True(td.ContainsKey("data-label"), "a td without data-label"));
        AssertTableRoles(table);

        // Stat: a missing value reads Not available, never 0.
        Assert.Contains(">Not available</dd>", html);
        Assert.True(HasClass(Elements(html, "dd").First(d => HasClass(d, "is-missing")), "kc-stat-value"));

        // Notices: an error is an alert, the rest are status messages.
        Assert.Equal("alert", Elements(html, "div").First(d => HasClass(d, "notice--error"))["role"]);
        Assert.Equal("status", Elements(html, "div").First(d => HasClass(d, "notice--warn"))["role"]);

        // Empty state, confirm (closed danger, open primary) and skeleton.
        Assert.Contains("<p class=\"kc-empty-text\">No one is on your watchlist yet.</p>", html);
        var confirms = Elements(html, "details").Where(d => HasClass(d, "kc-confirm")).ToList();
        Assert.Contains(confirms, d => HasClass(d, "kc-confirm--danger") && !d.ContainsKey("open"));
        Assert.Contains(confirms, d => !HasClass(d, "kc-confirm--danger") && d.ContainsKey("open"));
        Assert.Contains(">Remove alliance</summary>", html);
        Assert.Contains(">Turn on checks</summary>", html);
        Assert.Contains("role=\"status\">Loading…</p>", html);
    }

    /// <summary>
    /// The phone cards draw rows as blocks, so the table says what it is with roles: table, rowgroup, row, columnheader in the
    /// head, rowheader for a row's own th, cell. Fails on any row, group or cell without its role.
    /// </summary>
    internal static void AssertTableRoles(string table)
    {
        Assert.Equal("table", Element(table, "table", "class", "kc-table").GetValueOrDefault("role"));
        foreach (var group in new[] { "thead", "tbody", "tfoot" })
            Assert.All(Elements(table, group), g => Assert.Equal("rowgroup", g.GetValueOrDefault("role")));
        Assert.All(Elements(table, "tr"), tr => Assert.Equal("row", tr.GetValueOrDefault("role")));
        Assert.All(Elements(table, "td"), td => Assert.Equal("cell", td.GetValueOrDefault("role")));
        var head = Regex.Match(table, "<thead.*?</thead>", RegexOptions.Singleline).Value;
        Assert.NotEmpty(Elements(head, "th"));
        Assert.All(Elements(head, "th"), th => Assert.Equal("columnheader", th.GetValueOrDefault("role")));
        var rest = table.Replace(head, "");
        Assert.NotEmpty(Elements(rest, "th"));
        Assert.All(Elements(rest, "th"), th => Assert.Equal("rowheader", th.GetValueOrDefault("role")));
    }

    /// <summary>Every <paramref name="tag"/> start tag in <paramref name="html"/>, as attribute name to value ("" when minimized).</summary>
    internal static List<Dictionary<string, string>> Elements(string html, string tag) =>
        Regex.Matches(html, $@"<{tag}(\s[^>]*)?/?>")
            .Select(m =>
                Regex.Matches(m.Groups[1].Value, "([\\w:-]+)(?:=\"([^\"]*)\")?")
                    .GroupBy(a => a.Groups[1].Value)
                    .ToDictionary(g => g.Key, g => System.Net.WebUtility.HtmlDecode(g.First().Groups[2].Value))
            )
            .ToList();

    /// <summary>The first <paramref name="tag"/> whose <paramref name="attribute"/> is (or, for class, contains) <paramref name="value"/>.</summary>
    internal static Dictionary<string, string> Element(string html, string tag, string attribute, string value)
    {
        var found = Elements(html, tag)
            .FirstOrDefault(a => attribute == "class" ? HasClass(a, value) : a.GetValueOrDefault(attribute) == value);
        Assert.True(found is not null, $"no <{tag}> with {attribute}={value}");
        return found!;
    }

    private static bool HasClass(Dictionary<string, string> attributes, string name) =>
        attributes.TryGetValue("class", out var css) && css.Split(' ').Contains(name);

    [Fact]
    public async Task Fold_sample_shows_open_closed_and_lazy_folds()
    {
        using var factory = new SiteFactory();
        var owner = await AdminSession.SignedInAsync(factory);

        var html = await (await owner.GetAsync("/admin/style")).Content.ReadAsStringAsync();
        Assert.Contains("<details class=\"kc-panel kc-fold\"", html);
        Assert.Contains("class=\"kc-fold-head\"", html);
        Assert.Contains("class=\"kc-fold-body\"", html);
        Assert.Matches("<details class=\"kc-panel kc-fold\" open", html);
        Assert.Contains("href=\"?open=", html);
    }

    [Fact]
    public async Task Anonymous_gets_what_other_owner_pages_give()
    {
        using var factory = new SiteFactory();
        var anon = new AdminSession(factory);

        var other = await anon.GetAsync("/admin/traffic");
        var style = await anon.GetAsync("/admin/style");

        Assert.Equal(HttpStatusCode.Redirect, style.StatusCode);
        Assert.Equal(other.StatusCode, style.StatusCode);
        Assert.Equal("/signin", style.Headers.Location!.OriginalString.Split('?')[0]);
        Assert.Equal(other.Headers.Location!.OriginalString.Split('?')[0], style.Headers.Location.OriginalString.Split('?')[0]);
        Assert.Contains("returnUrl=%2Fadmin%2Fstyle", style.Headers.Location.OriginalString);
    }
}
