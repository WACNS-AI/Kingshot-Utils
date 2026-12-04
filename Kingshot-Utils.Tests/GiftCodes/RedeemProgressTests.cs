using Kingshot_Utils.Features.GiftCodes.Redeem;

namespace Kingshot_Utils.Tests.GiftCodes;

public class RedeemProgressTests
{
    private const string Gid = "123456789";

    /// <summary>A player row; <paramref name="paused"/> stores the pause the way the owner's pause does.</summary>
    private static Task AddPlayerAsync(RedeemEnv env, string id, bool paused) =>
        env.Db.ExecuteAsync(
            """
            INSERT INTO gift_code_players (governor_id, kid, nickname, alliance_tag, source, paused, paused_reason, created_utc, updated_utc)
            VALUES (@id, 1241, 'Hero', 'NAM', 'self', @paused, IF(@paused, 'owner', NULL), @now, @now)
            """,
            new
            {
                id,
                paused,
                now = RedeemEnv.T0.UtcDateTime,
            }
        );

    /// <summary>A queued row for a governor ID, written directly so a row can exist without a player (a deleted player).</summary>
    private static Task AddQueuedAsync(RedeemEnv env, long codeId, string governorId) =>
        env.Db.ExecuteAsync(
            """
            INSERT INTO gift_code_redemptions (code_id, governor_id, status, attempts, next_attempt_utc, updated_utc)
            VALUES (@codeId, @governorId, 'queued', 0, @now, @now)
            """,
            new
            {
                codeId,
                governorId,
                now = RedeemEnv.T0.UtcDateTime,
            }
        );

    [Fact]
    public async Task Unpaused_queued_counts_as_queued()
    {
        using var env = new RedeemEnv();
        var code = await env.PublishAsync("VIP777");
        await AddPlayerAsync(env, Gid, paused: false);
        await AddQueuedAsync(env, code, Gid);

        var all = Assert.Single(await env.Queue.ProgressAsync());
        Assert.Equal((1L, 0L), (all.Queued, all.Paused));
        var one = (await env.Queue.ProgressForCodeAsync(code))!;
        Assert.Equal((1L, 0L), (one.Queued, one.Paused));
    }

    [Fact]
    public async Task Paused_queued_counts_as_paused_not_queued()
    {
        using var env = new RedeemEnv();
        var code = await env.PublishAsync("VIP777");
        await AddPlayerAsync(env, Gid, paused: true);
        await AddQueuedAsync(env, code, Gid);

        var all = Assert.Single(await env.Queue.ProgressAsync());
        Assert.Equal((0L, 1L), (all.Queued, all.Paused));
        var one = (await env.Queue.ProgressForCodeAsync(code))!;
        Assert.Equal((0L, 1L), (one.Queued, one.Paused));
    }

    [Fact]
    public async Task Queued_row_of_deleted_player_counts_as_neither()
    {
        using var env = new RedeemEnv();
        var code = await env.PublishAsync("VIP777");
        await AddQueuedAsync(env, code, Gid); // no gift_code_players row: the player was deleted

        var all = Assert.Single(await env.Queue.ProgressAsync());
        Assert.Equal((0L, 0L), (all.Queued, all.Paused));
        var one = (await env.Queue.ProgressForCodeAsync(code))!;
        Assert.Equal((0L, 0L), (one.Queued, one.Paused));
    }
}
