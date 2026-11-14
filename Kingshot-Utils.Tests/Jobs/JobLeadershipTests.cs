using Kingshot_Utils.Data;
using Kingshot_Utils.Jobs;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Jobs;

/// <summary>Two <see cref="MySqlJobLeadership"/> instances on one database stand for two nodes.</summary>
public class JobLeadershipTests : IDisposable
{
    // The site itself must not compete for the lock: its own jobs are switched off, so the two test nodes are alone.
    private readonly SiteFactory _site = new SiteFactory().WithConfig("Jobs:Enabled", "false");
    private readonly IMySqlDb _db;

    public JobLeadershipTests() => _db = _site.Services.GetRequiredService<IMySqlDb>();

    public void Dispose() => _site.Dispose();

    private MySqlJobLeadership Node(bool enabled = true) =>
        new(
            _db,
            new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["Jobs:Enabled"] = enabled ? "true" : "false" })
                .Build()
        );

    [Fact]
    public async Task Only_one_node_leads()
    {
        await using var a = Node();
        await using var b = Node();

        Assert.True(await a.IsLeaderAsync(default));
        Assert.False(await b.IsLeaderAsync(default));
        Assert.True(await a.IsLeaderAsync(default));
        Assert.False(await b.IsLeaderAsync(default));
    }

    [Fact]
    public async Task Leadership_moves_when_the_holder_disconnects()
    {
        var a = Node();
        await using var b = Node();
        Assert.True(await a.IsLeaderAsync(default));

        await a.DisposeAsync();

        Assert.True(await b.IsLeaderAsync(default));
    }

    [Fact]
    public async Task A_broken_lock_connection_is_not_leadership()
    {
        await using var a = Node();
        await using var b = Node();
        Assert.True(await a.IsLeaderAsync(default));

        await _db.ExecuteAsync($"KILL {a.LockConnectionId}");

        // The killed session freed the lock; b takes it, and a must not believe its dead connection still leads.
        Assert.True(await b.IsLeaderAsync(default));
        Assert.False(await a.IsLeaderAsync(default));
        Assert.True(await b.IsLeaderAsync(default));
    }

    [Fact]
    public async Task Jobs_disabled_never_lead()
    {
        await using var off = Node(enabled: false);

        Assert.False(await off.IsLeaderAsync(default));
    }
}
