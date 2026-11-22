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
        "table",
        "form-control",
        "notice",
        "kc-rise",
        "kc-slide",
        "kc-sheen",
        "kc-pulse",
        "kc-bob",
        "kc-glint",
        "kc-ember",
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
