using Dapper;
using Kingshot_Utils.Data;

namespace Kingshot_Utils.Features.ViewAs;

/// <summary>The <c>view_as_sessions</c> table (the revocable half of the ticket cookie) and the user's "last viewed" time.</summary>
public sealed class ViewAsStore(IMySqlDb db)
{
    private const string Columns =
        "id AS Id, owner_user_id AS OwnerUserId, target_user_id AS TargetUserId, mode AS Mode, started_utc AS StartedUtc, "
        + "expires_utc AS ExpiresUtc, ended_utc AS EndedUtc, end_reason AS EndReason";

    public Task StartAsync(ViewAsSession session, CancellationToken ct = default) =>
        db.InTransactionAsync(
            async (conn, tx) =>
            {
                await conn.ExecuteAsync(
                    new CommandDefinition(
                        "INSERT INTO view_as_sessions (id, owner_user_id, target_user_id, mode, started_utc, expires_utc) "
                            + "VALUES (@Id, @OwnerUserId, @TargetUserId, @mode, @StartedUtc, @ExpiresUtc)",
                        new
                        {
                            session.Id,
                            session.OwnerUserId,
                            session.TargetUserId,
                            mode = ViewAsModes.Key(session.Mode),
                            session.StartedUtc,
                            session.ExpiresUtc,
                        },
                        tx,
                        cancellationToken: ct
                    )
                );
                await conn.ExecuteAsync(
                    new CommandDefinition(
                        "UPDATE users SET viewed_by_owner_utc = @StartedUtc WHERE id = @TargetUserId",
                        new { session.StartedUtc, session.TargetUserId },
                        tx,
                        cancellationToken: ct
                    )
                );
            },
            ct
        );

    public async Task<ViewAsSession?> GetAsync(string id, CancellationToken ct = default)
    {
        var row = await db.QuerySingleOrDefaultAsync<Row>(
            $"SELECT {Columns} FROM view_as_sessions WHERE id = @id",
            new { id },
            ct: ct
        );
        return row?.ToSession();
    }

    /// <summary>Ends the session if it is still open. True when this call ended it (so only one caller audits the end).</summary>
    public async Task<bool> EndAsync(string id, string reason, DateTime nowUtc, CancellationToken ct = default) =>
        await db.ExecuteAsync(
            "UPDATE view_as_sessions SET ended_utc = @nowUtc, end_reason = @reason WHERE id = @id AND ended_utc IS NULL",
            new { id, reason, nowUtc },
            ct
        ) > 0;

    /// <summary>Ends every open session of this owner (null: the break-glass owner), for sign-out. Returns the ids ended.</summary>
    public async Task<IReadOnlyList<string>> EndOpenForOwnerAsync(long? ownerUserId, string reason, DateTime nowUtc, CancellationToken ct = default)
    {
        var open = await db.QueryAsync<string>(
            "SELECT id FROM view_as_sessions WHERE ended_utc IS NULL AND owner_user_id <=> @ownerUserId",
            new { ownerUserId },
            ct: ct
        );
        var ended = new List<string>();
        foreach (var id in open)
        {
            if (await EndAsync(id, reason, nowUtc, ct))
                ended.Add(id);
        }

        return ended;
    }

    /// <summary>How many sessions were started since <paramref name="sinceUtc"/> (the hourly start limit).</summary>
    public async Task<long> StartedSinceAsync(DateTime sinceUtc, CancellationToken ct = default) =>
        await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM view_as_sessions WHERE started_utc >= @sinceUtc", new { sinceUtc }, ct);

    public async Task<DateTime?> LastViewedAsync(long userId, CancellationToken ct = default)
    {
        var at = await db.ExecuteScalarAsync<DateTime?>("SELECT viewed_by_owner_utc FROM users WHERE id = @userId", new { userId }, ct);
        return at is { } v ? DateTime.SpecifyKind(v, DateTimeKind.Utc) : null;
    }

    public static string NewId() => Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));

    private sealed class Row
    {
        public string Id { get; set; } = "";
        public long? OwnerUserId { get; set; }
        public long TargetUserId { get; set; }
        public string Mode { get; set; } = "readonly";
        public DateTime StartedUtc { get; set; }
        public DateTime ExpiresUtc { get; set; }
        public DateTime? EndedUtc { get; set; }
        public string? EndReason { get; set; }

        public ViewAsSession ToSession() =>
            new(
                Id,
                OwnerUserId,
                TargetUserId,
                ViewAsModes.TryParse(Mode, out var mode) ? mode : ViewAsMode.ReadOnly,
                Utc(StartedUtc),
                Utc(ExpiresUtc),
                EndedUtc is { } e ? Utc(e) : null,
                EndReason
            );

        private static DateTime Utc(DateTime d) => DateTime.SpecifyKind(d, DateTimeKind.Utc);
    }
}
