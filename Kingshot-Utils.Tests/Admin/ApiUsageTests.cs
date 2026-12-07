using System.Net;
using Kingshot_Utils.Data;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Keys;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Admin;

public class ApiUsageTests
{
    private sealed class PerKeyUsageFactory(IReadOnlyDictionary<int, FakeMightPulseClient> clients) : IMightPulseClientFactory
    {
        public IMightPulseClient ForLease(ApiKeyLease lease, int? maxAgeSeconds, int? waitSeconds = null) => clients[lease.KeyId];
    }

    private static SiteFactory Site(FakeMightPulseClient fake) =>
        new SiteFactory().ConfigureTestServices(s =>
        {
            s.AddSingleton<IMightPulseClientFactory>(new FakeMightPulseClientFactory(fake));
            s.AddSingleton<IApiKeyStore>(new FakeApiKeyStore().Add(1));
        });

    [Fact]
    public async Task Usage_page_shows_shared_account_quota_once_and_marks_missing_usage()
    {
        var one = new FakeMightPulseClient();
        one.Usage.Result = new(
            MightPulseStatus.Ok,
            new UsageDto
            {
                Daily = new UsageWindowDto { Used = 1_000, Limit = 10_000 },
                Minute = new UsageWindowDto { Used = 10, Limit = 100 },
            }
        );
        var two = new FakeMightPulseClient();
        two.Usage.Result = new(
            MightPulseStatus.Ok,
            new UsageDto
            {
                Daily = new UsageWindowDto { Used = 1_000, Limit = 10_000 },
                Minute = new UsageWindowDto { Used = 10, Limit = 100 },
            }
        );
        var missing = new FakeMightPulseClient();
        missing.Usage.Result = new(MightPulseStatus.Unavailable);
        using var f = new SiteFactory().ConfigureTestServices(s =>
        {
            s.AddSingleton<IApiKeyStore>(new FakeApiKeyStore().Add(1).Add(2).Add(3));
            s.AddSingleton<IMightPulseClientFactory>(
                new PerKeyUsageFactory(
                    new Dictionary<int, FakeMightPulseClient>
                    {
                        [1] = one,
                        [2] = two,
                        [3] = missing,
                    }
                )
            );
        });
        var admin = await AdminSession.SignedInAsync(f);
        await UsageCheckTestSupport.CheckedAsync(f);

        var html = await (await admin.GetAsync("/admin/usage")).Content.ReadAsStringAsync();

        Assert.Contains("1,000 / 10,000", html);
        Assert.Contains("10 / 100", html);
        Assert.Contains("data-usage-keys-reported=\"2\"", html);
        Assert.Contains("data-usage-key=\"3\"", html);
        Assert.Contains("Usage unavailable", html);
        var keysHtml = await (await admin.GetAsync("/admin/keys")).Content.ReadAsStringAsync();
        Assert.Contains("data-keys-total-quota", keysHtml);
        Assert.Contains("1,000 / 10,000", keysHtml);
        Assert.Equal(1, one.Usage.Calls);
        Assert.Equal(1, two.Usage.Calls);
        Assert.Equal(1, missing.Usage.Calls);
    }

    [Fact]
    public async Task Usage_totals_add_separate_account_groups()
    {
        var one = new FakeMightPulseClient();
        one.Usage.Result = new(MightPulseStatus.Ok, new UsageDto
        {
            Daily = new UsageWindowDto { Used = 1_000, Limit = 5_000 },
            Minute = new UsageWindowDto { Used = 10, Limit = 60 },
        });
        var two = new FakeMightPulseClient();
        two.Usage.Result = new(MightPulseStatus.Ok, new UsageDto
        {
            Daily = new UsageWindowDto { Used = 2_000, Limit = 10_000 },
            Minute = new UsageWindowDto { Used = 20, Limit = 120 },
        });
        using var pool = new ApiKeyPool(
            new FakeApiKeyStore().Add(1, accountGroup: "a").Add(2, accountGroup: "b"), TimeProvider.System
        );
        var usage = await new ApiKeyUsageService(pool, new PerKeyUsageFactory(new Dictionary<int, FakeMightPulseClient>
        {
            [1] = one,
            [2] = two,
        }), TimeProvider.System).GetAsync();

        Assert.Equal((3_000L, 15_000L, 30L, 180L),
            (usage.DailyUsed, usage.DailyLimit, usage.MinuteUsed, usage.MinuteLimit));
    }

    [Fact]
    public async Task Every_live_call_is_recorded_with_its_source()
    {
        var fake = new FakeMightPulseClient();
        fake.Player.Result = new(MightPulseStatus.Ok, TestFixtures.Load<PlayerDto>("player_full.json"));
        using var f = Site(fake);
        var refresher = f.Services.GetRequiredService<IMightPulseRefresher>();
        var client = f.Services.GetRequiredService<IMightPulseClient>();

        await client.GetPlayerAsync("183828662"); // a visitor's first lookup
        using (ApiCallSource.Use(ApiCallSource.Crawler))
            await refresher.RefreshAsync(new PlayerResource("183828662", PlayerIdType.GovernorId), CallPriority.Background, null, default);
        await client.GetPlayerAsync("183828662"); // served from storage: no call

        var log = f.Services.GetRequiredService<ApiCallLog>();
        await log.FlushAsync();
        var rows = await f
            .Services.GetRequiredService<IMySqlDb>()
            .QueryAsync<(string Source, string Kind, string Status, int? MaxAge)>(
                "SELECT source, kind, status, max_age_seconds FROM api_calls ORDER BY id"
            );
        Assert.Equal([("visitor", "player", "Ok", (int?)null), ("crawler", "player", "Ok", 1800)], rows);
        Assert.Equal(1, await log.CallsTodayAsync([ApiCallSource.Crawler]));
        Assert.Equal(0, await log.CallsTodayAsync(ApiCallSource.Background));
    }

    [Fact]
    public async Task Charged_calls_are_estimated_from_the_drop_in_remaining_quota_per_key()
    {
        using var f = new SiteFactory();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        var t = DateTime.UtcNow.AddMinutes(-30);
        // Key 1: 100 -> 99 (charged) -> 99 (cache, free) -> 98 (charged). Key 2 has no prior call to compare.
        foreach (
            var (i, key, remaining, source) in new[]
            {
                (0, 1, 100, "crawler"),
                (1, 1, 99, "crawler"),
                (2, 1, 99, "auto"),
                (3, 1, 98, "visitor"),
                (4, 2, 50, "auto"),
            }
        )
        {
            await db.ExecuteAsync(
                "INSERT INTO api_calls (utc, source, kind, resource_key, status, key_id, remaining_day) VALUES (@utc, @source, 'player', 'player:governor:1', 'Ok', @key, @remaining)",
                new
                {
                    utc = t.AddSeconds(i),
                    source,
                    key,
                    remaining,
                }
            );
        }

        var sum = await f.Services.GetRequiredService<ApiCallLog>().SummaryAsync(t.AddMinutes(-1), DateTime.UtcNow);
        Assert.Equal(5, sum.Calls);
        Assert.Equal(2, sum.Charged);
        Assert.Equal(1, sum.BySource.Single(r => r.Name == "crawler").Charged);
        Assert.Equal(0, sum.BySource.Single(r => r.Name == "auto").Charged);
        Assert.Equal(5, sum.PerHour.Sum(h => h.Calls));
    }

    [Fact]
    public async Task Usage_page_is_owner_only_and_saves_every_quota_setting()
    {
        using var f = new SiteFactory();
        Assert.NotEqual(HttpStatusCode.OK, (await new AdminSession(f).GetAsync("/admin/usage")).StatusCode);
        var admin = await AdminSession.SignedInAsync(f);
        var html = await (await admin.GetAsync("/admin/usage")).Content.ReadAsStringAsync();
        Assert.Contains("data-quota-settings", html);
        Assert.Contains("data-stat=\"background-today\"", html);

        var form = new Dictionary<string, string>
        {
            ["ApiCallLogRetentionDays"] = "0",
            ["InteractiveDailyReserve"] = "2500",
            ["BackgroundMaxCallsPerDay"] = "800",
            ["BackgroundMaxAgeMinutes"] = "45",
            ["RefreshButtonMaxAgeSeconds"] = "120",
            ["RefreshOnView"] = "true",
            ["RefreshHotViews"] = "4",
            ["RefreshHotMinutes"] = "90",
            ["RefreshWarmDays"] = "3",
            ["RefreshWarmHours"] = "12",
            ["SavedCopyFallback"] = "true",
            ["SavedCopyMaxAgeDays"] = "14",
            ["AutoRefreshAgeHours"] = "96",
            ["AutoRefreshBatchSeconds"] = "8",
            ["HomeScoresRefreshMinutes"] = "10",
            ["HomeScoresIdleMinutes"] = "0",
            ["KvkGraceMinutes"] = "30",
            ["HomeDataRefreshMinutes"] = "120",
            ["MightPulseApiEnabled"] = "true",
            ["SiteSourceEnabled"] = "true",
            ["SiteSourceBaseUrl"] = "https://mightpulse.com",
            ["SiteSourcePlayers"] = "true",
            ["SiteSourceAlliances"] = "true",
            ["SiteSourceKvkScores"] = "true",
            ["SiteSourcePerMinute"] = "30",
            ["SiteSourceMaxAgeMinutes"] = "60",
            ["SiteSourceTimeoutSeconds"] = "20",
            ["SiteSourceMaxWaitSeconds"] = "5",
            ["SiteSourceRespectRobots"] = "true",
        };
        var bad = await admin.PostFormAsync("/admin/usage", "/admin/usage/settings", new(form) { ["RefreshButtonMaxAgeSeconds"] = "30" });
        Assert.Equal(HttpStatusCode.OK, bad.StatusCode);
        Assert.Contains("data-admin-errors=\"RefreshButtonMaxAgeSeconds\"", await bad.Content.ReadAsStringAsync());

        var ok = await admin.PostFormAsync("/admin/usage", "/admin/usage/settings", form);
        Assert.Contains("done=saved", ok.Headers.Location!.OriginalString);
        var s = await f.Services.GetRequiredService<ISiteSettingsService>().GetAsync();
        Assert.True(s.SavedCopyFallback);
        Assert.Equal(14, s.SavedCopyMaxAgeDays);
        var tooBig = await admin.PostFormAsync("/admin/usage", "/admin/usage/settings", new(form) { ["SavedCopyMaxAgeDays"] = "400" });
        Assert.Contains("data-admin-errors=\"SavedCopyMaxAgeDays\"", await tooBig.Content.ReadAsStringAsync());
        Assert.Equal(
            (0, 2500, 800, 45, 120, true, 4, 90, 3, 12, 96, 8, 10, 0, 30, 120, false, false),
            (
                s.ApiCallLogRetentionDays,
                s.InteractiveDailyReserve,
                s.BackgroundMaxCallsPerDay,
                s.BackgroundMaxAgeMinutes,
                s.RefreshButtonMaxAgeSeconds,
                s.RefreshOnView,
                s.RefreshHotViews,
                s.RefreshHotMinutes,
                s.RefreshWarmDays,
                s.RefreshWarmHours,
                s.AutoRefreshAgeHours,
                s.AutoRefreshBatchSeconds,
                s.HomeScoresRefreshMinutes,
                s.HomeScoresIdleMinutes,
                s.KvkGraceMinutes,
                s.HomeDataRefreshMinutes,
                s.BotsMayFetchLive,
                s.BotsTriggerRefresh
            )
        );
    }

    [Fact]
    public async Task Usage_page_switches_each_data_source_and_saves_the_website_settings()
    {
        using var f = new SiteFactory();
        var admin = await AdminSession.SignedInAsync(f);
        var html = await (await admin.GetAsync("/admin/usage")).Content.ReadAsStringAsync();
        Assert.Contains("data-data-sources", html);
        Assert.Contains("name=\"SiteSourceEnabled\"", html);
        Assert.Contains("Enable website scraping (master switch)", html);
        Assert.Contains("name=\"MightPulseApiEnabled\"", html);

        var form = new Dictionary<string, string>
        {
            ["ApiCallLogRetentionDays"] = "90",
            ["InteractiveDailyReserve"] = "500",
            ["BackgroundMaxCallsPerDay"] = "2000",
            ["BackgroundMaxAgeMinutes"] = "60",
            ["RefreshButtonMaxAgeSeconds"] = "300",
            ["RefreshHotViews"] = "3",
            ["RefreshHotMinutes"] = "60",
            ["RefreshWarmDays"] = "7",
            ["RefreshWarmHours"] = "6",
            ["SavedCopyMaxAgeDays"] = "30",
            ["AutoRefreshAgeHours"] = "0",
            ["AutoRefreshBatchSeconds"] = "5",
            ["HomeScoresRefreshMinutes"] = "15",
            ["HomeScoresIdleMinutes"] = "360",
            ["KvkGraceMinutes"] = "60",
            ["HomeDataRefreshMinutes"] = "60",
            // The API switched off; the website on for players only, with its own limits.
            ["SiteSourceEnabled"] = "true",
            ["SiteSourceBaseUrl"] = "https://www.mightpulse.com",
            ["SiteSourcePlayers"] = "true",
            ["SiteSourcePerMinute"] = "12",
            ["SiteSourceMaxAgeMinutes"] = "15",
            ["SiteSourceTimeoutSeconds"] = "10",
            ["SiteSourceMaxWaitSeconds"] = "3",
        };
        var bad = await admin.PostFormAsync("/admin/usage", "/admin/usage/settings", new(form) { ["SiteSourceBaseUrl"] = "not a url" });
        Assert.Equal(HttpStatusCode.OK, bad.StatusCode);
        Assert.Contains("data-admin-errors=\"SiteSourceBaseUrl\"", await bad.Content.ReadAsStringAsync());

        var ok = await admin.PostFormAsync("/admin/usage", "/admin/usage/settings", form);
        Assert.Contains("done=saved", ok.Headers.Location!.OriginalString);
        var s = await f.Services.GetRequiredService<ISiteSettingsService>().GetAsync();
        Assert.False(s.MightPulseApiEnabled);
        Assert.True(s.SiteSourceEnabled);
        Assert.False(s.SiteSourceRespectRobots);
        Assert.Equal("https://www.mightpulse.com", s.SiteSourceBaseUrl);
        Assert.Equal(["player"], s.SiteSourceKinds);
        Assert.Equal(
            (12, 15, 10, 3),
            (s.SiteSourcePerMinute, s.SiteSourceMaxAgeMinutes, s.SiteSourceTimeoutSeconds, s.SiteSourceMaxWaitSeconds)
        );

        form.Remove("SiteSourceEnabled");
        var off = await admin.PostFormAsync("/admin/usage", "/admin/usage/settings", form);
        Assert.Contains("done=saved", off.Headers.Location!.OriginalString);
        s = await f.Services.GetRequiredService<ISiteSettingsService>().GetAsync();
        Assert.False(s.SiteSourceEnabled);
        Assert.Equal(["player"], s.SiteSourceKinds);
    }
}
