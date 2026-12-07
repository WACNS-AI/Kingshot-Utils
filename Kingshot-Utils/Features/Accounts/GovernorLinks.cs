using Dapper;
using Kingshot_Utils.Data;
using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Features.Me;
using MySqlConnector;

namespace Kingshot_Utils.Features.Accounts;

/// <summary>An account's own governor. A link is not proof of ownership; that is a row in <c>governor_verifications</c> (<see cref="IGovernorVerification"/>).</summary>
public sealed record GovernorLink(long UserId, string GovernorId, DateTime LinkedUtc);

public enum GovernorLinkResult
{
    /// <summary>The ID is now this account's player (or already was).</summary>
    Linked,

    /// <summary>Another account holds the ID; nothing changed. The person who owns it can claim it with proof.</summary>
    HeldByOther,
}

/// <summary>
/// One governor per account and one account per governor (<c>governor_links</c>). Linking replaces the account's
/// previous player; an ID another account holds is refused, never taken.
/// </summary>
public sealed class GovernorLinkStore(IMySqlDb db, TimeProvider time, IDomainEventPublisher events)
{
    public Task<GovernorLink?> GetAsync(long userId, CancellationToken ct = default) =>
        db.QuerySingleOrDefaultAsync<GovernorLink>(
            "SELECT user_id AS UserId, governor_id AS GovernorId, linked_utc AS LinkedUtc FROM governor_links WHERE user_id = @userId",
            new { userId },
            readOnly: true,
            ct: ct
        );

    /// <summary>The account that holds <paramref name="governorId"/>, or null.</summary>
    public Task<long?> HolderOfAsync(string governorId, CancellationToken ct = default) =>
        db.QuerySingleOrDefaultAsync<long?>(
            "SELECT user_id FROM governor_links WHERE governor_id = @governorId",
            new { governorId },
            readOnly: true,
            ct: ct
        );

    /// <summary>Every linked governor ID, for the daily snapshot.</summary>
    public Task<IReadOnlyList<string>> AllGovernorIdsAsync(CancellationToken ct = default) =>
        db.QueryAsync<string>("SELECT governor_id FROM governor_links ORDER BY linked_utc", readOnly: true, ct: ct);

    public async Task<GovernorLinkResult> LinkAsync(long userId, string governorId, CancellationToken ct = default)
    {
        var result = GovernorLinkResult.Linked;
        string? replaced = null;
        try
        {
            await db.InTransactionAsync(
                async (conn, tx) =>
                {
                    result = GovernorLinkResult.Linked;
                    replaced = null;
                    var holder = await conn.ExecuteScalarAsync<long?>(
                        new CommandDefinition(
                            "SELECT user_id FROM governor_links WHERE governor_id = @governorId FOR UPDATE",
                            new { governorId },
                            tx,
                            cancellationToken: ct
                        )
                    );
                    if (holder == userId)
                    {
                        replaced = governorId; // already linked: nothing changes, no events
                        return;
                    }
                    if (holder is not null)
                    {
                        result = GovernorLinkResult.HeldByOther;
                        return;
                    }

                    replaced = await conn.ExecuteScalarAsync<string?>(
                        new CommandDefinition(
                            "SELECT governor_id FROM governor_links WHERE user_id = @userId FOR UPDATE",
                            new { userId },
                            tx,
                            cancellationToken: ct
                        )
                    );

                    // Delete then insert (not an upsert): with two unique keys an upsert could touch the other account's row.
                    // A duplicate on the insert rolls the delete back too.
                    await conn.ExecuteAsync(
                        new CommandDefinition(
                            "DELETE FROM governor_links WHERE user_id = @userId",
                            new { userId },
                            tx,
                            cancellationToken: ct
                        )
                    );
                    await conn.ExecuteAsync(
                        new CommandDefinition(
                            "INSERT INTO governor_links (user_id, governor_id, linked_utc) VALUES (@userId, @governorId, @now)",
                            new
                            {
                                userId,
                                governorId,
                                now = time.GetUtcNow().UtcDateTime,
                            },
                            tx,
                            cancellationToken: ct
                        )
                    );
                },
                ct
            );
        }
        catch (MySqlException ex) when (ex.ErrorCode == MySqlErrorCode.DuplicateKeyEntry)
        {
            // Another account linked the same ID between the check and the insert.
            return GovernorLinkResult.HeldByOther;
        }

        if (result == GovernorLinkResult.Linked && !string.Equals(replaced, governorId, StringComparison.Ordinal))
        {
            var now = time.GetUtcNow().UtcDateTime;
            if (replaced is not null)
                await events.PublishAsync(new GovernorUnlinked(userId, replaced, now), ct);
            await events.PublishAsync(new GovernorLinked(userId, governorId, now), ct);
        }

        return result;
    }

    /// <summary>Removes the account's link. Verification is not touched: linking back to the same ID restores it.</summary>
    public async Task UnlinkAsync(long userId, CancellationToken ct = default)
    {
        string? previous = null;
        await db.InTransactionAsync(
            async (conn, tx) =>
            {
                previous = await conn.ExecuteScalarAsync<string?>(
                    new CommandDefinition(
                        "SELECT governor_id FROM governor_links WHERE user_id = @userId FOR UPDATE",
                        new { userId },
                        tx,
                        cancellationToken: ct
                    )
                );
                if (previous is not null)
                    await conn.ExecuteAsync(
                        new CommandDefinition("DELETE FROM governor_links WHERE user_id = @userId", new { userId }, tx, cancellationToken: ct)
                    );
            },
            ct
        );
        if (previous is not null)
            await events.PublishAsync(new GovernorUnlinked(userId, previous, time.GetUtcNow().UtcDateTime), ct);
    }
}
