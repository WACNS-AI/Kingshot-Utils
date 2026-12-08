using System.Net;
using System.Text.Json;
using System.Xml.Linq;
using Kingshot_Utils.Data;
using Kingshot_Utils.Features.Eligibility;
using Kingshot_Utils.Features.Me;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Eligibility;

/// <summary>The eligibility rule (S1-4): the seed, every reason, the unknown-data policy, the ladder text, the admin page and the old settings as fallback.</summary>
public sealed class EligibilityTests : IDisposable
{
    private const string Mine = "930000001";
    private const string Other = "930000002";

    private readonly SiteFactory _f = TestSignInStartupFilter.UseTestSignIn(new SiteFactory());

    public void Dispose() => _f.Dispose();

    private IEligibility Eligibility => _f.Services.GetRequiredService<IEligibility>();
    private EligibilityRuleStore Rules => _f.Services.GetRequiredService<EligibilityRuleStore>();
    private IMySqlDb Db => _f.Services.GetRequiredService<IMySqlDb>();

    private static MeContext Me(
        VerificationLevel level,
        string? method = null,
        int? kid = 1241,
        long? aid = 77,
        string tag = "AAA",
        AllianceRole role = AllianceRole.Unknown,
        bool linked = true
    ) =>
        MeContext.Anonymous with
        {
            Visitor = MeVisitor.User,
            UserId = 1,
            Level = level,
            VerificationMethod = method,
            Governor = linked ? new MeGovernor(Mine, null, "Ada", null, kid, null, null, false, null) : null,
            Kingdom = kid is { } k ? new MeKingdom(k, k, false, false) : null,
            Alliance = aid is null ? null : new MeAlliance(aid, kid ?? 0, tag, "Alpha"),
            Role = role,
        };

    private static MeContext Linked => Me(VerificationLevel.Linked);

    private static MeContext Verified(string method = VerificationMethods.Claim, AllianceRole role = AllianceRole.R4) => Me(VerificationLevel.Verified, method, role: role);

    private Task<EligibilityDecision> AskAsync(string action, MeContext me, string? target = null, GovernorFacts? facts = null) =>
        Eligibility.EvaluateForAsync(new EligibilityRequest(action, target, facts), me);

    private async Task SetSiteAsync(Func<SiteSettings, SiteSettings> change)
    {
        var settings = _f.Services.GetRequiredService<ISiteSettingsService>();
        await settings.SaveAsync(change(await settings.GetAsync()));
    }

    private async Task SaveRuleAsync(string key, Func<EligibilityRule, EligibilityRule> change)
    {
        var rule = (await Rules.GetAsync(key))!;
        Assert.Equal(RuleSaveResult.Saved, (await Rules.SaveAsync(change(rule))).Result);
    }

    // ---- The seed ----

    [Fact]
    public async Task Seeds_the_seven_rules_with_the_spec_defaults_and_seeding_again_changes_nothing()
    {
        var list = await Rules.ListAsync();
        Assert.Equal(EligibilityActions.Seeded, list.Select(r => r.ActionKey).ToList());
        var claim = list.Single(r => r.ActionKey == EligibilityActions.GiftCodesClaimAll);
        Assert.Equal(("verified", true, "verified", "anyone", (int?)null, "deny"), (claim.MinLevel, claim.OwnOnly, claim.OtherMinLevel, claim.Scope, claim.MinRole, claim.OnUnknown));
        var redeem = list.Single(r => r.ActionKey == EligibilityActions.GiftCodesRedeemNow);
        Assert.Equal(("linked", true, "verified"), (redeem.MinLevel, redeem.OwnOnly, redeem.OtherMinLevel));
        var manage = list.Single(r => r.ActionKey == EligibilityActions.SignupsManage);
        Assert.Equal(("my-alliance", 4, "deny"), (manage.Scope, manage.MinRole, manage.OnUnknown));
        // Today's behaviour: anyone may register, sign-ups follow the old setting (home alliances by default).
        Assert.Equal("anyone", list.Single(r => r.ActionKey == EligibilityActions.GiftCodesRegister).Scope);
        Assert.Equal("home-alliances", list.Single(r => r.ActionKey == EligibilityActions.SignupsJoin).Scope);

        await Rules.EnsureSeededAsync();
        Assert.Equal(7, await Db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM eligibility_rules"));
    }

    [Fact]
    public async Task A_saved_row_is_never_overwritten_by_the_seed()
    {
        await SaveRuleAsync(EligibilityActions.GiftCodesClaimAll, r => r with { MinLevel = "linked" });
        // A second node starting up seeds again (a fresh store has not seeded yet).
        var other = new EligibilityRuleStore(Db, _f.Services.GetRequiredService<Kingshot_Utils.Localization.SafeSiteSettings>(), _f.Services.GetRequiredService<ISettings>(), _f.Services.GetRequiredService<Kingshot_Utils.DomainEvents.IDomainEventPublisher>(), TimeProvider.System);
        await other.EnsureSeededAsync();
        Assert.Equal("linked", (await other.GetAsync(EligibilityActions.GiftCodesClaimAll))!.MinLevel);
    }

    [Fact]
    public async Task The_two_gate_rows_follow_the_old_settings_until_the_owner_saves_them()
    {
        Assert.Equal("anyone", (await Rules.GetAsync(EligibilityActions.GiftCodesRegister))!.Scope);
        await SetSiteAsync(s => s with { HomeKingdomId = 1241, GiftRedeemWhoMayRegister = GiftRedeemAudience.HomeAlliance, GiftRedeemAllianceTags = ["AAA", "bbb"] });
        var rule = (await Rules.GetAsync(EligibilityActions.GiftCodesRegister))!;
        Assert.Equal(("home-alliances", "AAA,bbb", true), (rule.Scope, rule.ScopeAlliances, rule.LegacyScope));
        Assert.True((await AskAsync(EligibilityActions.GiftCodesRegister, Linked, Other, Facts(1241, "AAA"))).Allowed);
        Assert.False((await AskAsync(EligibilityActions.GiftCodesRegister, Linked, Other, Facts(1241, "ZZZ"))).Allowed);

        // Saving on the Eligibility page makes the row the source: the old setting stops applying.
        await SaveRuleAsync(EligibilityActions.GiftCodesRegister, r => r with { Scope = "anyone", ScopeAlliances = null });
        var saved = (await Rules.GetAsync(EligibilityActions.GiftCodesRegister))!;
        Assert.False(saved.LegacyScope);
        await SetSiteAsync(s => s with { GiftRedeemWhoMayRegister = GiftRedeemAudience.HomeKingdom });
        Assert.Equal("anyone", (await Rules.GetAsync(EligibilityActions.GiftCodesRegister))!.Scope);
    }

    private static GovernorFacts Facts(int? kid, string? tag, long? aid = 77) => new(true, kid, aid, tag, false);

    // ---- Level, ownership and the next step ----

    [Fact]
    public async Task Claim_all_walks_the_ladder_signed_out_then_unlinked_then_linked_then_verified()
    {
        var signedOut = await AskAsync(EligibilityActions.GiftCodesClaimAll, MeContext.Anonymous);
        Assert.Equal((EligibilityReason.SignedOut, EligibilityStep.SignIn), (signedOut.Reasons.Single(), signedOut.NextStep));

        var unlinked = await AskAsync(EligibilityActions.GiftCodesClaimAll, Me(VerificationLevel.None, linked: false));
        Assert.Equal((EligibilityReason.NoGovernorLinked, EligibilityStep.Link), (unlinked.Reasons.Single(), unlinked.NextStep));

        var linked = await AskAsync(EligibilityActions.GiftCodesClaimAll, Linked);
        Assert.Equal((EligibilityReason.NotVerified, EligibilityStep.Verify), (linked.Reasons.Single(), linked.NextStep));
        Assert.Equal(Mine, linked.GovernorId);

        var verified = await AskAsync(EligibilityActions.GiftCodesClaimAll, Verified());
        Assert.True(verified.Allowed);
        Assert.Empty(verified.Reasons);
        Assert.Equal(EligibilityStep.None, verified.NextStep);
    }

    [Fact]
    public async Task Redeem_now_needs_only_a_linked_player_and_only_for_their_own_id()
    {
        Assert.True((await AskAsync(EligibilityActions.GiftCodesRedeemNow, Linked)).Allowed);
        Assert.True((await AskAsync(EligibilityActions.GiftCodesRedeemNow, Linked, Mine)).Allowed);

        var typed = await AskAsync(EligibilityActions.GiftCodesRedeemNow, Linked, Other);
        Assert.Equal([EligibilityReason.NotVerified, EligibilityReason.NotYourGovernor], typed.Reasons); // fix this first: verification, then the ID
        Assert.Equal(EligibilityStep.Verify, typed.NextStep);
        Assert.Equal(Other, typed.GovernorId);

        var anon = await AskAsync(EligibilityActions.GiftCodesRedeemNow, MeContext.Anonymous);
        Assert.Equal(EligibilityReason.SignedOut, anon.First);
    }

    [Fact]
    public async Task A_rule_that_is_off_or_missing_refuses_everyone()
    {
        await SaveRuleAsync(EligibilityActions.GiftCodesAutoRedeem, r => r with { Enabled = false });
        var off = await AskAsync(EligibilityActions.GiftCodesAutoRedeem, Verified());
        Assert.Equal((EligibilityReason.ActionOff, EligibilityStep.None), (off.Reasons.Single(), off.NextStep));

        var unknown = await AskAsync("nope.not-an-action", Verified());
        Assert.Equal(EligibilityReason.ActionOff, unknown.First);
    }

    // ---- Scope and unknown data ----

    [Fact]
    public async Task Home_kingdom_scope_refuses_another_kingdom_and_allows_unverified_when_the_data_is_unknown()
    {
        await SetSiteAsync(s => s with { HomeKingdomId = 1241 });
        await SaveRuleAsync(EligibilityActions.GiftCodesRegister, r => r with { Scope = "home-kingdom" });

        var away = await AskAsync(EligibilityActions.GiftCodesRegister, MeContext.Anonymous, Other, Facts(999, "AAA"));
        Assert.Equal((EligibilityReason.OutOfScopeKingdom, 1241), (away.Reasons.Single(), away.ScopeKid));
        Assert.Equal(1241, away.ArgFor(EligibilityReason.OutOfScopeKingdom));

        var home = await AskAsync(EligibilityActions.GiftCodesRegister, MeContext.Anonymous, Other, Facts(1241, null));
        Assert.True(home.Allowed);
        Assert.False(home.Unverified);

        // MightPulse down and no stored copy: allowed, marked unverified.
        var blind = await AskAsync(EligibilityActions.GiftCodesRegister, MeContext.Anonymous, Other);
        Assert.True(blind.Allowed);
        Assert.True(blind.Unverified);

        await SaveRuleAsync(EligibilityActions.GiftCodesRegister, r => r with { OnUnknown = "deny" });
        var denied = await AskAsync(EligibilityActions.GiftCodesRegister, MeContext.Anonymous, Other);
        Assert.Equal((EligibilityReason.DataUnknownDenied, EligibilityStep.None), (denied.Reasons.Single(), denied.NextStep));
    }

    [Fact]
    public async Task No_home_kingdom_means_everyone_and_home_alliances_use_the_home_tag_plus_the_extra_tags()
    {
        await SaveRuleAsync(EligibilityActions.SignupsJoin, r => r with { Scope = "home-alliances", ScopeAlliances = "BBB" });
        Assert.True((await AskAsync(EligibilityActions.SignupsJoin, MeContext.Anonymous, Other, Facts(5, "ZZZ"))).Allowed); // no home kingdom set

        await SetSiteAsync(s => s with { HomeKingdomId = 1241, HomeAllianceTag = "AAA" });
        Assert.True((await AskAsync(EligibilityActions.SignupsJoin, MeContext.Anonymous, Other, Facts(1241, "aaa"))).Allowed);
        Assert.True((await AskAsync(EligibilityActions.SignupsJoin, MeContext.Anonymous, Other, Facts(1241, "BBB"))).Allowed);
        var outside = await AskAsync(EligibilityActions.SignupsJoin, MeContext.Anonymous, Other, Facts(1241, "ZZZ"));
        Assert.Equal([EligibilityReason.OutOfScopeAlliance], outside.Reasons);
        Assert.Equal([EligibilityReason.OutOfScopeAlliance], (await AskAsync(EligibilityActions.SignupsJoin, MeContext.Anonymous, Other, Facts(1241, null))).Reasons);
        Assert.Equal([EligibilityReason.OutOfScopeKingdom], (await AskAsync(EligibilityActions.SignupsJoin, MeContext.Anonymous, Other, Facts(7, "AAA"))).Reasons);

        await SaveRuleAsync(EligibilityActions.SignupsJoin, r => r with { ScopeAlliances = null });
        await SetSiteAsync(s => s with { HomeAllianceTag = null });
        Assert.True((await AskAsync(EligibilityActions.SignupsJoin, MeContext.Anonymous, Other, Facts(1241, "ZZZ"))).Allowed); // no tags: the whole kingdom
    }

    [Fact]
    public async Task A_player_the_caller_could_not_find_is_refused_and_an_opted_out_player_is_not()
    {
        await SetSiteAsync(s => s with { HomeKingdomId = 1241 });
        await SaveRuleAsync(EligibilityActions.GiftCodesRegister, r => r with { Scope = "home-kingdom" });

        var missing = await AskAsync(EligibilityActions.GiftCodesRegister, MeContext.Anonymous, Other, new GovernorFacts(false, null, null, null, false));
        Assert.Equal([EligibilityReason.GovernorNotFound], missing.Reasons);

        var optedOut = await AskAsync(EligibilityActions.GiftCodesRegister, MeContext.Anonymous, Other, new GovernorFacts(true, null, null, null, true));
        Assert.True(optedOut.Allowed);
        Assert.True(optedOut.Unverified);
    }

    [Fact]
    public async Task The_scope_reads_the_stored_copy_when_the_caller_passes_no_facts()
    {
        await SetSiteAsync(s => s with { HomeKingdomId = 1241 });
        await SaveRuleAsync(EligibilityActions.GiftCodesRegister, r => r with { Scope = "home-kingdom" });
        var json = JsonSerializer.Serialize(new PlayerDto { Uid = 5, GovernorId = long.Parse(Other), Player = new PlayerBaseDto { Uid = 5, NickName = "Bob", Kid = 999 } }, MightPulseJson.Options);
        await Db.ExecuteAsync(
            "INSERT INTO stored_resources (resource_key, kind, payload, status, fetched_utc, data_age_seconds) VALUES (@key, 'player', @json, 'Ok', UTC_TIMESTAMP(6), 0)",
            new { key = "player:governor:" + Other, json }
        );
        try
        {
            Assert.Equal([EligibilityReason.OutOfScopeKingdom], (await AskAsync(EligibilityActions.GiftCodesRegister, MeContext.Anonymous, Other)).Reasons);
        }
        finally
        {
            await Db.ExecuteAsync("DELETE FROM stored_resources WHERE resource_key = @key", new { key = "player:governor:" + Other });
        }
    }

    // ---- Officer actions: role, strength and alliance ----

    [Fact]
    public async Task Officer_actions_need_a_strong_verification_a_known_role_and_the_same_alliance()
    {
        var alliance = Facts(1241, "AAA", aid: 77);
        Assert.True((await AskAsync(EligibilityActions.SignupsManage, Verified(), null, alliance)).Allowed);

        var low = await AskAsync(EligibilityActions.SignupsManage, Verified(role: AllianceRole.R3), null, alliance);
        Assert.Equal((EligibilityReason.RoleTooLow, EligibilityStep.ContactOfficer, 4), (low.Reasons.Single(), low.NextStep, low.MinRole));
        Assert.Equal(4, low.ArgFor(EligibilityReason.RoleTooLow));

        // A screenshot alone can be edited: verified, but not strong.
        var weak = await AskAsync(EligibilityActions.SignupsManage, Verified(VerificationMethods.Screenshot), null, alliance);
        Assert.Equal([EligibilityReason.RoleTooLow], weak.Reasons);

        var unreadable = await AskAsync(EligibilityActions.SignupsManage, Verified(role: AllianceRole.Unknown), null, alliance);
        Assert.Equal([EligibilityReason.DataUnknownDenied], unreadable.Reasons);

        var elsewhere = await AskAsync(EligibilityActions.SignupsManage, Verified(), null, Facts(1241, "BBB", aid: 99));
        Assert.Equal([EligibilityReason.OutOfScopeAlliance], elsewhere.Reasons);

        var notVerified = await AskAsync(EligibilityActions.SignupsManage, Linked, null, alliance);
        Assert.Equal([EligibilityReason.NotVerified], notVerified.Reasons); // the role cannot be judged yet
    }

    // ---- Owner, background re-check and user-based Me ----

    [Fact]
    public async Task The_owner_is_always_allowed_on_any_player_but_a_switched_off_action_still_stops_them()
    {
        var owner = MeContext.Anonymous with { Visitor = MeVisitor.Owner, UserId = 1, Level = VerificationLevel.Linked, Governor = Linked.Governor };
        Assert.True((await AskAsync(EligibilityActions.GiftCodesRedeemNow, owner, Other)).Allowed); // someone else's ID, own_only rule
        Assert.True((await AskAsync(EligibilityActions.GiftCodesClaimAll, owner)).Allowed); // not verified
        await SaveRuleAsync(EligibilityActions.GiftCodesClaimAll, r => r with { Enabled = false });
        Assert.Equal(EligibilityReason.ActionOff, (await AskAsync(EligibilityActions.GiftCodesClaimAll, owner)).First);
    }

    [Fact]
    public async Task The_background_recheck_asks_only_about_the_target_not_the_registrants_identity()
    {
        await SetSiteAsync(s => s with { HomeKingdomId = 1241 });
        // The owner later demands a linked player to register; a player who registered earlier must not get stuck on that.
        await SaveRuleAsync(EligibilityActions.GiftCodesRegister, r => r with { Scope = "home-kingdom", MinLevel = "linked", OtherMinLevel = "linked" });
        var inside = await Eligibility.EvaluateTargetAsync(new EligibilityRequest(EligibilityActions.GiftCodesRegister, Other, Facts(1241, "AAA")));
        Assert.True(inside.Allowed);
        var outside = await Eligibility.EvaluateTargetAsync(new EligibilityRequest(EligibilityActions.GiftCodesRegister, Other, Facts(999, "AAA")));
        Assert.Equal([EligibilityReason.OutOfScopeKingdom], outside.Reasons);
        Assert.False((await AskAsync(EligibilityActions.GiftCodesRegister, MeContext.Anonymous, Other, Facts(1241, "AAA"))).Allowed); // the visitor path still asks
        Assert.True((await Eligibility.EvaluateTargetAsync(new EligibilityRequest(EligibilityActions.GiftCodesClaimAll, Other))).Allowed);
    }

    [Fact]
    public async Task Registering_again_to_resume_a_paused_player_asks_the_register_rule_first()
    {
        // The owner wants verified registrants; a linked but unverified user must not resume a paused player by registering again.
        await SaveRuleAsync(EligibilityActions.GiftCodesRegister, r => r with { MinLevel = "verified", OtherMinLevel = "verified" });
        await Db.ExecuteAsync(
            "INSERT INTO gift_code_players (governor_id, kid, source, paused, paused_reason, created_utc, updated_utc) VALUES (@g, 1241, 'self', TRUE, 'invalid', UTC_TIMESTAMP(6), UTC_TIMESTAMP(6))",
            new { g = Mine }
        );
        var players = _f.Services.GetRequiredService<Kingshot_Utils.Features.GiftCodes.Redeem.GiftCodePlayers>();
        long Queued() => Db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM gift_code_redemptions WHERE governor_id = @g", new { g = Mine }).GetAwaiter().GetResult();
        var queuedBefore = Queued();

        var refused = await players.RegisterSelfAsync(Mine, Linked);
        Assert.Equal(Kingshot_Utils.Features.GiftCodes.Redeem.RegisterResult.NotAllowed, refused.Result);
        Assert.True((await players.GetAsync(Mine))!.Paused);
        Assert.Equal(queuedBefore, Queued());

        var resumed = await players.RegisterSelfAsync(Mine, Verified());
        Assert.Equal(Kingshot_Utils.Features.GiftCodes.Redeem.RegisterResult.AlreadyRegistered, resumed.Result);
        Assert.False((await players.GetAsync(Mine))!.Paused);
    }

    [Fact]
    public async Task The_home_claim_check_sees_kingdom_alliance_and_role_of_the_user()
    {
        const string G = "930000077";
        var uid = await Db.ExecuteScalarAsync<long>(
            "INSERT INTO users (display_name, security_stamp, created_utc) VALUES ('ELIG claim', REPEAT('a', 32), UTC_TIMESTAMP(6)); SELECT LAST_INSERT_ID();"
        );
        var json = JsonSerializer.Serialize(
            new PlayerDto
            {
                Uid = 9,
                GovernorId = long.Parse(G),
                Player = new PlayerBaseDto { Uid = 9, NickName = "Ada", Kid = 1241, Alliance = new PlayerAllianceDto { Aid = 77, Abbr = "AAA", Rank = 4, RankLabel = "R4" } },
            },
            MightPulseJson.Options
        );
        await Db.ExecuteAsync(
            "INSERT INTO stored_resources (resource_key, kind, payload, status, fetched_utc, data_age_seconds) VALUES (@key, 'player', @json, 'Ok', UTC_TIMESTAMP(6), 0)",
            new { key = "player:governor:" + G, json }
        );
        try
        {
            await _f.Services.GetRequiredService<Kingshot_Utils.Features.Accounts.GovernorLinkStore>().LinkAsync(uid, G);
            await _f.Services.GetRequiredService<IGovernorVerification>().GrantAsync(uid, G, VerificationMethods.Claim);
            await SaveRuleAsync(EligibilityActions.GiftCodesClaimAll, r => r with { Scope = "my-alliance", MinRole = 4 });
            using var scope = _f.Services.CreateScope();
            var me = await scope.ServiceProvider.GetRequiredService<IMeAccessor>().ForUserAsync(uid);
            Assert.Equal((1241, "AAA", AllianceRole.R4), (me.Kingdom?.Kid, me.Alliance?.Tag, me.Role));
            var home = await scope.ServiceProvider.GetRequiredService<Kingshot_Utils.Features.Home.HomeClaimService>().EligibilityAsync(uid, default);
            Assert.NotEqual(Kingshot_Utils.Features.Home.ClaimCase.NotApproved, home.Case);
        }
        finally
        {
            await Db.ExecuteAsync("DELETE FROM users WHERE id = @uid", new { uid });
            await Db.ExecuteAsync("DELETE FROM stored_resources WHERE resource_key = @key", new { key = "player:governor:" + G });
        }
    }

    // ---- Saving, events and caches ----

    [Fact]
    public async Task Saving_validates_the_row_drops_the_cache_and_refuses_unknown_actions()
    {
        var rule = (await Rules.GetAsync(EligibilityActions.GiftCodesClaimAll))!;
        Assert.Equal("MinLevel", (await Rules.SaveAsync(rule with { MinLevel = "root" })).Error);
        Assert.Equal("Scope", (await Rules.SaveAsync(rule with { Scope = "everywhere" })).Error);
        Assert.Equal("MinRole", (await Rules.SaveAsync(rule with { MinRole = 9 })).Error);
        Assert.Equal("OnUnknown", (await Rules.SaveAsync(rule with { OnUnknown = "maybe" })).Error);
        Assert.Equal("Alliances", (await Rules.SaveAsync(rule with { ScopeAlliances = new string('x', 401) })).Error);
        Assert.Equal(RuleSaveResult.Missing, (await Rules.SaveAsync(rule with { ActionKey = "nope.x" })).Result);

        Assert.False((await AskAsync(EligibilityActions.GiftCodesClaimAll, Linked)).Allowed);
        await SaveRuleAsync(EligibilityActions.GiftCodesClaimAll, r => r with { MinLevel = "linked" });
        Assert.True((await AskAsync(EligibilityActions.GiftCodesClaimAll, Linked)).Allowed); // the very next question sees it
    }

    // ---- The ladder ----

    [Fact]
    public async Task The_ladder_is_described_from_the_live_rules()
    {
        var steps = await Eligibility.DescribeLadderAsync();
        Assert.Equal(["link", "verify", "officer"], steps.Select(s => s.Id).ToArray());
        Assert.Equal([EligibilityActions.GiftCodesRedeemNow], steps[0].ActionKeys);
        Assert.Equal([EligibilityActions.GiftCodesClaimAll, EligibilityActions.GiftCodesAutoRedeem], steps[1].ActionKeys);
        Assert.Equal([EligibilityActions.GiftCodesAllianceRedeem, EligibilityActions.SignupsManage], steps[2].ActionKeys);
        Assert.Equal(4, steps[2].MinRole);

        await SaveRuleAsync(EligibilityActions.GiftCodesClaimAll, r => r with { MinLevel = "linked" });
        await SaveRuleAsync(EligibilityActions.GiftCodesAutoRedeem, r => r with { Enabled = false });
        var after = await Eligibility.DescribeLadderAsync();
        Assert.Equal([EligibilityActions.GiftCodesRedeemNow, EligibilityActions.GiftCodesClaimAll], after[0].ActionKeys);
        Assert.Empty(after[1].ActionKeys);
    }

    [Fact]
    public async Task The_ladder_page_shows_text_generated_from_the_rules_and_follows_a_change()
    {
        var owner = await UserSession.SignedInAsync(_f, Kingshot_Utils.Tests.Accounts.SignInFlowTests.Id("Google", "elig-ladder", name: "Elig"));
        var html = await (await owner.GetAsync("/account")).Content.ReadAsStringAsync();
        Assert.Contains("Claim all codes at once", html);
        Assert.Contains("Auto-redeem new codes", html);
        Assert.Contains("Needs R4 or higher", html);

        await SaveRuleAsync(EligibilityActions.GiftCodesClaimAll, r => r with { Enabled = false });
        html = await (await owner.GetAsync("/account")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("Claim all codes at once", html);
    }

    // ---- The admin page ----

    [Fact]
    public async Task The_admin_page_lists_every_rule_previews_a_decision_and_saves_a_row()
    {
        var owner = await AdminSession.SignedInAsync(_f);
        var page = await owner.GetAsync("/admin/eligibility");
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        var html = await page.Content.ReadAsStringAsync();
        foreach (var key in EligibilityActions.Seeded)
            Assert.Contains($"data-eligibility-rule=\"{key}\"", html);
        Assert.Contains("data-eligibility-legacy", html); // register and join still follow the old settings

        var preview = await (await owner.GetAsync($"/admin/eligibility?rule={EligibilityActions.GiftCodesClaimAll}&as=visitor")).Content.ReadAsStringAsync();
        Assert.True(preview.Contains("data-eligibility-result=\"refused\"", StringComparison.Ordinal), preview[Math.Max(0, preview.IndexOf("elig-preview", StringComparison.Ordinal))..][..Math.Min(2500, preview.Length)]);
        Assert.Contains("data-reason=\"SignedOut\"", preview);
        Assert.Contains("data-eligibility-next=\"SignIn\"", preview);

        var save = await owner.PostFormAsync(
            "/admin/eligibility",
            "/admin/eligibility/save",
            new Dictionary<string, string>
            {
                ["actionKey"] = EligibilityActions.GiftCodesClaimAll,
                ["enabled"] = "true",
                ["ownOnly"] = "true",
                ["minLevel"] = "linked",
                ["otherMinLevel"] = "verified",
                ["scope"] = "anyone",
                ["onUnknown"] = "deny",
                ["alliances"] = "",
            }
        );
        Assert.Equal(HttpStatusCode.Redirect, save.StatusCode);
        Assert.Equal("linked", (await Rules.GetAsync(EligibilityActions.GiftCodesClaimAll))!.MinLevel);

        var bad = await owner.PostFormAsync(
            "/admin/eligibility",
            "/admin/eligibility/save",
            new Dictionary<string, string> { ["actionKey"] = EligibilityActions.GiftCodesClaimAll, ["enabled"] = "true", ["minLevel"] = "root", ["otherMinLevel"] = "none", ["scope"] = "anyone", ["onUnknown"] = "deny" }
        );
        Assert.Equal(HttpStatusCode.OK, bad.StatusCode);
        Assert.Contains("data-admin-error=\"MinLevel\"", await bad.Content.ReadAsStringAsync());
        Assert.Equal("linked", (await Rules.GetAsync(EligibilityActions.GiftCodesClaimAll))!.MinLevel);
    }

    [Fact]
    public async Task The_admin_page_is_closed_to_an_anonymous_visitor()
    {
        using var client = _f.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var res = await client.GetAsync("/admin/eligibility");
        Assert.NotEqual(HttpStatusCode.OK, res.StatusCode);
    }
}

/// <summary>The words of the eligibility rule exist in both languages (no database needed).</summary>
public sealed class EligibilityResourceTests
{

    private static HashSet<string> ResxKeys(string file)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "Kingshot-Utils", "Resources")))
            dir = dir.Parent;
        return XDocument.Load(Path.Combine(dir!.FullName, "Kingshot-Utils", "Resources", file)).Root!.Elements("data").Select(e => (string)e.Attribute("name")!).ToHashSet(StringComparer.Ordinal);
    }

    [Fact]
    public void Every_reason_and_every_seeded_action_has_English_and_Arabic_text()
    {
        var keys = Enum.GetNames<EligibilityReason>().Select(n => "Eligibility.Reason." + n).Concat(EligibilityActions.Seeded.Select(a => "Eligibility.Action." + a)).ToList();
        foreach (var file in new[] { "SharedResource.resx", "SharedResource.ar.resx" })
        {
            var have = ResxKeys(file);
            Assert.Empty(keys.Where(k => !have.Contains(k)));
        }
    }
}
