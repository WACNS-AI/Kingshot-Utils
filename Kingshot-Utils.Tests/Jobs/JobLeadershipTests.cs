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

    // Polls like the job loop's next ticks, with a cap long enough for a slow server and never reached on a healthy one.
    private static async Task<bool> BecomesLeaderAsync(MySqlJobLeadership node)
    {
        using var cap = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        try
        {
            while (!await node.IsLeaderAsync(cap.Token))
                await Task.Delay(TimeSpan.FromMilliseconds(50), cap.Token);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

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

        // KILL returns before MySQL has finished ending the session and freeing its lock, so b's first try may still find
        // the lock held (a node skips a tick and tries again). Wait for the lock to be freed, then b must take it.
        Assert.True(await BecomesLeaderAsync(b), "the lock was never freed after the holder's connection was killed");
        // a must not believe its dead connection still leads.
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
