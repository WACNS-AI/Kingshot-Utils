using Kingshot_Utils.Data;
using Kingshot_Utils.Jobs;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using MySqlConnector;

namespace Kingshot_Utils.Tests.Data;

public class DbLaneTests
{
    [Fact]
    public async Task Web_is_the_default_lane()
    {
        using var f = new SiteFactory();
        var db = f.Services.GetRequiredService<IMySqlDb>();

        await using var conn = await db.OpenAsync();

        var builder = new MySqlConnectionStringBuilder(conn.ConnectionString);
        Assert.Equal(40, (int)builder.MaximumPoolSize);
        Assert.Equal(30, (int)builder.DefaultCommandTimeout);
    }

    [Fact]
    public async Task Background_lane_uses_the_background_pool()
    {
        using var f = new SiteFactory();
        var db = f.Services.GetRequiredService<IMySqlDb>();

        using (DbLane.UseBackground())
        {
            await using var conn = await db.OpenAsync();

            var builder = new MySqlConnectionStringBuilder(conn.ConnectionString);
            Assert.Equal(30, (int)builder.MaximumPoolSize);
            Assert.Equal(120, (int)builder.DefaultCommandTimeout);
        }
    }

    [Fact]
    public void The_lane_ends_with_its_scope()
    {
        using (DbLane.UseBackground())
        {
            Assert.Equal(DbLaneKind.Background, DbLane.Now);
        }

        Assert.Equal(DbLaneKind.Web, DbLane.Now);
    }

    [Fact]
    public async Task Pool_sizes_come_from_configuration()
    {
        using var f = new SiteFactory().WithConfig("Db:WebPoolSize", "7");
        var db = f.Services.GetRequiredService<IMySqlDb>();

        await using var conn = await db.OpenAsync();

        var builder = new MySqlConnectionStringBuilder(conn.ConnectionString);
        Assert.Equal(7, (int)builder.MaximumPoolSize);
    }

    [Fact]
    public async Task JobLoop_runs_its_work_in_the_background_lane()
    {
        using var stop = new CancellationTokenSource();
        var seen = DbLaneKind.Web;

        await JobLoop.RunAsync(
            "lane-test",
            TimeSpan.FromMilliseconds(1),
            TimeProvider.System,
            logger: null,
            work: _ =>
            {
                seen = DbLane.Now;
                stop.Cancel();
                return Task.CompletedTask;
            },
            stop.Token
        );

        Assert.Equal(DbLaneKind.Background, seen);
    }

    [Fact]
    public async Task Background_work_does_not_change_the_callers_lane()
    {
        var inside = DbLaneKind.Web;

        await DbLane.RunInBackgroundAsync(() =>
        {
            inside = DbLane.Now;
            return Task.CompletedTask;
        });

        Assert.Equal(DbLaneKind.Background, inside);
        Assert.Equal(DbLaneKind.Web, DbLane.Now);
    }
}
