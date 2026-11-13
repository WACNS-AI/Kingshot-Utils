using Kingshot_Utils.Data;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Storage;

public class StoredResourceStoreTests : IClassFixture<SiteFactory>
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 12, 10, 0, 0, TimeSpan.Zero);
    private readonly StoredResourceStore _store;

    public StoredResourceStoreTests(SiteFactory f)
    {
        var db = f.Services.GetRequiredService<IMySqlDb>();
        db.ExecuteAsync("DELETE FROM stored_resources").GetAwaiter().GetResult();
        _store = new StoredResourceStore(db);
    }

    private static StoredCopy Copy(string key, string json = "{}", int age = 0, DateTimeOffset? at = null, int? keyId = null, long? user = null) =>
        new(key, json, MightPulseStatus.Ok, at ?? T0, age, keyId, user);

    [Fact]
    public async Task Missing_key_is_null()
    {
        Assert.Null(await _store.GetAsync("kingdom:1"));
    }

    [Fact]
    public async Task Upsert_replaces_copy()
    {
        await _store.SaveAsync(Copy("kingdom:1", "{\"a\":1}", age: 30));
        await _store.SaveAsync(Copy("kingdom:1", "{\"a\":2}", age: 10, at: T0.AddMinutes(5), keyId: 7, user: 42));

        var c = await _store.GetAsync("kingdom:1");
        Assert.NotNull(c);
        Assert.Equal("{\"a\":2}", c!.Json);
        Assert.Equal(T0.AddMinutes(5), c.FetchedUtc);
        Assert.Equal(TimeSpan.Zero, c.FetchedUtc.Offset);
        Assert.Equal(10, c.DataAgeSeconds);
        Assert.Equal(7, c.ApiKeyId);
        Assert.Equal(42L, c.RefreshedByUserId);
        Assert.Equal(MightPulseStatus.Ok, c.Status);
        Assert.Equal(T0.AddMinutes(5).AddSeconds(-10), c.DataTime);
        Assert.Equal(1, (await _store.StatsAsync()).Count);
    }

    [Fact]
    public async Task Arabic_and_emoji_payload_round_trips()
    {
        const string json = "{\"name\":\"مملكة الأبطال 🏰\",\"tag\":\"😀ـ\"}";
        await _store.SaveAsync(Copy("alliance:1:x", json));
        Assert.Equal(json, (await _store.GetAsync("alliance:1:x"))!.Json);
    }

    [Fact]
    public async Task Delete_and_delete_all()
    {
        await _store.SaveAsync(Copy("kingdom:1"));
        await _store.SaveAsync(Copy("kingdom:2"));
        await _store.SaveAsync(Copy("events:1"));
        Assert.True(await _store.DeleteAsync("kingdom:1"));
        Assert.False(await _store.DeleteAsync("kingdom:1"));
        Assert.Equal(2, await _store.DeleteAllAsync());
        Assert.Equal(0, (await _store.StatsAsync()).Count);
    }

    [Fact]
    public async Task Stats_and_search()
    {
        await _store.SaveAsync(Copy("kingdom:1", "{\"a\":1}", at: T0));
        await _store.SaveAsync(Copy("kingdom:2", "{}", at: T0.AddHours(1)));
        await _store.SaveAsync(Copy("events:1", "{}", at: T0.AddHours(2)));

        var stats = await _store.StatsAsync();
        Assert.Equal(3, stats.Count);
        Assert.Equal(T0, stats.Oldest);
        Assert.Equal(T0.AddHours(2), stats.Newest);
        Assert.True(stats.TotalBytes > 0);

        var all = await _store.SearchAsync(null, 10);
        Assert.Equal(["events:1", "kingdom:2", "kingdom:1"], all.Select(c => c.Key));
        var kingdoms = await _store.SearchAsync("kingdom:", 10);
        Assert.Equal(2, kingdoms.Count);
        Assert.Single(await _store.SearchAsync("kingdom:", 1));
        Assert.Empty(await _store.SearchAsync("100%", 10)); // LIKE wildcards are escaped
    }
}
