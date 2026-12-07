using System.Security.Claims;
using Kingshot_Utils.Data;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.Me;
using Kingshot_Utils.Features.Plans;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Access;

public class AccessServiceTests
{
    /// <summary>An <see cref="IMeAccessor"/> that answers with a fixed context; officer rules come from the real accessor's settings.</summary>
    private sealed class StubMe(MeContext context, IMeAccessor real) : IMeAccessor
    {
        public Task<MeContext> GetAsync(CancellationToken ct = default) => Task.FromResult(context);

        public Task<MeContext> ForUserAsync(long userId, CancellationToken ct = default) => real.ForUserAsync(userId, ct);

        public bool IsStrong(MeContext me) => real.IsStrong(me);

        public bool IsOfficer(MeContext me) => real.IsOfficer(me);

        public bool IsOfficerOf(MeContext me, long aid) => real.IsOfficerOf(me, aid);
    }

    private sealed record Who(ClaimsPrincipal Principal, MeContext Me);

    private sealed record Rig(SiteFactory F, FeatureAccessStore Store, PlanService Plans, AccountService Accounts, IMeAccessor RealMe, SettingsSnapshot Settings)
        : IDisposable
    {
        public void Dispose() => F.Dispose();

        public AccessService For(Who who) => new(Store, new CurrentVisitor(who.Principal, Plans), Plans, new StubMe(who.Me, RealMe), Settings);
    }

    private static Rig NewRig()
    {
        var f = new SiteFactory();
        var s = f.Services;
        return new Rig(
            f,
            s.GetRequiredService<FeatureAccessStore>(),
            s.GetRequiredService<PlanService>(),
            s.GetRequiredService<AccountService>(),
            s.CreateScope().ServiceProvider.GetRequiredService<IMeAccessor>(),
            s.GetRequiredService<SettingsSnapshot>()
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

    private static MeContext Signed(long id, VerificationLevel level, string? method = null, AllianceRole role = AllianceRole.Unknown) =>
        MeContext.Anonymous with
        {
            Visitor = MeVisitor.User,
            UserId = id,
            Level = level,
            VerificationMethod = method,
            Role = role,
            Governor = level == VerificationLevel.None ? null : new MeGovernor("900000001", null, null, null, 1, null, null, false, null),
        };

    private static async Task<Who> VisitorAsync(Rig r, string kind)
    {
        switch (kind)
        {
            case "guest":
                return new Who(new ClaimsPrincipal(new ClaimsIdentity()), MeContext.Anonymous);
            case "free":
            {
                var id = await NewUserAsync(r, "free-user");
                return new Who(Principal(id, Roles.User), Signed(id, VerificationLevel.None));
            }
            case "linked":
            {
                var id = await NewUserAsync(r, "linked-user");
                return new Who(Principal(id, Roles.User), Signed(id, VerificationLevel.Linked));
            }
            case "verified": // a rename code is a strong method; R2 is below the officer rank
            {
                var id = await NewUserAsync(r, "verified-user");
                return new Who(Principal(id, Roles.User), Signed(id, VerificationLevel.Verified, "rename-code", AllianceRole.R2));
            }
            case "weak": // a screenshot alone is not a strong method
            {
                var id = await NewUserAsync(r, "weak-user");
                return new Who(Principal(id, Roles.User), Signed(id, VerificationLevel.Verified, "screenshot", AllianceRole.R5));
            }
            case "unknown-role":
            {
                var id = await NewUserAsync(r, "unknown-role-user");
                return new Who(Principal(id, Roles.User), Signed(id, VerificationLevel.Verified, "rename-code", AllianceRole.Unknown));
            }
            case "officer":
            {
                var id = await NewUserAsync(r, "officer-user");
                return new Who(Principal(id, Roles.User), Signed(id, VerificationLevel.Verified, "rename-code", AllianceRole.R4));
            }
            case "supporter": // signed in with the supporter plan, nothing linked
            {
                var id = await NewUserAsync(r, "supporter-user");
                var plan = (await r.Plans.ListAsync()).Single(p => p.Key == "supporter");
                await r.Plans.AssignAsync(id, plan.Id, null, null, null);
                return new Who(Principal(id, Roles.User), Signed(id, VerificationLevel.None));
            }
            default:
                return new Who(Principal(null, Roles.Owner), MeContext.Anonymous with { Visitor = MeVisitor.Owner });
        }
    }

    private static string Describe(FeatureGate g)
    {
        var name = g switch
        {
            FeatureGate.Allowed => "Allowed",
            FeatureGate.Preview => "Preview",
            FeatureGate.NeedsSignIn => "NeedsSignIn",
            FeatureGate.NeedsLink => "NeedsLink",
            FeatureGate.NeedsVerification => "NeedsVerification",
            FeatureGate.NeedsRole { WeakMethod: true } role => "NeedsRole:" + role.MinRank + ":weak",
            FeatureGate.NeedsRole { RoleUnknown: true } role => "NeedsRole:" + role.MinRank + ":unknown",
            FeatureGate.NeedsRole role => "NeedsRole:" + role.MinRank,
            FeatureGate.NeedsPlan p => "NeedsPlan:" + p.PlanName,
            FeatureGate.Hidden => "Hidden",
            _ => "?",
        };
        return g.AlsoPlanName is { } also ? name + "+" + also : name;
    }

    public static IEnumerable<object[]> Matrix() =>
        [
            // The audience strings that existed before the grammar keep their exact answers.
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
            // The level table of section 6.2, row by row.
            ["guest", "preview", "Preview"],
            ["guest", "verified", "NeedsSignIn"],
            ["guest", "officer", "NeedsSignIn"],
            ["free", "preview", "Allowed"],
            ["free", "verified", "NeedsLink"],
            ["free", "officer", "NeedsLink"],
            ["linked", "everyone", "Allowed"],
            ["linked", "signed-in", "Allowed"],
            ["linked", "verified", "NeedsVerification"],
            ["linked", "officer", "NeedsVerification"],
            ["linked", "owner", "Hidden"],
            ["verified", "everyone", "Allowed"],
            ["verified", "preview", "Allowed"],
            ["verified", "signed-in", "Allowed"],
            ["verified", "verified", "Allowed"],
            ["verified", "officer", "NeedsRole:4"],
            ["verified", "owner", "Hidden"],
            ["weak", "verified", "Allowed"],
            ["weak", "officer", "NeedsRole:4:weak"],
            ["unknown-role", "officer", "NeedsRole:4:unknown"],
            ["officer", "everyone", "Allowed"],
            ["officer", "signed-in", "Allowed"],
            ["officer", "verified", "Allowed"],
            ["officer", "officer", "Allowed"],
            ["officer", "owner", "Hidden"],
            ["officer", "off", "Hidden"],
            ["owner", "preview", "Allowed"],
            ["owner", "verified", "Allowed"],
            ["owner", "officer", "Allowed"],
            // A plan suffix means "or a user on that plan": holders pass, others see the level's notice plus "Or get the plan".
            ["supporter", "verified|plan:supporter", "Allowed"],
            ["supporter", "officer|plan:supporter", "Allowed"],
            ["supporter", "preview|plan:supporter", "Allowed"],
            ["free", "verified|plan:supporter", "NeedsLink+Supporter"],
            ["linked", "verified|plan:supporter", "NeedsVerification+Supporter"],
            ["verified", "verified|plan:supporter", "Allowed"],
            ["verified", "officer|plan:supporter", "NeedsRole:4+Supporter"],
            ["officer", "officer|plan:supporter", "Allowed"],
            ["guest", "verified|plan:supporter", "NeedsSignIn"],
            ["guest", "signed-in|plan:supporter", "NeedsSignIn"],
            ["guest", "preview|plan:supporter", "Preview"],
            ["free", "signed-in|plan:supporter", "Allowed"],
            ["owner", "verified|plan:supporter", "Allowed"],
        ];

    [Theory]
    [MemberData(nameof(Matrix))]
    public async Task Gate_for_visitor_and_audience(string visitor, string audience, string expected)
    {
        using var r = NewRig();
        // preview is only allowed on a previewable key; every other row can use any key.
        await r.Store.SaveAsync("player.lookup", audience);
        var who = await VisitorAsync(r, visitor);
        var access = r.For(who);

        Assert.Equal(expected, Describe(await access.GateAsync("player.lookup")));
        Assert.Equal(expected, Describe(await access.GateForAsync("player.lookup", who.Me)));
        Assert.Equal(expected == "Allowed", await access.CanAsync("player.lookup"));
        Assert.Equal(expected is "Allowed" or "Preview", await access.CanOpenAsync("player.lookup"));
        Assert.Equal(expected == "Preview", await access.IsPreviewAsync("player.lookup"));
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
        Assert.Equal("signed-in", all["player.shield-burn"]);
        Assert.Equal("signed-in", all["alliance.shield-burn"]);
        Assert.Equal("signed-in", all["kvk.shield-status"]);
        Assert.Equal("signed-in", all["advisor.use"]);
        Assert.Equal(FeatureCatalog.All.Select(f => f.Key).Order(), all.Keys.Order());
    }

    [Fact]
    public void Catalog_metadata_follows_the_spec()
    {
        var previewable = FeatureCatalog.All.Where(f => f.Previewable).Select(f => f.Key).Order().ToList();
        Assert.Equal(
            new[] { "alliance.lookup", "events.signups", "giftcodes.list", "kingdom.browse-other", "kvk.matchups", "player.lookup" }.Order(),
            previewable
        );
        Assert.Equal(FeatureSensitivity.Location, FeatureCatalog.Find("player.location")!.Sensitivity);
        Assert.Equal(
            new[] { "alliance.shield-burn", "kvk.shield-status", "player.shield-burn" },
            FeatureCatalog.All.Where(f => f.Sensitivity == FeatureSensitivity.ShieldBurn).Select(f => f.Key).Order()
        );
        Assert.All(FeatureCatalog.All, f => Assert.True(FeatureAudience.TryParse(f.Audience, out _), f.Key));
        Assert.All(FeatureCatalog.All, f => Assert.Contains(f.Group, new[] { "Intel", "KvK", "Alliance", "Tools", "Account", "Site" }));
        Assert.Equal(120, Audiences.MaxLength);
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

    [Fact]
    public async Task A_deleted_plan_suffix_is_ignored_and_the_level_still_applies()
    {
        using var r = NewRig();
        await r.Plans.SaveAsync(new Plan(0, "gold", "Gold", null, 5, 100, 20, false, true));
        await r.Store.SaveAsync("player.lookup", "verified|plan:gold");
        Assert.True(await r.Plans.DeleteAsync((await r.Plans.ListAsync()).Single(p => p.Key == "gold").Id));

        Assert.Equal("NeedsLink", Describe(await r.For(await VisitorAsync(r, "free")).GateAsync("player.lookup")));
        Assert.Equal("Allowed", Describe(await r.For(await VisitorAsync(r, "verified")).GateAsync("player.lookup")));
    }

    [Fact]
    public async Task A_stored_audience_that_cannot_be_read_is_owner_only()
    {
        using var r = NewRig();
        await r.F.Services.GetRequiredService<IMySqlDb>()
            .ExecuteAsync(
                "INSERT INTO feature_access (feature_key, audience, updated_utc) VALUES ('player.lookup', 'bogus|plan:', UTC_TIMESTAMP(6)) "
                    + "ON DUPLICATE KEY UPDATE audience = VALUES(audience)"
            );
        // A new store reads the row (the factory's own store may already have cached the old value).
        var store = new FeatureAccessStore(r.F.Services.GetRequiredService<IMySqlDb>(), r.Plans, TimeProvider.System);
        Assert.Equal("bogus|plan:", (await store.GetAllAsync())["player.lookup"]);
        var who = await VisitorAsync(r, "free");
        var owner = await VisitorAsync(r, "owner");
        var asFree = new AccessService(store, new CurrentVisitor(who.Principal, r.Plans), r.Plans, new StubMe(who.Me, r.RealMe), r.Settings);
        var asOwner = new AccessService(store, new CurrentVisitor(owner.Principal, r.Plans), r.Plans, new StubMe(owner.Me, r.RealMe), r.Settings);
        Assert.Equal("Hidden", Describe(await asFree.GateAsync("player.lookup")));
        Assert.Equal("Allowed", Describe(await asOwner.GateAsync("player.lookup")));
    }

    [Theory]
    [InlineData("everyone ")]
    [InlineData("Everyone")]
    [InlineData("plan:")]
    [InlineData("plan:nope")]
    [InlineData("plan:free:x")]
    [InlineData("")]
    [InlineData("anyone")]
    [InlineData("off|plan:supporter")]
    [InlineData("owner|plan:supporter")]
    [InlineData("verified|plan:nope")]
    [InlineData("verified|plan:")]
    [InlineData("verified|supporter")]
    [InlineData("verified|plan:supporter|plan:supporter")]
    [InlineData("verified |plan:supporter")]
    [InlineData("|plan:supporter")]
    public async Task Save_rejects_invalid_audience(string audience)
    {
        using var r = NewRig();
        await Assert.ThrowsAsync<FeatureAccessException>(() => r.Store.SaveAsync("player.lookup", audience));
        Assert.Equal("everyone", (await r.Store.GetAllAsync())["player.lookup"]);
    }

    [Fact]
    public async Task Preview_is_only_accepted_on_a_previewable_key()
    {
        using var r = NewRig();
        await Assert.ThrowsAsync<FeatureAccessException>(() => r.Store.SaveAsync("player.compare", "preview"));
        await Assert.ThrowsAsync<FeatureAccessException>(() => r.Store.SaveAsync("player.compare", "preview|plan:supporter"));
        await r.Store.SaveAsync("player.lookup", "preview");
        await r.Store.SaveAsync("kingdom.browse-other", "preview|plan:supporter");
        Assert.Equal("preview", (await r.Store.GetAllAsync())["player.lookup"]);
        Assert.Equal("everyone", (await r.Store.GetAllAsync())["player.compare"]);
    }

    [Theory]
    [InlineData("officer")]
    [InlineData("verified")]
    [InlineData("signed-in|plan:supporter")]
    [InlineData("verified|plan:supporter")]
    [InlineData("officer|plan:free")]
    [InlineData("plan:supporter")]
    public async Task Save_accepts_each_form_of_the_grammar(string audience)
    {
        using var r = NewRig();
        await r.Store.SaveAsync("player.compare", audience);
        Assert.Equal(audience, (await r.Store.GetAllAsync())["player.compare"]);
    }

    [Fact]
    public async Task Bulk_save_gives_every_shield_key_one_audience_and_saves_nothing_on_error()
    {
        using var r = NewRig();
        var keys = FeatureCatalog.All.Where(f => f.Sensitivity == FeatureSensitivity.ShieldBurn).Select(f => f.Key).ToList();
        await Assert.ThrowsAsync<FeatureAccessException>(() => r.Store.SaveManyAsync(keys, "preview"));
        Assert.All(keys, k => Assert.Equal("signed-in", r.Store.GetAllAsync().Result[k]));

        await r.Store.SaveManyAsync(keys, "verified|plan:supporter");
        Assert.All(keys, k => Assert.Equal("verified|plan:supporter", r.Store.GetAllAsync().Result[k]));
    }

    [Fact]
    public async Task The_audience_column_holds_the_longest_audience()
    {
        using var r = NewRig();
        // A 30-character plan key is the longest the plan service allows; the column must hold it and report its widened size.
        await r.Plans.SaveAsync(new Plan(0, new string('a', 30), "Long", null, 5, 100, 20, false, true));
        var audience = "officer|plan:" + new string('a', 30);
        await r.Store.SaveAsync("player.compare", audience);
        Assert.Equal(audience, (await r.Store.GetAllAsync())["player.compare"]);
        Assert.Equal(120, await r.F.Services.GetRequiredService<IMySqlDb>()
            .ExecuteScalarAsync<int>("SELECT CHARACTER_MAXIMUM_LENGTH FROM information_schema.columns WHERE table_schema = DATABASE() AND table_name = 'feature_access' AND column_name = 'audience'"));
    }
}
