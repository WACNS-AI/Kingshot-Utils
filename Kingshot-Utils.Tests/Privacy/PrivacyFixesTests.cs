using Kingshot_Utils.Data;
using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Features.Privacy;
using Kingshot_Utils.Features.SitePages;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using MySqlConnector;

namespace Kingshot_Utils.Tests.Privacy;

/// <summary>Opt-out fixes: Intel data goes in the accept transaction, a stale list read is never cached, a lost accept race sends no owner notice.</summary>
public class PrivacyFixesTests
{
    private const string Gid = "21212121";
    private const long Uid = 77777777;

    [Fact]
    public async Task Accept_deletes_intel_rows_in_its_own_transaction_without_any_event_handler()
    {
        using var f = new SiteFactory();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        var user = await db.ExecuteScalarAsync<long>(
            "INSERT INTO users (display_name, security_stamp, created_utc) VALUES ('Intel holder', REPEAT('b', 32), UTC_TIMESTAMP(6)); SELECT LAST_INSERT_ID();"
        );
        await db.ExecuteAsync(
            "INSERT INTO search_players (governor_id, uid, nick_name, updated_utc) VALUES (@g, @uid, 'Gone', UTC_TIMESTAMP(6))",
            new { g = long.Parse(Gid), uid = Uid }
        );
        await db.ExecuteAsync(
            "INSERT INTO change_events (entity_kind, entity_id, subject_uid, kind, day, detected_utc) VALUES ('player', @uid, 0, 'rename', '2026-12-07', UTC_TIMESTAMP(6))",
            new { uid = Uid }
        );
        await db.ExecuteAsync("INSERT INTO player_troops (uid, data_utc) VALUES (@uid, UTC_TIMESTAMP(6))", new { uid = Uid });
        await db.ExecuteAsync(
            "INSERT INTO user_targets (user_id, kind, target_key, governor_id, created_utc, updated_utc) VALUES (@user, 'player', @Gid, @Gid, UTC_TIMESTAMP(6), UTC_TIMESTAMP(6))",
            new { user, Gid }
        );

        // No domain event handler is run: a failing handler after the commit must not leave the data behind.
        var removals = new PlayerRemovals(db, TimeProvider.System, new NullPublisher());
        var id = (await removals.RequestAsync(Gid, null, "x", null, CancellationToken.None)).RequestId;
        Assert.True(await removals.AcceptAsync(id, null, CancellationToken.None));

        Assert.Equal(0, await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM change_events WHERE entity_id = @uid", new { uid = Uid }));
        Assert.Equal(0, await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM player_troops WHERE uid = @uid", new { uid = Uid }));
        Assert.Equal(0, await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM user_targets WHERE governor_id = @Gid", new { Gid }));
    }

    [Fact]
    public async Task A_list_read_that_began_before_an_accept_is_not_cached_afterwards()
    {
        using var f = new SiteFactory();
        var inner = f.Services.GetRequiredService<IMySqlDb>();
        var hook = new HookDb(inner);
        var removals = new PlayerRemovals(hook, TimeProvider.System, new NullPublisher());
        var id = (await removals.RequestAsync("31313131", null, "x", null, CancellationToken.None)).RequestId;
        // The read's query runs first (empty list); the accept commits before the read stores its answer.
        hook.AfterListQuery = async () =>
        {
            hook.AfterListQuery = null;
            await removals.AcceptAsync(id, null, CancellationToken.None);
        };

        Assert.False(await removals.IsRemovedAsync("31313131", null, CancellationToken.None));

        Assert.True(await removals.IsRemovedAsync("31313131", null, CancellationToken.None));
    }

    [Fact]
    public async Task A_lost_accept_race_sends_the_owner_no_notice_but_a_failed_accept_does()
    {
        using var f = TestSignInStartupFilter.UseTestSignIn(new SiteFactory());
        var db = f.Services.GetRequiredService<IMySqlDb>();
        const string gid = "41414141";
        var user = await db.ExecuteScalarAsync<long>(
            "INSERT INTO users (display_name, security_stamp, created_utc) VALUES ('Race holder', REPEAT('c', 32), UTC_TIMESTAMP(6)); SELECT LAST_INSERT_ID();"
        );
        await f.Services.GetRequiredService<Kingshot_Utils.Features.Accounts.GovernorLinkStore>().LinkAsync(user, gid);
        await f.Services.GetRequiredService<Kingshot_Utils.Features.Me.IGovernorVerification>().GrantAsync(user, gid, "claim");
        var settings = f.Services.GetRequiredService<ISiteSettingsService>();
        var events = new CountingPublisher();
        var hook = new HookDb(db) { BeforeTransaction = () => db.ExecuteAsync("UPDATE player_removal_requests SET status = 'accepted' WHERE governor_id = @gid", new { gid }) };
        var removals = new PlayerRemovals(hook, TimeProvider.System, events);
        var service = new OptOutService(removals, f.Services.GetRequiredService<Kingshot_Utils.Features.Me.IGovernorVerification>(), settings);

        await service.RequestAsync(user, gid, null, null, null);
        Assert.Equal(0, events.Requested);

        // A failed accept leaves the request open: the owner is told.
        hook.BeforeTransaction = () => throw new InvalidOperationException("db down");
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.RequestAsync(user, gid, null, null, null));
        Assert.Equal(1, events.Requested);

        // The status read fails too (the database is still down): the accept's own exception comes out and the owner is still told.
        hook.FailStatusRead = true;
        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => service.RequestAsync(user, gid, null, null, null));
        Assert.Equal("db down", thrown.Message);
        Assert.Equal(2, events.Requested);
    }

    private sealed class NullPublisher : IDomainEventPublisher
    {
        public Task PublishAsync<T>(T e, CancellationToken ct = default)
            where T : IDomainEvent => Task.CompletedTask;
    }

    private sealed class CountingPublisher : IDomainEventPublisher
    {
        public int Requested;

        public Task PublishAsync<T>(T e, CancellationToken ct = default)
            where T : IDomainEvent
        {
            if (e is RemovalRequested)
                Interlocked.Increment(ref Requested);
            return Task.CompletedTask;
        }
    }

    private sealed class HookDb(IMySqlDb inner) : IMySqlDb
    {
        public Func<Task>? AfterListQuery { get; set; }
        public Func<Task>? BeforeTransaction { get; set; }
        public bool FailStatusRead { get; set; }

        public Task<int> ExecuteAsync(string sql, object? param = null, CancellationToken ct = default) => inner.ExecuteAsync(sql, param, ct);

        public Task<T?> ExecuteScalarAsync<T>(string sql, object? param = null, CancellationToken ct = default) =>
            FailStatusRead && sql.StartsWith("SELECT status FROM player_removal_requests", StringComparison.Ordinal)
                ? throw new TimeoutException("status read failed")
                : inner.ExecuteScalarAsync<T>(sql, param, ct);

        public async Task<IReadOnlyList<T>> QueryAsync<T>(string sql, object? param = null, bool readOnly = false, CancellationToken ct = default)
        {
            var rows = await inner.QueryAsync<T>(sql, param, readOnly, ct);
            if (sql.Contains("FROM player_removals", StringComparison.Ordinal) && AfterListQuery is { } hook)
                await hook();
            return rows;
        }

        public Task<T?> QuerySingleOrDefaultAsync<T>(string sql, object? param = null, bool readOnly = false, CancellationToken ct = default) =>
            inner.QuerySingleOrDefaultAsync<T>(sql, param, readOnly, ct);

        public async Task InTransactionAsync(Func<MySqlConnection, MySqlTransaction, Task> work, CancellationToken ct = default)
        {
            if (BeforeTransaction is { } before)
                await before();
            await inner.InTransactionAsync(work, ct);
        }

        public Task<MySqlConnection> OpenAsync(bool readOnly = false, CancellationToken ct = default) => inner.OpenAsync(readOnly, ct);
    }
}
