using Kingshot_Utils.Data;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Keys;
using Kingshot_Utils.MightPulse.Site;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.MightPulse;

/// <summary>The website is tried before an API key is spent; every website request is in the API call log.</summary>
public class ResilientSiteSourceTests : IClassFixture<SiteFactory>
{
    private sealed class FakeSettings : ISiteSettingsService
    {
        public SiteSettings Current { get; set; } = new();

        public Task<SiteSettings> GetAsync(CancellationToken ct = default) => Task.FromResult(Current);

        public Task SaveAsync(SiteSettings settings, CancellationToken ct = default)
        {
            Current = settings;
            return Task.CompletedTask;
        }
    }

    private sealed record LogRow(string Status, string? Error, int? KeyId);

    private static readonly DateTimeOffset Now = new(2026, 11, 16, 16, 0, 0, TimeSpan.Zero);
    private readonly FakeTimeProvider _time = new(Now);
    private readonly FakeMightPulseClient _api = new();
    private readonly FakeSettings _settings = new();
    private readonly ScriptedSiteSource _site = new();
    private readonly IMySqlDb _db;
    private readonly StoredResourceStore _stored;
    private readonly ApiCallLog _log;
    private readonly ResilientMightPulseClient _client;

    public ResilientSiteSourceTests(SiteFactory site)
    {
        _db = site.Services.GetRequiredService<IMySqlDb>();
        _db.ExecuteAsync("DELETE FROM stored_resources").GetAwaiter().GetResult();
        _db.ExecuteAsync("DELETE FROM api_calls").GetAwaiter().GetResult();
        _stored = new StoredResourceStore(_db);
        _log = new ApiCallLog(_db, _settings, _time, new SummaryCache(_time));
        var pool = new ApiKeyPool(new FakeApiKeyStore().Add(1), _time);
        pool.ReloadAsync().GetAwaiter().GetResult();
        _client = new ResilientMightPulseClient(
            new FakeMightPulseClientFactory(_api),
            pool,
            new MightPulseCache(_time),
            _stored,
            _settings,
            _time,
            callLog: _log,
            siteSource: _site
        );
    }

    private static PlayerResource Player(string id) => new(id, PlayerIdType.GovernorId);

    private static PlayerDto SitePlayer(string name) =>
        new()
        {
            Ok = true,
            GovernorId = 7,
            Player = new PlayerBaseDto { NickName = name, Kid = 1 },
        };

    private async Task<List<LogRow>> LogAsync()
    {
        await _log.SummaryAsync(Now.UtcDateTime.AddDays(-1), Now.UtcDateTime.AddDays(1));
        return (
            await _db.QueryAsync<LogRow>("SELECT status AS Status, error AS Error, key_id AS KeyId FROM api_calls ORDER BY id")
        ).ToList();
    }

    [Fact]
    public async Task A_website_answer_is_served_and_stored_without_spending_a_key()
    {
        _site.Answer(Player("7"), new SiteFetch<PlayerDto>(SiteOutcome.Ok, SitePlayer("from site"), Now.AddMinutes(-20)));
        _api.Player.Returns(SitePlayer("from api"));

        var r = await _client.GetPlayerAsync("7");

        Assert.True(r.IsOk);
        Assert.Equal("from site", r.Value!.NickName);
        Assert.Equal(1200, r.AgeSeconds);
        Assert.True(r.FreeCall);
        Assert.Equal(0, _api.Player.Calls);
        Assert.NotNull(await _stored.GetAsync(Player("7").Key));
        var row = Assert.Single(await LogAsync());
        Assert.Equal(new LogRow("Ok", SiteOutcome.Ok, null), row);
    }

    [Fact]
    public async Task A_website_failure_is_logged_and_the_api_answers()
    {
        _site.Answer(Player("7"), new SiteFetch<PlayerDto>("site_http_403"));
        _api.Player.Returns(SitePlayer("from api"));

        var r = await _client.GetPlayerAsync("7");

        Assert.Equal("from api", r.Value!.NickName);
        Assert.Equal(1, _api.Player.Calls);
        var rows = await LogAsync();
        Assert.Equal(new LogRow("Unavailable", "site_http_403", null), rows[0]);
        Assert.Equal(2, rows.Count); // the API call is logged too, with its key
        Assert.Equal(1, rows[1].KeyId);
    }

    [Fact]
    public async Task A_player_the_website_has_not_indexed_still_asks_the_api()
    {
        _site.Answer(Player("7"), new SiteFetch<PlayerDto>(SiteOutcome.NotIndexed));
        _api.Player.Returns(SitePlayer("from api"));

        var r = await _client.GetPlayerAsync("7");

        Assert.Equal("from api", r.Value!.NickName);
        Assert.Equal(new LogRow("NotFound", SiteOutcome.NotIndexed, null), (await LogAsync())[0]);
    }

    [Fact]
    public async Task A_refresh_rejects_a_website_copy_older_than_the_limit()
    {
        _settings.Current = new SiteSettings { SiteSourceMaxAgeMinutes = 30 };
        _site.Answer(Player("7"), new SiteFetch<PlayerDto>(SiteOutcome.Ok, SitePlayer("old site"), Now.AddMinutes(-45)));
        _api.Player.Returns(SitePlayer("from api"));

        var r = await _client.RefreshAsync(Player("7"), CallPriority.Interactive, null, CancellationToken.None);

        Assert.Equal("from api", ((PlayerDto)r.Value!).NickName);
        Assert.Equal(1, _api.Player.Calls);
        Assert.Equal("site_too_old", (await LogAsync())[0].Error);
    }

    [Fact]
    public async Task A_refresh_rejects_an_undated_website_copy()
    {
        _site.Answer(Player("7"), new SiteFetch<PlayerDto>(SiteOutcome.Ok, SitePlayer("undated site")));
        _api.Player.Returns(SitePlayer("from api"));

        var result = await _client.RefreshAsync(Player("7"), CallPriority.Interactive, null, CancellationToken.None);

        Assert.Equal("from api", ((PlayerDto)result.Value!).NickName);
        Assert.Equal(1, _api.Player.Calls);
        Assert.Equal("site_undated", (await LogAsync())[0].Error);
    }

    [Fact]
    public async Task A_refresh_accepts_a_fresh_website_copy()
    {
        _settings.Current = new SiteSettings { SiteSourceMaxAgeMinutes = 30 };
        _site.Answer(Player("7"), new SiteFetch<PlayerDto>(SiteOutcome.Ok, SitePlayer("fresh site"), Now.AddMinutes(-10)));

        var r = await _client.RefreshAsync(Player("7"), CallPriority.Interactive, null, CancellationToken.None);

        Assert.Equal("fresh site", ((PlayerDto)r.Value!).NickName);
        Assert.Equal(0, _api.Player.Calls);
    }

    [Fact]
    public async Task A_stored_copy_is_served_without_asking_the_website()
    {
        _api.Player.Returns(SitePlayer("from api"));
        await _client.GetPlayerAsync("7");
        _site.Asked.Clear();

        await NewClient().GetPlayerAsync("7");

        Assert.Empty(_site.Asked);
    }

    [Fact]
    public async Task With_the_api_switched_off_a_website_miss_is_unavailable_and_spends_nothing()
    {
        _settings.Current = new SiteSettings { MightPulseApiEnabled = false };
        _site.Answer(Player("7"), new SiteFetch<PlayerDto>(SiteOutcome.NotIndexed));
        _api.Player.Returns(SitePlayer("from api"));

        var r = await _client.GetPlayerAsync("7");

        Assert.Equal(MightPulseStatus.Unavailable, r.Status);
        Assert.Equal("api_off", r.ErrorCode);
        Assert.Equal(0, _api.Player.Calls);
    }

    [Fact]
    public async Task With_the_api_switched_off_the_website_still_answers()
    {
        _settings.Current = new SiteSettings { MightPulseApiEnabled = false };
        _site.Answer(Player("7"), new SiteFetch<PlayerDto>(SiteOutcome.Ok, SitePlayer("from site"), Now));

        var r = await _client.GetPlayerAsync("7");

        Assert.Equal("from site", r.Value!.NickName);
    }

    [Fact]
    public async Task Cached_only_mode_asks_neither_source()
    {
        _settings.Current = new SiteSettings { CachedOnlyMode = true };
        _site.Answer(Player("7"), new SiteFetch<PlayerDto>(SiteOutcome.Ok, SitePlayer("from site"), Now));

        var r = await _client.GetPlayerAsync("7");

        Assert.Equal(MightPulseStatus.QuotaExhausted, r.Status);
        Assert.Empty(_site.Asked);
    }

    [Fact]
    public async Task A_skipped_website_read_is_not_logged()
    {
        _api.Player.Returns(SitePlayer("from api"));

        await _client.GetPlayerAsync("7");

        var row = Assert.Single(await LogAsync());
        Assert.Equal(1, row.KeyId);
    }

    [Fact]
    public async Task Website_reads_do_not_count_against_the_background_budget()
    {
        _site.Answer(Player("7"), new SiteFetch<PlayerDto>(SiteOutcome.Ok, SitePlayer("from site"), Now));
        using (ApiCallSource.Use(ApiCallSource.AutoRefresh))
            await _client.RefreshAsync(Player("7"), CallPriority.Background, null, CancellationToken.None);

        Assert.Equal(0, await _log.CallsTodayAsync(ApiCallSource.Background));
    }

    private ResilientMightPulseClient NewClient()
    {
        var pool = new ApiKeyPool(new FakeApiKeyStore().Add(1), _time);
        pool.ReloadAsync().GetAwaiter().GetResult();
        return new(new FakeMightPulseClientFactory(_api), pool, new MightPulseCache(_time), _stored, _settings, _time, siteSource: _site);
    }
}
