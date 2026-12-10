using System.Text.RegularExpressions;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.AdminMembers;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Access;

public class AdminLedgerRowTests
{
    private static readonly DateTime Day = new(2026, 12, 10, 0, 0, 0, DateTimeKind.Utc);

    private static AdminLedgerRow Row(string audience, params string[] accepted) =>
        new(
            "player.lookup",
            FeatureGroups.Intel,
            audience,
            FeatureAudience.TryParse(audience, out var a) ? a : null,
            accepted.ToDictionary(l => l, _ => Day)
        );

    [Theory]
    [InlineData("everyone", true)]
    [InlineData("owner", true)]
    [InlineData("signed-in|plan:supporter", true)]
    [InlineData("off", false)]
    [InlineData("bogus", true)] // unreadable behaves as owner only, which is on
    public void On_means_the_audience_is_not_off(string audience, bool on) => Assert.Equal(on, Row(audience).IsOn);

    [Fact]
    public void Live_and_accepted_needs_both_languages_and_a_feature_that_is_on()
    {
        Assert.True(Row("everyone", "en", "ar").LiveAndAccepted);
        Assert.False(Row("everyone", "en").LiveAndAccepted);
        Assert.False(Row("everyone", "ar").LiveAndAccepted);
        Assert.False(Row("everyone").LiveAndAccepted);
        Assert.False(Row("off", "en", "ar").LiveAndAccepted);
    }

    [Fact]
    public void Filters_pick_the_matching_rows()
    {
        var rows = new[] { Row("everyone", "en", "ar"), Row("everyone", "en"), Row("off") };
        AdminLedgerPageModel Page(string f) => new(rows, f, null, null);
        Assert.Single(Page("live").Shown);
        Assert.Single(Page("waiting").Shown);
        Assert.Single(Page("off").Shown);
        Assert.Equal(3, Page("all").Shown.Count());
        Assert.Equal((1, 1, 1), (Page("all").LiveAndAcceptedCount, Page("all").WaitingCount, Page("all").OffCount));
    }
}

public class AdminLedgerPageTests
{
    private static string Loc(HttpResponseMessage res) => res.Headers.Location!.ToString();

    [Fact]
    public async Task Lists_every_catalog_feature_with_its_state()
    {
        using var f = new SiteFactory();
        await f.Services.GetRequiredService<FeatureAccessStore>().SaveAsync("player.compare", "off");
        var owner = await AdminSession.SignedInAsync(f);

        var html = await (await owner.GetAsync("/admin/ledger")).Content.ReadAsStringAsync();

        Assert.Equal(FeatureCatalog.All.Count, Regex.Matches(html, "data-ledger-feature=\"").Count);
        Assert.Matches("data-ledger-feature=\"player.compare\" data-on=\"false\"", html);
        Assert.Matches("data-ledger-feature=\"player.lookup\" data-on=\"true\"", html);
        Assert.Contains("data-language=\"en\"", html);
        Assert.Contains("data-language=\"ar\"", html);
    }

    [Fact]
    public async Task Accepting_in_both_languages_makes_a_feature_live_and_accepted()
    {
        using var f = new SiteFactory();
        var owner = await AdminSession.SignedInAsync(f);

        foreach (var language in new[] { "en", "ar" })
        {
            var res = await owner.PostFormAsync("/admin/ledger", "/admin/ledger/accept", new() { ["featureKey"] = "player.lookup", ["language"] = language });
            Assert.Equal("/admin/ledger?done=accepted", Loc(res));
        }

        var stored = await f.Services.GetRequiredService<FeatureAcceptanceStore>().GetAllAsync();
        Assert.Equal(["ar", "en"], stored["player.lookup"].Keys.Order());
        var html = await (await owner.GetAsync("/admin/ledger?filter=live")).Content.ReadAsStringAsync();
        Assert.Contains("data-ledger-feature=\"player.lookup\"", html);
        Assert.Equal(1, Regex.Matches(html, "data-ledger-feature=\"").Count);
    }

    [Fact]
    public async Task Taking_an_acceptance_back_removes_it()
    {
        using var f = new SiteFactory();
        var owner = await AdminSession.SignedInAsync(f);
        await owner.PostFormAsync("/admin/ledger", "/admin/ledger/accept", new() { ["featureKey"] = "player.lookup", ["language"] = "ar" });

        var res = await owner.PostFormAsync("/admin/ledger", "/admin/ledger/accept", new() { ["featureKey"] = "player.lookup", ["language"] = "ar", ["accept"] = "false" });

        Assert.Equal("/admin/ledger?done=revoked", Loc(res));
        Assert.Empty(await f.Services.GetRequiredService<FeatureAcceptanceStore>().GetAllAsync());
    }

    [Fact]
    public async Task Rejects_an_unknown_feature_or_language()
    {
        using var f = new SiteFactory();
        var owner = await AdminSession.SignedInAsync(f);

        var feature = await owner.PostFormAsync("/admin/ledger", "/admin/ledger/accept", new() { ["featureKey"] = "nope.nope", ["language"] = "en" });
        var language = await owner.PostFormAsync("/admin/ledger", "/admin/ledger/accept", new() { ["featureKey"] = "player.lookup", ["language"] = "fr" });

        Assert.Equal("/admin/ledger?error=Feature", Loc(feature));
        Assert.Equal("/admin/ledger?error=Language", Loc(language));
        Assert.Empty(await f.Services.GetRequiredService<FeatureAcceptanceStore>().GetAllAsync());
    }

    [Fact]
    public async Task Signed_out_visitors_cannot_open_the_ledger()
    {
        using var f = new SiteFactory();
        var res = await f.CreateClient(new() { AllowAutoRedirect = false }).GetAsync("/admin/ledger");
        Assert.NotEqual(System.Net.HttpStatusCode.OK, res.StatusCode);
    }
}
