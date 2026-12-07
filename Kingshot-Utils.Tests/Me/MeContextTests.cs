using System.Security.Claims;
using System.Text.Json;
using Kingshot_Utils.Data;
using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.Me;
using Kingshot_Utils.Features.SitePages;
using Kingshot_Utils.Localization;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Me;

/// <summary>The Me context (S1-2) against the test database: levels, role parsing from the stored copy, opt-out, staleness, cache and events.</summary>
public sealed class MeContextTests : IDisposable
{
    private const string G = "920000001";

    private readonly SiteFactory _f = new();

    public void Dispose() => _f.Dispose();

    private IMySqlDb Db => _f.Services.GetRequiredService<IMySqlDb>();
    private GovernorLinkStore Links => _f.Services.GetRequiredService<GovernorLinkStore>();
    private IGovernorVerification Verification => _f.Services.GetRequiredService<IGovernorVerification>();
    private MeSnapshotCache Cache => _f.Services.GetRequiredService<MeSnapshotCache>();

    private async Task<long> UserAsync(string name)
    {
        _ = Db;
        return await Db.ExecuteScalarAsync<long>(
            "INSERT INTO users (display_name, security_stamp, created_utc) VALUES (@name, REPEAT('a', 32), UTC_TIMESTAMP(6)); SELECT LAST_INSERT_ID();",
            new { name = "ME " + name }
        );
    }

    private async Task CleanAsync(params long[] users)
    {
        foreach (var u in users)
            await Db.ExecuteAsync("DELETE FROM users WHERE id = @u", new { u });
        await Db.ExecuteAsync("DELETE FROM stored_resources WHERE resource_key LIKE 'player:governor:92%'");
        await Db.ExecuteAsync("DELETE FROM player_removals WHERE governor_id LIKE '92%'");
    }

    private static string PlayerJson(string? label, int? rank, string tag = "TAG", int kid = 2585) =>
        JsonSerializer.Serialize(
            new PlayerDto
            {
                Uid = 555,
                GovernorId = long.Parse(G),
                Player = new PlayerBaseDto
                {
                    Uid = 555,
                    NickName = "Ada",
                    Kid = kid,
                    Power = 12345,
                    TownCenterLevel = 30,
                    Alliance = new PlayerAllianceDto
                    {
                        Aid = 77,
                        Abbr = tag,
                        Name = "Tag Alliance",
                        Rank = rank,
                        RankLabel = label,
                    },
                },
            },
            MightPulseJson.Options
        );

    private Task StoreAsync(string json, int ageSeconds = 0, DateTime? fetched = null) =>
        Db.ExecuteAsync(
            """
            INSERT INTO stored_resources (resource_key, kind, payload, status, fetched_utc, data_age_seconds)
            VALUES (@key, 'player', @json, 'Ok', @fetched, @age)
            ON DUPLICATE KEY UPDATE payload = VALUES(payload), status = 'Ok', fetched_utc = VALUES(fetched_utc), data_age_seconds = VALUES(data_age_seconds)
            """,
            new
            {
                key = "player:governor:" + G,
                json,
                fetched = fetched ?? DateTime.UtcNow,
                age = ageSeconds,
            }
        );

    /// <summary>A new accessor for the user, as one request would get; the snapshot cache is the app's own.</summary>
    private (IMeAccessor Accessor, IServiceScope Scope) AccessorFor(long? userId, bool owner = false)
    {
        var scope = _f.Services.CreateScope();
        var sp = scope.ServiceProvider;
        ClaimsPrincipal? principal = null;
        if (userId is { } id)
        {
            var identity = new ClaimsIdentity("test", ClaimTypes.Name, ClaimTypes.Role);
            identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, id.ToString()));
            identity.AddClaim(new Claim(ClaimTypes.Name, "Ada Lovelace"));
            if (owner)
                identity.AddClaim(new Claim(ClaimTypes.Role, Roles.Owner));
            principal = new ClaimsPrincipal(identity);
        }
        var accessor = new MeAccessor(
            new CurrentVisitor(principal),
            sp.GetRequiredService<SafeSiteSettings>(),
            sp.GetRequiredService<SettingsSnapshot>(),
            sp.GetRequiredService<GovernorLinkStore>(),
            sp.GetRequiredService<IGovernorVerification>(),
            sp.GetRequiredService<UserHomeStore>(),
            sp.GetRequiredService<UserLocaleStore>(),
            sp.GetRequiredService<StoredResourceStore>(),
            sp.GetRequiredService<Kingshot_Utils.Features.Privacy.IPlayerPrivacy>(),
            sp.GetRequiredService<MeSnapshotCache>(),
            sp.GetRequiredService<TimeProvider>()
        );
        return (accessor, scope);
    }

    private async Task<MeContext> MeAsync(long? userId, bool owner = false)
    {
        var (accessor, scope) = AccessorFor(userId, owner);
        using (scope)
            return await accessor.GetAsync();
    }

    [Fact]
    public async Task Anonymous_visitor_is_none_with_the_site_defaults()
    {
        _ = Db;
        var me = await MeAsync(null);
        Assert.Equal(MeVisitor.Anonymous, me.Visitor);
        Assert.Equal(VerificationLevel.None, me.Level);
        Assert.Null(me.Governor);
        Assert.Equal("UTC", me.TimeZoneId);
    }

    [Fact]
    public async Task Levels_follow_link_and_verification_and_relinking_drops_to_linked()
    {
        var u = await UserAsync("levels");
        try
        {
            Assert.Equal(VerificationLevel.None, (await MeAsync(u)).Level);

            await Links.LinkAsync(u, G);
            var linked = await MeAsync(u);
            Assert.Equal(VerificationLevel.Linked, linked.Level);
            Assert.Equal(G, linked.Governor!.GovernorId);
            Assert.Single(linked.Governors);
            Assert.Null(linked.VerificationMethod);
            Assert.True(linked.DataStale); // no stored copy: the ID only
            Assert.Equal(AllianceRole.Unknown, linked.Role);

            await Verification.GrantAsync(u, G, VerificationMethods.Claim);
            var verified = await MeAsync(u); // the GovernorVerified event dropped the cached copy
            Assert.Equal(VerificationLevel.Verified, verified.Level);
            Assert.Equal(VerificationMethods.Claim, verified.VerificationMethod);

            await Links.LinkAsync(u, "920000002");
            Assert.Equal(VerificationLevel.Linked, (await MeAsync(u)).Level);
            await Links.LinkAsync(u, G); // linking back restores it
            Assert.Equal(VerificationLevel.Verified, (await MeAsync(u)).Level);
        }
        finally
        {
            await CleanAsync(u);
        }
    }

    [Fact]
    public async Task Stored_copy_fills_name_kingdom_alliance_and_role_without_an_api_call()
    {
        var u = await UserAsync("copy");
        try
        {
            await Links.LinkAsync(u, G);
            await Verification.GrantAsync(u, G, VerificationMethods.Owner);
            await StoreAsync(PlayerJson("R4", 4));
            Cache.Clear();

            var me = await MeAsync(u);
            Assert.Equal("Ada", me.Governor!.Nickname);
            Assert.Equal(2585, me.Governor.Kid);
            Assert.Equal("TAG", me.Alliance!.Tag);
            Assert.Equal(77, me.Alliance.Aid);
            Assert.Equal(AllianceRole.R4, me.Role);
            Assert.Equal(2585, me.Kingdom!.Kid);
            Assert.Equal(2585, me.Kingdom.OwnKid);
            Assert.False(me.Kingdom.Personal);
            Assert.False(me.DataStale);
            Assert.Equal("Ada Lovelace", me.DisplayName);

            var (accessor, scope) = AccessorFor(u);
            using (scope)
            {
                Assert.True(accessor.IsStrong(me));
                Assert.True(accessor.IsOfficer(me));
                Assert.True(accessor.IsOfficerOf(me, 77));
                Assert.False(accessor.IsOfficerOf(me, 78));
            }
        }
        finally
        {
            await CleanAsync(u);
        }
    }

    [Theory]
    [InlineData("R4", null, AllianceRole.R4)]
    [InlineData(null, 5, AllianceRole.R5)]
    [InlineData(null, 9, AllianceRole.Unknown)]
    public async Task Role_comes_from_the_label_then_a_raw_rank(string? label, int? rank, AllianceRole expected)
    {
        var u = await UserAsync("role");
        try
        {
            await Links.LinkAsync(u, G);
            await StoreAsync(PlayerJson(label, rank));
            Cache.Clear();
            Assert.Equal(expected, (await MeAsync(u)).Role);
        }
        finally
        {
            await CleanAsync(u);
        }
    }

    [Fact]
    public async Task Rank_map_setting_overrides_the_raw_rank_and_a_save_drops_the_cache()
    {
        var settings = _f.Services.GetRequiredService<ISiteSettingsService>();
        var original = await settings.GetAsync();
        var u = await UserAsync("rankmap");
        try
        {
            await Links.LinkAsync(u, G);
            await StoreAsync(PlayerJson(null, 9));
            Cache.Clear();
            Assert.Equal(AllianceRole.Unknown, (await MeAsync(u)).Role);

            await settings.SaveAsync(original with { MeRankMap = "9=R5" });
            Assert.Equal(AllianceRole.R5, (await MeAsync(u)).Role);
        }
        finally
        {
            await settings.SaveAsync(original);
            await CleanAsync(u);
        }
    }

    [Fact]
    public async Task A_screenshot_alone_is_verified_but_not_strong_and_the_rank_threshold_is_a_setting()
    {
        var settings = _f.Services.GetRequiredService<ISiteSettingsService>();
        var original = await settings.GetAsync();
        var u = await UserAsync("strong");
        try
        {
            await Links.LinkAsync(u, G);
            await StoreAsync(PlayerJson("R4", 4));
            await Verification.GrantAsync(u, G, VerificationMethods.Screenshot);
            Cache.Clear();
            var me = await MeAsync(u);
            Assert.Equal(VerificationLevel.Verified, me.Level);
            var (accessor, scope) = AccessorFor(u);
            using (scope)
            {
                Assert.False(accessor.IsStrong(me));
                Assert.False(accessor.IsOfficer(me));

                await Verification.GrantAsync(u, G, VerificationMethods.RenameCode);
                me = await MeAsync(u);
                Assert.True(accessor.IsStrong(me));
                Assert.True(accessor.IsOfficer(me));

                await settings.SaveAsync(original with { MeOfficerMinRank = 5 });
                await Task.Delay(50);
                Assert.False(accessor.IsOfficer(me)); // R4 is below the new minimum
            }
        }
        finally
        {
            await settings.SaveAsync(original);
            await CleanAsync(u);
        }
    }

    [Fact]
    public async Task Opted_out_player_has_no_name_or_alliance()
    {
        var u = await UserAsync("optout");
        try
        {
            await Links.LinkAsync(u, G);
            await StoreAsync(PlayerJson("R4", 4));
            await Db.ExecuteAsync("INSERT INTO player_removals (governor_id, uid, removed_utc) VALUES (@g, NULL, UTC_TIMESTAMP(6))", new { g = G });
            Cache.Clear();
            await _f.Services.GetRequiredService<PlayerRemovals>().RemovedGovernorIdsAsync(); // warm; the list is a short-lived copy
            var me = await MeAsync(u);
            Assert.True(me.Governor!.OptedOut, "opted-out flag (the removal list copy may be up to 60 s old on another node)");
            Assert.Null(me.Governor.Nickname);
            Assert.Null(me.Alliance);
            Assert.Equal(AllianceRole.Unknown, me.Role);
            Assert.False(me.DataStale);
        }
        finally
        {
            await CleanAsync(u);
        }
    }

    [Fact]
    public async Task An_old_stored_copy_is_stale_and_moving_kingdom_is_flagged_against_a_personal_home()
    {
        var u = await UserAsync("stale");
        try
        {
            await Links.LinkAsync(u, G);
            await StoreAsync(PlayerJson("R2", 2, kid: 2600), ageSeconds: 80 * 3600);
            await _f.Services.CreateScope().ServiceProvider.GetRequiredService<UserHomeStore>().SetAsync(u, 2585, null);
            Cache.Clear();
            var me = await MeAsync(u);
            Assert.True(me.DataStale);
            Assert.Equal(2585, me.Kingdom!.Kid);
            Assert.Equal(2600, me.Kingdom.OwnKid);
            Assert.True(me.Kingdom.Personal);
            Assert.True(me.Kingdom.MovedSinceChosen);
        }
        finally
        {
            await CleanAsync(u);
        }
    }

    [Fact]
    public async Task Saved_locale_event_drops_the_cache_and_time_zone_falls_back_to_the_default()
    {
        var u = await UserAsync("locale");
        var locales = _f.Services.GetRequiredService<UserLocaleStore>();
        try
        {
            Assert.Equal("UTC", (await MeAsync(u)).TimeZoneId);
            Assert.True(await locales.SetTimeZoneAsync(u, "Africa/Cairo", onlyIfEmpty: false));
            Assert.Equal("Africa/Cairo", (await MeAsync(u)).TimeZoneId);
        }
        finally
        {
            await CleanAsync(u);
        }
    }

    [Fact]
    public async Task Locale_store_validates_zones_keeps_a_chosen_zone_and_raises_the_event()
    {
        var u = await UserAsync("store");
        var locales = _f.Services.GetRequiredService<UserLocaleStore>();
        try
        {
            Assert.Null(await locales.GetAsync(u));
            Assert.False(await locales.SetTimeZoneAsync(u, "Not/AZone", false));
            Assert.False(await locales.SetTimeZoneAsync(u, "'; DROP TABLE users;--", false));

            Assert.True(await locales.SetTimeZoneAsync(u, "Europe/London", onlyIfEmpty: true));
            Assert.False(await locales.SetTimeZoneAsync(u, "Asia/Tokyo", onlyIfEmpty: true)); // detection never overwrites
            Assert.Equal("Europe/London", (await locales.GetAsync(u))!.TimeZoneId);
            Assert.True(await locales.SetTimeZoneAsync(u, "Asia/Tokyo", onlyIfEmpty: false)); // a chosen zone does

            await locales.SetCultureAsync(u, "ar");
            var saved = await locales.GetAsync(u);
            Assert.Equal("ar", saved!.Culture);
            Assert.Equal("Asia/Tokyo", saved.TimeZoneId);

            await Db.ExecuteAsync("DELETE FROM users WHERE id = @u", new { u });
            Assert.Null(await locales.GetAsync(u)); // cascade
        }
        finally
        {
            await CleanAsync(u);
        }
    }

    [Fact]
    public async Task A_manual_zone_saved_first_is_never_overwritten_by_parallel_detections()
    {
        var u = await UserAsync("race");
        var locales = _f.Services.GetRequiredService<UserLocaleStore>();
        try
        {
            Assert.True(await locales.SetTimeZoneAsync(u, "Europe/London", onlyIfEmpty: false));
            var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => locales.SetTimeZoneAsync(u, "Asia/Tokyo", onlyIfEmpty: true)));
            Assert.All(results, Assert.False);
            Assert.Equal("Europe/London", (await locales.GetAsync(u))!.TimeZoneId);

            // Detection still fills a missing zone (a row that only has a culture).
            var v = await UserAsync("race2");
            await locales.SetCultureAsync(v, "ar");
            Assert.True(await locales.SetTimeZoneAsync(v, "Asia/Tokyo", onlyIfEmpty: true));
            Assert.Equal("Asia/Tokyo", (await locales.GetAsync(v))!.TimeZoneId);
            await CleanAsync(v);
        }
        finally
        {
            await CleanAsync(u);
        }
    }

    [Fact]
    public async Task Sweep_revokes_a_row_whose_governor_is_linked_to_someone_else_and_leaves_unlinked_rows()
    {
        var a = await UserAsync("sweep-a");
        var b = await UserAsync("sweep-b");
        try
        {
            // a verified G, then (a path that missed the rule) b holds the link.
            await Links.LinkAsync(a, G);
            await Verification.GrantAsync(a, G, VerificationMethods.Claim);
            await Links.UnlinkAsync(a);
            await Links.LinkAsync(b, G);
            Assert.False(await Verification.IsVerifiedAsync(a, G));

            var sweep = _f.Services.GetRequiredService<GovernorVerificationSweep>();
            Assert.Equal(1, await sweep.RunOnceAsync(CancellationToken.None));
            var reason = await Db.QuerySingleOrDefaultAsync<string>("SELECT revoked_reason FROM governor_verifications WHERE user_id = @a AND governor_id = @G", new { a, G });
            Assert.Equal(VerificationRevokeReasons.ClaimedAway, reason);

            // Simply unlinked (nobody else holds it): left alone.
            await Links.UnlinkAsync(b);
            await Verification.GrantAsync(b, G, VerificationMethods.Owner);
            await Links.UnlinkAsync(b);
            Assert.Equal(0, await sweep.RunOnceAsync(CancellationToken.None));
            Assert.Null(await Db.QuerySingleOrDefaultAsync<DateTime?>("SELECT revoked_utc FROM governor_verifications WHERE user_id = @b AND governor_id = @G", new { b, G }));
        }
        finally
        {
            await CleanAsync(a, b);
        }
    }

    [Fact]
    public async Task Sweep_does_nothing_when_switched_off()
    {
        var settings = _f.Services.GetRequiredService<ISiteSettingsService>();
        var original = await settings.GetAsync();
        var a = await UserAsync("sweep-off-a");
        var b = await UserAsync("sweep-off-b");
        try
        {
            await Links.LinkAsync(a, G);
            await Verification.GrantAsync(a, G, VerificationMethods.Claim);
            await Links.UnlinkAsync(a);
            await Links.LinkAsync(b, G);
            await settings.SaveAsync(original with { MeSweepEnabled = false });
            Assert.Equal(0, await _f.Services.GetRequiredService<GovernorVerificationSweep>().RunOnceAsync(CancellationToken.None));
        }
        finally
        {
            await settings.SaveAsync(original);
            await CleanAsync(a, b);
        }
    }
}
