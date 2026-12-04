using System.Security.Claims;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.Plans;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Access;

public class AccessServiceTests
{
    private sealed record Rig(SiteFactory F, FeatureAccessStore Store, PlanService Plans, AccountService Accounts) : IDisposable
    {
        public void Dispose() => F.Dispose();

        public AccessService For(ClaimsPrincipal who) => new(Store, new CurrentVisitor(who, Plans), Plans);
    }

    private static Rig NewRig()
    {
        var f = new SiteFactory();
        var s = f.Services;
        return new Rig(
            f,
            s.GetRequiredService<FeatureAccessStore>(),
            s.GetRequiredService<PlanService>(),
            s.GetRequiredService<AccountService>()
        );
    }

    private static ClaimsPrincipal Principal(long? id, params string[] roles)
    {
        var claims = new List<Claim>();
        if (id is { } i)
            claims.Add(new Claim(ClaimTypes.NameIdentifier, i.ToString()));
        claims.AddRange(roles.Select(r => new Claim(ClaimTypes.Role, r)));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "test"));
    }

    private static async Task<long> NewUserAsync(Rig r, string key)
    {
        var outcome = await r.Accounts.SignInExternalAsync(new ExternalIdentity("Google", key, "User " + key, null, false, null));
        return ((SignInOutcome.Created)outcome).User.Id;
    }

    private static async Task<ClaimsPrincipal> VisitorAsync(Rig r, string kind)
    {
        switch (kind)
        {
            case "guest":
                return new ClaimsPrincipal(new ClaimsIdentity());
            case "free":
                return Principal(await NewUserAsync(r, "free-user"), Roles.User);
            case "supporter":
                var id = await NewUserAsync(r, "supporter-user");
                var plan = (await r.Plans.ListAsync()).Single(p => p.Key == "supporter");
                await r.Plans.AssignAsync(id, plan.Id, null, null, null);
                return Principal(id, Roles.User);
            default:
                return Principal(null, Roles.Owner);
        }
    }

    private static string Describe(FeatureGate g) =>
        g switch
        {
            FeatureGate.Allowed => "Allowed",
            FeatureGate.NeedsSignIn => "NeedsSignIn",
            FeatureGate.NeedsPlan p => "NeedsPlan:" + p.PlanName,
            FeatureGate.Hidden => "Hidden",
            _ => "?",
        };

    public static IEnumerable<object[]> Matrix() =>
        [
            ["guest", "everyone", "Allowed"],
            ["guest", "signed-in", "NeedsSignIn"],
            ["guest", "plan:supporter", "NeedsSignIn"],
            ["guest", "owner", "Hidden"],
            ["guest", "off", "Hidden"],
            ["free", "everyone", "Allowed"],
            ["free", "signed-in", "Allowed"],
            ["free", "plan:supporter", "NeedsPlan:Supporter"],
            ["free", "owner", "Hidden"],
            ["free", "off", "Hidden"],
            ["supporter", "everyone", "Allowed"],
            ["supporter", "signed-in", "Allowed"],
            ["supporter", "plan:supporter", "Allowed"],
            ["supporter", "owner", "Hidden"],
            ["supporter", "off", "Hidden"],
            ["owner", "everyone", "Allowed"],
            ["owner", "signed-in", "Allowed"],
            ["owner", "plan:supporter", "Allowed"],
            ["owner", "owner", "Allowed"],
            ["owner", "off", "Hidden"],
        ];

    [Theory]
    [MemberData(nameof(Matrix))]
    public async Task Gate_for_visitor_and_audience(string visitor, string audience, string expected)
    {
        using var r = NewRig();
        await r.Store.SaveAsync("player.lookup", audience);
        var access = r.For(await VisitorAsync(r, visitor));

        Assert.Equal(expected, Describe(await access.GateAsync("player.lookup")));
        Assert.Equal(expected == "Allowed", await access.CanAsync("player.lookup"));
    }

    [Fact]
    public async Task Defaults_come_from_the_catalog()
    {
        using var r = NewRig();
        var all = await r.Store.GetAllAsync();
        Assert.Equal(FeatureCatalog.All.Count, all.Count);
        Assert.Equal("everyone", all["bearhunt.view"]);
        Assert.Equal("everyone", all["giftcodes.redeem"]);
        Assert.Equal("everyone", all["events.signups"]);
        Assert.Equal("everyone", all["events.calendar"]);
        Assert.Equal("everyone", all["history.view"]);
        Assert.Equal("everyone", all["history.watchlist"]);
        Assert.Equal("owner", all["history.quiet"]);
        Assert.Equal("everyone", all["giftcodes.list"]);
        Assert.Equal("signed-in", all["player.location"]);
        Assert.Equal("signed-in", all["data.refresh"]);
        Assert.Equal("everyone", all["kvk.matchups"]);
        Assert.Equal(FeatureCatalog.All.Select(f => f.Key).Order(), all.Keys.Order());
    }

    [Fact]
    public async Task Unknown_feature_throws()
    {
        using var r = NewRig();
        var access = r.For(await VisitorAsync(r, "owner"));
        await Assert.ThrowsAsync<ArgumentException>(() => access.GateAsync("no.such-feature"));
        await Assert.ThrowsAsync<ArgumentException>(() => access.CanAsync("no.such-feature"));
        await Assert.ThrowsAsync<ArgumentException>(() => r.Store.SaveAsync("no.such-feature", "off"));
    }

    [Fact]
    public async Task Saved_audience_applies_on_next_request()
    {
        using var r = NewRig();
        var guest = await VisitorAsync(r, "guest");
        Assert.Equal("Allowed", Describe(await r.For(guest).GateAsync("player.lookup")));

        await r.Store.SaveAsync("player.lookup", "off");
        Assert.Equal("Hidden", Describe(await r.For(guest).GateAsync("player.lookup")));
        Assert.Equal("off", (await r.Store.GetAllAsync())["player.lookup"]);
    }

    [Fact]
    public async Task Audience_for_deleted_plan_falls_back_to_owner_only()
    {
        using var r = NewRig();
        await r.Plans.SaveAsync(new Plan(0, "gold", "Gold", null, 5, 100, 20, false, true));
        await r.Store.SaveAsync("player.lookup", "plan:gold");
        var gold = (await r.Plans.ListAsync()).Single(p => p.Key == "gold");
        Assert.True(await r.Plans.DeleteAsync(gold.Id));

        Assert.Equal("Hidden", Describe(await r.For(await VisitorAsync(r, "free")).GateAsync("player.lookup")));
        Assert.Equal("Hidden", Describe(await r.For(await VisitorAsync(r, "guest")).GateAsync("player.lookup")));
        Assert.Equal("Allowed", Describe(await r.For(await VisitorAsync(r, "owner")).GateAsync("player.lookup")));
    }

    [Theory]
    [InlineData("everyone ")]
    [InlineData("Everyone")]
    [InlineData("plan:")]
    [InlineData("plan:nope")]
    [InlineData("plan:free:x")]
    [InlineData("")]
    [InlineData("anyone")]
    public async Task Save_rejects_invalid_audience(string audience)
    {
        using var r = NewRig();
        await Assert.ThrowsAsync<FeatureAccessException>(() => r.Store.SaveAsync("player.lookup", audience));
        Assert.Equal("everyone", (await r.Store.GetAllAsync())["player.lookup"]);
    }
}
