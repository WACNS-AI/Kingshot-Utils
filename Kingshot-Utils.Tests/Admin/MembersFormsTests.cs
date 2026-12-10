using Kingshot_Utils.Features.Plans;
using System.Net;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.SitePages;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Admin;

/// <summary>
/// The owner's members and access pages (users, claims, plans, access, providers, removals): every form is read from the
/// rendered page, posted the way a browser would with real values, and the saved result is checked. A renamed or dropped
/// field would save nothing, and these tests fail on it. The field names are pinned too, so the markup can change but not
/// what it posts.
/// </summary>
public class MembersFormsTests
{
    private const string Token = "__RequestVerificationToken";
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, .. new byte[64]];

    private static async Task<long> AddUserAsync(SiteFactory f, string key, string name)
    {
        var outcome = await f
            .Services.GetRequiredService<AccountService>()
            .SignInExternalAsync(new ExternalIdentity("Google", key, name, null, false, null));
        return ((SignInOutcome.Created)outcome).User.Id;
    }

    private static async Task<string> PageAsync(AdminSession owner, string url) =>
        await (await owner.GetAsync(url)).Content.ReadAsStringAsync();

    private static string Loc(HttpResponseMessage res) => res.Headers.Location!.OriginalString;

    // ---- Users ----

    [Fact]
    public async Task Users_page_forms_keep_their_fields_and_save_what_is_posted()
    {
        using var f = new SiteFactory();
        var uid = await AddUserAsync(f, "a", "Aldric Stone");
        var plans = f.Services.GetRequiredService<PlanService>();
        var supporter = (await plans.ListAsync()).Single(p => p.Key == "supporter");
        var owner = await AdminSession.SignedInAsync(f);
        const string url = "/admin/users?q=Aldric";

        var html = await PageAsync(owner, url);
        var search = RenderedForm.One(html, "/admin/users");
        Assert.Equal("get", search.Method);
        Assert.Equal(["q"], search.Names);
        Assert.Equal("Aldric", search.ValueOf("q"));
        Assert.Equal([Token, "banned", "page", "q"], RenderedForm.One(html, $"/admin/users/{uid}/ban").Names);
        Assert.Equal([Token, "endDate", "note", "page", "planId", "q"], RenderedForm.One(html, $"/admin/users/{uid}/plan").Names);
        Assert.Equal([Token, "confirm", "page", "q"], RenderedForm.One(html, $"/admin/users/{uid}/owner").Names);
        Assert.Equal([Token, "page", "q"], RenderedForm.One(html, $"/admin/users/{uid}/delete").Names);
        Assert.Empty(RenderedForm.With(html, $"/admin/users/{uid}/plan/end")); // no plan yet

        // Assign a plan with an end date and a note: the form's own hidden fields carry the search back.
        var assign = await RenderedForm
            .One(html, $"/admin/users/{uid}/plan")
            .SubmitAsync(
                owner,
                url,
                new Dictionary<string, string?>
                {
                    ["planId"] = supporter.Id.ToString(),
                    ["endDate"] = "2099-01-31",
                    ["note"] = "gift",
                }
            );
        Assert.Equal("/admin/users?q=Aldric&done=planned", Loc(assign));
        var assignment = (await plans.AssignmentFor(uid))!;
        Assert.Equal(supporter.Id, assignment.PlanId);
        Assert.Equal(new DateTime(2099, 2, 1, 0, 0, 0, DateTimeKind.Utc), assignment.EndsUtc);
        Assert.Equal("gift", assignment.Note);

        // With a plan, the page offers to end it.
        html = await PageAsync(owner, url);
        Assert.Equal([Token, "page", "q"], RenderedForm.One(html, $"/admin/users/{uid}/plan/end").Names);
        Assert.True(RenderedForm.One(html, $"/admin/users/{uid}/plan/end").InsideConfirm, "ending a plan must ask first");
        var end = await RenderedForm.One(html, $"/admin/users/{uid}/plan/end").SubmitAsync(owner, url);
        Assert.Equal("/admin/users?q=Aldric&done=planended", Loc(end));
        Assert.Equal("free", (await plans.EffectiveFor(uid)).Key);

        // Ban, then the same button unbans.
        var accounts = f.Services.GetRequiredService<AccountService>();
        var ban = RenderedForm.One(await PageAsync(owner, url), $"/admin/users/{uid}/ban");
        Assert.Equal("true", ban.ValueOf("banned"));
        Assert.True(ban.InsideConfirm, "ban must ask first");
        Assert.Equal("/admin/users?q=Aldric&done=banned", Loc(await ban.SubmitAsync(owner, url)));
        Assert.NotNull((await accounts.GetAsync(uid))!.BannedUtc);
        var unban = RenderedForm.One(await PageAsync(owner, url), $"/admin/users/{uid}/ban");
        Assert.Equal("false", unban.ValueOf("banned"));
        Assert.Equal("/admin/users?q=Aldric&done=unbanned", Loc(await unban.SubmitAsync(owner, url)));
        Assert.Null((await accounts.GetAsync(uid))!.BannedUtc);

        // Delete.
        Assert.True(RenderedForm.One(await PageAsync(owner, url), $"/admin/users/{uid}/delete").InsideConfirm, "delete must ask first");
        var delete = await RenderedForm.One(await PageAsync(owner, url), $"/admin/users/{uid}/delete").SubmitAsync(owner, url);
        Assert.Equal("/admin/users?q=Aldric&done=deleted", Loc(delete));
        Assert.Null(await accounts.GetAsync(uid));
    }

    [Fact]
    public async Task Users_page_ownership_form_moves_ownership_with_the_typed_word()
    {
        using var f = new SiteFactory();
        var uid = await AddUserAsync(f, "b", "Brynn Vale");
        var owner = await AdminSession.SignedInAsync(f);
        const string url = "/admin/users";

        var form = RenderedForm.One(await PageAsync(owner, url), $"/admin/users/{uid}/owner");
        var wrong = await form.SubmitAsync(owner, url, new Dictionary<string, string?> { ["confirm"] = "nope" });
        Assert.Equal("/admin/users?error=confirm", Loc(wrong));
        Assert.False(await f.Services.GetRequiredService<AccountService>().IsOwnerAsync(uid));

        var right = await form.SubmitAsync(owner, url, new Dictionary<string, string?> { ["confirm"] = "TRANSFER" });
        Assert.Equal("/admin/users?done=owner", Loc(right));
        Assert.True(await f.Services.GetRequiredService<AccountService>().IsOwnerAsync(uid));
    }

    [Fact]
    public async Task Users_pager_keeps_the_search_and_walks_the_pages()
    {
        using var f = new SiteFactory();
        for (var i = 0; i < UserDirectory.PageSize + 5; i++)
            await AddUserAsync(f, "k" + i, "Kara " + i.ToString("D3"));
        var owner = await AdminSession.SignedInAsync(f);

        var first = await PageAsync(owner, "/admin/users?q=Kara");
        Assert.Contains("href=\"/admin/users?q=Kara&amp;page=2\"", first);
        Assert.Contains("rel=\"next\"", first);
        Assert.DoesNotContain("admin-user-pager", first);
        var second = await PageAsync(owner, "/admin/users?q=Kara&page=2");
        Assert.Contains("href=\"/admin/users?q=Kara\"", second);
        Assert.Contains("rel=\"prev\"", second);
        Assert.Contains("aria-current=\"page\"", second);
        // Rows carry the page they are on, so an action returns to it.
        var ban = RenderedForm.All(second).First(x => x.Action.EndsWith("/ban", StringComparison.Ordinal));
        Assert.Equal("2", ban.ValueOf("page"));
        Assert.Equal("Kara", ban.ValueOf("q"));
    }

    [Fact]
    public async Task Users_search_form_filters_the_list_by_the_term_typed()
    {
        using var f = new SiteFactory();
        await AddUserAsync(f, "s1", "Searchable Sam");
        await AddUserAsync(f, "s2", "Other Olive");
        var owner = await AdminSession.SignedInAsync(f);

        var form = RenderedForm.One(await PageAsync(owner, "/admin/users"), "/admin/users");
        Assert.Equal("get", form.Method);
        Assert.Equal("", form.ValueOf("q"));
        // A browser sends the form's controls as the query string.
        var html = await PageAsync(owner, "/admin/users?q=" + Uri.EscapeDataString("Searchable"));
        Assert.Contains("Searchable Sam", html);
        Assert.DoesNotContain("Other Olive", html);
        Assert.Equal("Searchable", RenderedForm.One(html, "/admin/users").ValueOf("q"));
    }

    // ---- Plans ----

    [Fact]
    public async Task Plans_page_forms_keep_their_fields_and_save_what_is_posted()
    {
        using var f = new SiteFactory();
        var plans = f.Services.GetRequiredService<PlanService>();
        var owner = await AdminSession.SignedInAsync(f);
        const string url = "/admin/plans";

        var html = await PageAsync(owner, url);
        string[] planFields = [Token, "displayPrice", "enabled", "isDefault", "minAge", "name", "perHour", "rank", "rateMultiplier"];
        var defaultPlan = (await plans.ListAsync()).Single(p => p.IsDefault);
        var defaultForm = RenderedForm.One(html, $"/admin/plans/{defaultPlan.Id}/save");
        Assert.Equal(planFields, defaultForm.Names);
        // The default plan can be neither hidden nor un-defaulted: its checkboxes are disabled and a hidden twin posts "true".
        Assert.Equal("true", defaultForm.ValueOf("enabled"));
        Assert.Equal("true", defaultForm.ValueOf("isDefault"));
        Assert.Empty(RenderedForm.With(html, $"/admin/plans/{defaultPlan.Id}/delete"));
        Assert.Equal(
            [Token, "displayPrice", "enabled", "isDefault", "key", "minAge", "name", "perHour", "rank", "rateMultiplier"],
            RenderedForm.One(html, "/admin/plans/add").Names
        );

        // Add a plan with every field filled.
        var add = await RenderedForm
            .One(html, "/admin/plans/add")
            .SubmitAsync(
                owner,
                url,
                new Dictionary<string, string?>
                {
                    ["key"] = "vip",
                    ["name"] = "VIP Lords",
                    ["displayPrice"] = "$5 a month",
                    ["minAge"] = "7",
                    ["perHour"] = "40",
                    ["rank"] = "9",
                    ["enabled"] = "true",
                }
            );
        Assert.Equal("/admin/plans?done=added", Loc(add));
        var vip = (await plans.ListAsync()).Single(p => p.Key == "vip");
        Assert.Equal(
            ("VIP Lords", "$5 a month", 7, 40, 9, true, false),
            (vip.Name, vip.DisplayPrice, vip.RefreshMinAgeMinutes, vip.RefreshesPerHour, vip.Rank, vip.Enabled, vip.IsDefault)
        );

        // Edit it through its own form: the rendered values are the ones just saved, and a change to each field sticks.
        html = await PageAsync(owner, url);
        var edit = RenderedForm.One(html, $"/admin/plans/{vip.Id}/save");
        Assert.Equal(planFields, edit.Names);
        Assert.Equal(
            ("VIP Lords", "$5 a month", "7", "40", "9", "true"),
            (
                edit.ValueOf("name"),
                edit.ValueOf("displayPrice"),
                edit.ValueOf("minAge"),
                edit.ValueOf("perHour"),
                edit.ValueOf("rank"),
                edit.ValueOf("enabled")
            )
        );
        var saved = await edit.SubmitAsync(
            owner,
            url,
            new Dictionary<string, string?>
            {
                ["name"] = "VIP Kings",
                ["displayPrice"] = "$8",
                ["minAge"] = "3",
                ["perHour"] = "55",
                ["rank"] = "12",
                ["enabled"] = null,
            }
        );
        Assert.Equal("/admin/plans?done=saved", Loc(saved));
        vip = (await plans.GetAsync(vip.Id))!;
        Assert.Equal(
            ("VIP Kings", "$8", 3, 55, 12, false),
            (vip.Name, vip.DisplayPrice, vip.RefreshMinAgeMinutes, vip.RefreshesPerHour, vip.Rank, vip.Enabled)
        );

        // Make it the default through the form, then the old default can be deleted.
        var makeDefault = await RenderedForm
            .One(await PageAsync(owner, url), $"/admin/plans/{vip.Id}/save")
            .SubmitAsync(owner, url, new Dictionary<string, string?> { ["enabled"] = "true", ["isDefault"] = "true" });
        Assert.Equal("/admin/plans?done=saved", Loc(makeDefault));
        Assert.Equal(vip.Id, (await plans.ListAsync()).Single(p => p.IsDefault).Id);

        // A bad value comes back as the form with what was typed, and nothing is saved.
        var bad = await RenderedForm
            .One(await PageAsync(owner, url), $"/admin/plans/{vip.Id}/save")
            .SubmitAsync(owner, url, new Dictionary<string, string?> { ["name"] = "", ["perHour"] = "77" });
        Assert.Equal(HttpStatusCode.OK, bad.StatusCode);
        var badHtml = await bad.Content.ReadAsStringAsync();
        Assert.Contains("data-admin-error=\"Name\"", badHtml);
        Assert.Equal("77", RenderedForm.One(badHtml, $"/admin/plans/{vip.Id}/save").ValueOf("perHour"));
        Assert.Equal("VIP Kings", (await plans.GetAsync(vip.Id))!.Name);

        // Delete the plan that is no longer the default.
        Assert.True(RenderedForm.One(await PageAsync(owner, url), $"/admin/plans/{defaultPlan.Id}/delete").InsideConfirm, "plan delete must ask first");
        var oldDefault = (await plans.ListAsync()).First(p => p.Id == defaultPlan.Id);
        var delete = await RenderedForm.One(await PageAsync(owner, url), $"/admin/plans/{oldDefault.Id}/delete").SubmitAsync(owner, url);
        Assert.Equal("/admin/plans?done=deleted", Loc(delete));
        Assert.Null(await plans.GetAsync(oldDefault.Id));
    }

    // ---- Access ----

    [Fact]
    public async Task Access_page_forms_keep_their_fields_and_save_what_is_posted()
    {
        using var f = new SiteFactory();
        var owner = await AdminSession.SignedInAsync(f);
        const string url = "/admin/access";

        var html = await PageAsync(owner, url);
        var featureForms = RenderedForm.With(html, "/admin/access/save");
        Assert.Equal(FeatureCatalog.All.Count, featureForms.Count);
        Assert.All(featureForms, form => Assert.Equal([Token, "alsoPlan", "featureKey", "level"], form.Names));

        var form = featureForms.Single(x => x.ValueOf("featureKey") == "kvk.matchups");
        Assert.Equal("everyone", form.ValueOf("level"));
        Assert.Equal("", form.ValueOf("alsoPlan"));
        var save = await form.SubmitAsync(owner, url, new Dictionary<string, string?> { ["level"] = "owner" });
        Assert.Equal("/admin/access?done=saved", Loc(save));
        Assert.Equal("owner", (await f.Services.GetRequiredService<FeatureAccessStore>().GetAllAsync())["kvk.matchups"]);
        // Reloaded, the select shows what was saved.
        var again = RenderedForm
            .With(await PageAsync(owner, url), "/admin/access/save")
            .Single(x => x.ValueOf("featureKey") == "kvk.matchups");
        Assert.Equal("owner", again.ValueOf("level"));

        // The site-wide sign-in switch posts the opposite of its current state.
        var signIn = RenderedForm.One(await PageAsync(owner, url), "/admin/access/sign-in");
        Assert.Equal([Token, "requireSignIn"], signIn.Names);
        Assert.True(signIn.InsideConfirm, "turning sign-in on must ask first");
        Assert.Equal("true", signIn.ValueOf("requireSignIn"));
        Assert.Equal("/admin/access?done=signin-on", Loc(await signIn.SubmitAsync(owner, url)));
        Assert.True((await f.Services.GetRequiredService<ISiteSettingsService>().GetAsync()).RequireSignIn);
        var off = RenderedForm.One(await PageAsync(owner, url), "/admin/access/sign-in");
        Assert.False(off.InsideConfirm, "turning it off is one press");
        Assert.Equal("false", off.ValueOf("requireSignIn"));
        Assert.Equal("/admin/access?done=signin-off", Loc(await off.SubmitAsync(owner, url)));
        Assert.False((await f.Services.GetRequiredService<ISiteSettingsService>().GetAsync()).RequireSignIn);
    }

    // ---- Providers ----

    [Fact]
    public async Task Providers_page_forms_keep_their_fields_and_save_what_is_posted()
    {
        using var f = new SiteFactory();
        var owner = await AdminSession.SignedInAsync(f);
        var store = f.Services.GetRequiredService<AuthProviderStore>();
        const string url = "/admin/providers";

        var html = await PageAsync(owner, url);
        Assert.Equal([Token, "clientId", "secret"], RenderedForm.One(html, "/admin/providers/Google/save").Names);
        Assert.Equal([Token, "enabled"], RenderedForm.One(html, "/admin/providers/Google/enabled").Names);

        var save = await RenderedForm
            .One(html, "/admin/providers/Google/save")
            .SubmitAsync(owner, url, new Dictionary<string, string?> { ["clientId"] = "cid-777", ["secret"] = "shh-secret-value" });
        Assert.Equal("/admin/providers?done=saved", Loc(save));
        var google = store.GetAll().Single(p => p.Provider == "Google");
        Assert.Equal(("cid-777", true, false), (google.ClientId, google.HasSecret, google.Enabled));

        html = await PageAsync(owner, url);
        Assert.Equal("cid-777", RenderedForm.One(html, "/admin/providers/Google/save").ValueOf("clientId"));
        Assert.DoesNotContain("shh-secret-value", html);
        var enable = RenderedForm.One(html, "/admin/providers/Google/enabled");
        Assert.Equal("true", enable.ValueOf("enabled"));
        Assert.Equal("/admin/providers?done=enabled", Loc(await enable.SubmitAsync(owner, url)));
        Assert.True(store.GetAll().Single(p => p.Provider == "Google").Enabled);

        var disable = RenderedForm.One(await PageAsync(owner, url), "/admin/providers/Google/enabled");
        Assert.True(disable.InsideConfirm, "turning a provider off must ask first");
        Assert.False(enable.InsideConfirm);
        Assert.Equal("false", disable.ValueOf("enabled"));
        Assert.Equal("/admin/providers?done=disabled", Loc(await disable.SubmitAsync(owner, url)));
        Assert.False(store.GetAll().Single(p => p.Provider == "Google").Enabled);
    }

    // ---- Claims ----

    [Fact]
    public async Task Claims_page_forms_keep_their_fields_and_save_what_is_posted()
    {
        using var f = new SiteFactory();
        var claimant = await AddUserAsync(f, "c1", "Claimant One");
        var claims = f.Services.GetRequiredService<GovernorClaimStore>();
        var toReject = await claims.CreateAsync("183828662", claimant, null, "mine", Png, "image/png");
        var owner = await AdminSession.SignedInAsync(f);
        const string url = "/admin/claims";

        var html = await PageAsync(owner, url);
        Assert.Equal([Token, "note"], RenderedForm.One(html, $"/admin/claims/{toReject.Id}/approve").Names);
        Assert.Equal([Token, "note"], RenderedForm.One(html, $"/admin/claims/{toReject.Id}/reject").Names);
        Assert.True(RenderedForm.One(html, $"/admin/claims/{toReject.Id}/reject").InsideConfirm, "reject must ask first");
        Assert.Equal(
            [
                "ClaimContactGovernorId",
                "ClaimMaxOpenPerAccount",
                "ClaimNoticeDays",
                "ClaimScreenshotKeepDays",
                "ClaimScreenshotMaxKb",
                "ClaimsEnabled",
                Token,
            ],
            RenderedForm.One(html, "/admin/claims/settings").Names
        );

        // Settings: every field with a real value.
        var settings = await RenderedForm
            .One(html, "/admin/claims/settings")
            .SubmitAsync(
                owner,
                url,
                new Dictionary<string, string?>
                {
                    ["ClaimsEnabled"] = "true",
                    ["ClaimContactGovernorId"] = "11122233",
                    ["ClaimScreenshotMaxKb"] = "512",
                    ["ClaimMaxOpenPerAccount"] = "3",
                    ["ClaimScreenshotKeepDays"] = "14",
                    ["ClaimNoticeDays"] = "30",
                }
            );
        Assert.Equal("/admin/claims?done=saved", Loc(settings));
        var saved = await f.Services.GetRequiredService<ISiteSettingsService>().GetAsync();
        Assert.Equal(
            (true, "11122233", 512, 3, 14, 30),
            (
                saved.ClaimsEnabled,
                saved.ClaimContactGovernorId,
                saved.ClaimScreenshotMaxKb,
                saved.ClaimMaxOpenPerAccount,
                saved.ClaimScreenshotKeepDays,
                saved.ClaimNoticeDays
            )
        );

        // The page shows what was saved, and a value out of range is refused with the typed values still in the form.
        var back = RenderedForm.One(await PageAsync(owner, url), "/admin/claims/settings");
        Assert.Equal(
            ("true", "11122233", "512", "3", "14", "30"),
            (
                back.ValueOf("ClaimsEnabled"),
                back.ValueOf("ClaimContactGovernorId"),
                back.ValueOf("ClaimScreenshotMaxKb"),
                back.ValueOf("ClaimMaxOpenPerAccount"),
                back.ValueOf("ClaimScreenshotKeepDays"),
                back.ValueOf("ClaimNoticeDays")
            )
        );
        var bad = await back.SubmitAsync(
            owner,
            url,
            new Dictionary<string, string?> { ["ClaimScreenshotMaxKb"] = "5", ["ClaimNoticeDays"] = "44" }
        );
        var badHtml = await bad.Content.ReadAsStringAsync();
        Assert.Contains("data-admin-errors=\"ClaimScreenshotMaxKb\"", badHtml);
        Assert.Equal("44", RenderedForm.One(badHtml, "/admin/claims/settings").ValueOf("ClaimNoticeDays"));
        Assert.Equal(512, (await f.Services.GetRequiredService<ISiteSettingsService>().GetAsync()).ClaimScreenshotMaxKb);

        // Reject with a reason: it is stored with the decision.
        var reject = await RenderedForm
            .One(await PageAsync(owner, url), $"/admin/claims/{toReject.Id}/reject")
            .SubmitAsync(owner, url, new Dictionary<string, string?> { ["note"] = "screenshot is blurry" });
        Assert.Equal("/admin/claims?done=rejected", Loc(reject));
        var rejected = (await claims.GetAsync(toReject.Id))!;
        Assert.Equal((GovernorClaimStatus.Rejected, "screenshot is blurry"), (rejected.Status, rejected.DecisionNote));
        Assert.Contains("screenshot is blurry", await PageAsync(owner, url));

        // Approve another one.
        var other = await AddUserAsync(f, "c2", "Claimant Two");
        var toApprove = await claims.CreateAsync("183828663", other, null, null, Png, "image/png");
        var approve = await RenderedForm.One(await PageAsync(owner, url), $"/admin/claims/{toApprove.Id}/approve").SubmitAsync(owner, url);
        Assert.Equal("/admin/claims?done=approved", Loc(approve));
        Assert.Equal(GovernorClaimStatus.Approved, (await claims.GetAsync(toApprove.Id))!.Status);
    }

    [Fact]
    public async Task Claims_settings_form_switches_claims_off_when_the_box_is_unticked()
    {
        using var f = new SiteFactory();
        var settings = f.Services.GetRequiredService<ISiteSettingsService>();
        await settings.SaveAsync((await settings.GetAsync()) with { ClaimsEnabled = true, ClaimContactGovernorId = "11122233" });
        var owner = await AdminSession.SignedInAsync(f);

        var form = RenderedForm.One(await PageAsync(owner, "/admin/claims"), "/admin/claims/settings");
        Assert.Equal("true", form.ValueOf("ClaimsEnabled"));
        var res = await form.SubmitAsync(owner, "/admin/claims", new Dictionary<string, string?> { ["ClaimsEnabled"] = null });
        Assert.Equal("/admin/claims?done=saved", Loc(res));
        Assert.False((await settings.GetAsync()).ClaimsEnabled);
    }

    [Fact]
    public async Task Access_form_keeps_a_feature_whose_plan_was_deleted_selectable_as_missing()
    {
        using var f = new SiteFactory();
        var plans = f.Services.GetRequiredService<PlanService>();
        await plans.SaveAsync(new Plan(0, "gone", "Gone", null, 5, 100, 5, false, true));
        var owner = await AdminSession.SignedInAsync(f);
        const string url = "/admin/access";
        await RenderedForm
            .With(await PageAsync(owner, url), "/admin/access/save")
            .Single(x => x.ValueOf("featureKey") == "kvk.matchups")
            .SubmitAsync(owner, url, new Dictionary<string, string?> { ["level"] = "owner", ["alsoPlan"] = "gone" });
        Assert.True(await plans.DeleteAsync((await plans.ListAsync()).Single(p => p.Key == "gone").Id));

        var html = await PageAsync(owner, url);
        var form = RenderedForm.With(html, "/admin/access/save").Single(x => x.ValueOf("featureKey") == "kvk.matchups");
        // The orphan option is selected, so pressing Save does not silently change the audience.
        Assert.Equal("owner", form.ValueOf("level"));
        Assert.Equal("gone", form.ValueOf("alsoPlan"));
        Assert.Contains("value=\"gone\" selected", html);
        Assert.Equal("plan:gone", (await f.Services.GetRequiredService<FeatureAccessStore>().GetAllAsync())["kvk.matchups"]);
    }

    // ---- Removals ----

    [Fact]
    public async Task Removals_page_forms_keep_their_fields_and_save_what_is_posted()
    {
        using var f = new SiteFactory();
        var removals = f.Services.GetRequiredService<PlayerRemovals>();
        var accept = (await removals.RequestAsync("183828662", "me@example.com", "remove me", null)).RequestId;
        var reject = (await removals.RequestAsync("183828663", null, "no thanks", null)).RequestId;
        var owner = await AdminSession.SignedInAsync(f);
        const string url = "/admin/removals";

        var html = await PageAsync(owner, url);
        // Accept and reject each carry the optional note to the requester (shown on the private status page).
        Assert.Equal([Token, "note"], RenderedForm.One(html, $"/admin/removals/{accept}/accept").Names);
        Assert.Equal([Token, "note"], RenderedForm.One(html, $"/admin/removals/{reject}/reject").Names);
        Assert.True(RenderedForm.One(html, $"/admin/removals/{accept}/accept").InsideConfirm, "accept removes a player: it must ask first");
        Assert.True(RenderedForm.One(html, $"/admin/removals/{reject}/reject").InsideConfirm, "reject must ask first");

        Assert.Equal(
            "/admin/removals?done=rejected",
            Loc(await RenderedForm.One(html, $"/admin/removals/{reject}/reject").SubmitAsync(owner, url))
        );
        Assert.Equal(
            "/admin/removals?done=accepted",
            Loc(await RenderedForm.One(html, $"/admin/removals/{accept}/accept").SubmitAsync(owner, url))
        );
        Assert.Empty(await removals.PendingAsync());
        Assert.Equal("183828662", Assert.Single(await removals.RemovedAsync()).GovernorId);

        var undo = RenderedForm.One(await PageAsync(owner, url), "/admin/removals/undo");
        Assert.Equal([Token, "governorId"], undo.Names);
        Assert.Equal("183828662", undo.ValueOf("governorId"));
        Assert.Equal("/admin/removals?done=undone", Loc(await undo.SubmitAsync(owner, url)));
        Assert.Empty(await removals.RemovedAsync());
    }

    [Fact]
    public async Task Removals_page_opt_out_rules_form_saves_the_four_settings_and_rejects_bad_values()
    {
        using var f = new SiteFactory();
        var owner = await AdminSession.SignedInAsync(f);
        var settings = f.Services.GetRequiredService<ISiteSettingsService>();
        const string url = "/admin/removals";
        const string action = "/admin/removals/settings";

        var form = RenderedForm.One(await PageAsync(owner, url), action);
        Assert.Equal([Token, "autoAccept", "board", "methods", "roster"], form.Names);
        Assert.Equal("true", form.ValueOf("autoAccept")); // default: on
        Assert.Equal(["claim", "owner", "rename-code"], form.Fields.Where(p => p.Key == "methods").Select(p => p.Value).Order().ToArray());
        Assert.Equal("mask", form.ValueOf("board"));
        Assert.Equal("mask", form.ValueOf("roster"));

        var saved = await form.SubmitAsync(
            owner,
            url,
            RenderedForm.Changes(("autoAccept", null), ("board", "drop"), ("roster", "drop"), ("methods", "screenshot"))
        );
        Assert.Equal("/admin/removals?done=saved", Loc(saved));
        var s = await settings.GetAsync();
        Assert.False(s.PrivacyAutoAcceptVerified);
        Assert.Equal(["screenshot"], s.PrivacyAutoAcceptMethods);
        Assert.Equal(("drop", "drop"), (s.PrivacySurfaceBoard, s.PrivacySurfaceRoster));

        var reloaded = RenderedForm.One(await PageAsync(owner, url), action);
        Assert.Null(reloaded.ValueOf("autoAccept"));
        Assert.Equal("drop", reloaded.ValueOf("board"));

        var bad = await RenderedForm.One(await PageAsync(owner, url), action).SubmitAsync(owner, url, RenderedForm.Changes(("methods", "telepathy")));
        Assert.Equal("/admin/removals?error=invalid", Loc(bad));
        var badMode = await RenderedForm.One(await PageAsync(owner, url), action).SubmitAsync(owner, url, RenderedForm.Changes(("board", "explode")));
        Assert.Equal("/admin/removals?error=invalid", Loc(badMode));
        Assert.Equal(["screenshot"], (await settings.GetAsync()).PrivacyAutoAcceptMethods); // nothing changed
    }

    [Fact]
    public async Task Removals_page_shows_who_opted_the_player_out()
    {
        using var f = new SiteFactory();
        var removals = f.Services.GetRequiredService<PlayerRemovals>();
        var id = (await removals.RequestAsync("183828662", null, "remove me", null)).RequestId;
        await removals.AcceptAsync(id, null, RemovalSources.Self);
        var owner = await AdminSession.SignedInAsync(f);

        var html = await PageAsync(owner, "/admin/removals");

        Assert.Contains("data-removal-source=\"self\"", html);
    }
}
