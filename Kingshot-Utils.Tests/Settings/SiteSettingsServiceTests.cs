using Kingshot_Utils.Data;
using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using MySqlConnector;

namespace Kingshot_Utils.Tests.Settings;

public class SiteSettingsServiceTests
{
    [Fact]
    public async Task ASecondNodeSeesSettingsAfterTheCacheExpires()
    {
        using var factory = new SiteFactory();
        var db = factory.Services.GetRequiredService<IMySqlDb>();
        var events = factory.Services.GetRequiredService<IDomainEventPublisher>();
        var clock = new FakeTimeProvider();
        var first = new SiteSettingsService(db, events, clock);
        var second = new SiteSettingsService(db, events, clock);

        Assert.False((await second.GetAsync()).RequireSignIn);
        await first.SaveAsync(new SiteSettings { RequireSignIn = true, CrawlerEnabled = false });
        Assert.False((await second.GetAsync()).RequireSignIn);

        clock.Advance(SiteSettingsService.CacheLifetime);
        Assert.True((await second.GetAsync()).RequireSignIn);
    }

    [Fact]
    public async Task Get_returns_defaults_when_nothing_saved()
    {
        using var f = new SiteFactory();
        var s = await f.Services.GetRequiredService<ISiteSettingsService>().GetAsync();

        Assert.Equal("Kingdom Command", s.SiteName);
        Assert.Equal(["en", "ar"], s.EnabledCultures);
        Assert.Equal(3000, s.InteractiveDailyReserve);
        Assert.False(s.CachedOnlyMode);
    }

    [Fact]
    public async Task Save_then_get_round_trips_through_a_fresh_service()
    {
        using var f = new SiteFactory();
        var svc = f.Services.GetRequiredService<ISiteSettingsService>();
        await svc.SaveAsync(
            new SiteSettings
            {
                HomeKingdomId = 1241,
                HomeAllianceTag = "AbC",
                Banner = "KvK الجمعة",
            }
        );

        var fresh = new SiteSettingsService(
            f.Services.GetRequiredService<IMySqlDb>(),
            f.Services.GetRequiredService<IDomainEventPublisher>()
        );
        var s = await fresh.GetAsync();

        Assert.Equal(1241, s.HomeKingdomId);
        Assert.Equal("AbC", s.HomeAllianceTag);
        Assert.Equal("KvK الجمعة", s.Banner);
    }

    [Fact]
    public async Task Unknown_and_missing_properties_fall_back_to_defaults()
    {
        using var f = new SiteFactory();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        await db.ExecuteAsync(
            "INSERT INTO site_settings (id, json, updated_utc) VALUES (1, @json, UTC_TIMESTAMP(6))",
            new { json = """{"siteName":"Custom","somethingNew":42}""" }
        );

        var s = await new SiteSettingsService(db, f.Services.GetRequiredService<IDomainEventPublisher>()).GetAsync();

        Assert.Equal("Custom", s.SiteName);
        Assert.Equal(3000, s.InteractiveDailyReserve);
        Assert.Equal(["en", "ar"], s.EnabledCultures);
    }

    [Fact]
    public async Task A_failed_load_is_remembered_briefly()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var stored = new StoredSettingsDb { Json = """{"siteName":"Stored"}""" };
        var faulty = new FaultyMySqlDb(stored, _ => true);
        var db = new RecordingMySqlDb(faulty);
        var service = new SiteSettingsService(db, new NoEvents(), clock);

        for (var i = 0; i < 10; i++)
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.GetAsync());
        Assert.Single(db.Statements);

        clock.Advance(SiteSettingsService.FailureLifetime);
        faulty.Broken = false;
        Assert.Equal("Stored", (await service.GetAsync()).SiteName);
        Assert.Equal(2, db.Statements.Count);
    }

    [Fact]
    public async Task A_failure_is_remembered_from_when_it_happened_not_when_the_read_began()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var stored = new StoredSettingsDb
        {
            Json = """{"siteName":"Stored"}""",
            Broken = true,
            // A database that hangs for its connect timeout before it fails.
            WhileFailing = () => clock.Advance(TimeSpan.FromSeconds(15)),
        };
        var db = new RecordingMySqlDb(stored);
        var service = new SiteSettingsService(db, new NoEvents(), clock);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.GetAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.GetAsync());
        Assert.Single(db.Statements);

        clock.Advance(SiteSettingsService.FailureLifetime - TimeSpan.FromSeconds(1));
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.GetAsync());
        Assert.Single(db.Statements);

        clock.Advance(TimeSpan.FromSeconds(1));
        stored.Broken = false;
        Assert.Equal("Stored", (await service.GetAsync()).SiteName);
        Assert.Equal(2, db.Statements.Count);
    }

    [Fact]
    public async Task Peek_returns_the_last_loaded_settings_after_expiry()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var service = new SiteSettingsService(new StoredSettingsDb { Json = """{"siteName":"Stored"}""" }, new NoEvents(), clock);

        Assert.Null(service.Peek());
        await service.GetAsync();
        clock.Advance(SiteSettingsService.CacheLifetime + TimeSpan.FromSeconds(1));

        Assert.Equal("Stored", service.Peek()?.SiteName);
    }

    /// <summary>Answers the one settings query from a stored string, the way the database would.</summary>
    private sealed class StoredSettingsDb : IMySqlDb
    {
        public string? Json { get; set; }

        /// <summary>When true, every read fails (after <see cref="WhileFailing"/> runs, to model a slow failure).</summary>
        public bool Broken { get; set; }

        public Action? WhileFailing { get; set; }

        public Task<T?> QuerySingleOrDefaultAsync<T>(
            string sql,
            object? param = null,
            bool readOnly = false,
            CancellationToken ct = default
        )
        {
            if (!Broken)
                return Task.FromResult((T?)(object?)Json);
            WhileFailing?.Invoke();
            return Task.FromException<T?>(new InvalidOperationException("the database went away"));
        }

        public Task<int> ExecuteAsync(string sql, object? param = null, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<T?> ExecuteScalarAsync<T>(string sql, object? param = null, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<T>> QueryAsync<T>(
            string sql,
            object? param = null,
            bool readOnly = false,
            CancellationToken ct = default
        ) => throw new NotSupportedException();

        public Task InTransactionAsync(Func<MySqlConnection, MySqlTransaction, Task> work, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<MySqlConnection> OpenAsync(bool readOnly = false, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class NoEvents : IDomainEventPublisher
    {
        public Task PublishAsync<T>(T e, CancellationToken ct = default)
            where T : IDomainEvent => Task.CompletedTask;
    }
}
