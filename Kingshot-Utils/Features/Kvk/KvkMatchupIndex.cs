using Dapper;
using Kingshot_Utils.Data;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Paging;

namespace Kingshot_Utils.Features.Kvk;

public sealed record KvkSeasonFacts(int? Season, string? Stage, long Pairings);

/// <summary>
/// The KvK pairings kept in the <c>kvk_matchups</c> table so the matchup list pages in SQL instead of holding the whole
/// document in memory. <see cref="SyncAsync"/> replaces the table when the upstream data time changes.
/// </summary>
public sealed class KvkMatchupIndex(IMySqlDb db)
{
    public const string PageSql =
        "SELECT kid AS Kid, name AS Name, opponent_kid AS OpponentKid, opponent_name AS OpponentName "
        + "FROM kvk_matchups ORDER BY kid LIMIT @Size OFFSET @Offset";
    public const string PageForKingdomSql =
        "SELECT kid AS Kid, name AS Name, opponent_kid AS OpponentKid, opponent_name AS OpponentName "
        + "FROM kvk_matchups WHERE kid = @Kid OR opponent_kid = @Kid ORDER BY kid LIMIT @Size OFFSET @Offset";
    public const string CountSql = "SELECT COUNT(*) FROM kvk_matchups";
    public const string CountForKingdomSql = "SELECT COUNT(*) FROM kvk_matchups WHERE kid = @Kid OR opponent_kid = @Kid";

    private const string InsertSql =
        "INSERT INTO kvk_matchups (kid, name, opponent_kid, opponent_name, season, stage, data_time) "
        + "VALUES (@Kid, @Name, @OpponentKid, @OpponentName, @Season, @Stage, @DataTime)";

    private readonly SemaphoreSlim _gate = new(1, 1);
    // Assumes this instance is the only writer of kvk_matchups; this in-memory marker is not shared across instances.
    private DateTimeOffset? _syncedFor;

    /// <summary>Replaces the table with the document's rows when <paramref name="dataTime"/> differs from what the table holds. True when it did.</summary>
    public async Task<bool> SyncAsync(KvkMatchupsDto dto, DateTimeOffset dataTime, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            if (_syncedFor == dataTime)
                return false;

            var stored = await db.ExecuteScalarAsync<DateTime?>("SELECT MAX(data_time) FROM kvk_matchups", ct: ct);
            if (stored is not null && stored.Value.Ticks / 10 == dataTime.UtcDateTime.Ticks / 10)
            {
                _syncedFor = dataTime;
                return false;
            }

            var rows = Rows(dto, dataTime.UtcDateTime);
            await db.InTransactionAsync(
                async (conn, tx) =>
                {
                    await conn.ExecuteAsync(new CommandDefinition("DELETE FROM kvk_matchups", null, tx, cancellationToken: ct));
                    await conn.ExecuteAsync(new CommandDefinition(InsertSql, rows, tx, cancellationToken: ct));
                },
                ct
            );

            _syncedFor = dataTime;
            return true;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>One page, SQL-bounded. A page past the end returns the last page. Total is the row count (of the filter when given).</summary>
    public async Task<Paged<KvkMatchupRowVm>> PageAsync(PageRequest request, int? kingdom, CancellationToken ct)
    {
        if (kingdom is null)
        {
            var total = await db.ExecuteScalarAsync<long>(CountSql, ct: ct);
            var page = request.ClampTo(total);
            var rows = await db.QueryAsync<KvkMatchupRowVm>(PageSql, new { Size = page.Size, Offset = page.Offset }, ct: ct);
            return Paged<KvkMatchupRowVm>.Of(rows, total, page);
        }
        else
        {
            var total = await db.ExecuteScalarAsync<long>(CountForKingdomSql, new { Kid = kingdom }, ct: ct);
            var page = request.ClampTo(total);
            var rows = await db.QueryAsync<KvkMatchupRowVm>(
                PageForKingdomSql,
                new { Kid = kingdom, Size = page.Size, Offset = page.Offset },
                ct: ct
            );
            return Paged<KvkMatchupRowVm>.Of(rows, total, page);
        }
    }

    /// <summary>The pairing a kingdom is in (either side), or null.</summary>
    public async Task<KvkMatchupRowVm?> FindAsync(int kingdom, CancellationToken ct)
    {
        var rows = await db.QueryAsync<KvkMatchupRowVm>(
            "SELECT kid AS Kid, name AS Name, opponent_kid AS OpponentKid, opponent_name AS OpponentName "
                + "FROM kvk_matchups WHERE kid = @Kid OR opponent_kid = @Kid ORDER BY kid LIMIT 1",
            new { Kid = kingdom },
            ct: ct
        );
        return rows.FirstOrDefault();
    }

    /// <summary>
    /// Up to <paramref name="limit"/> pairings of the stored season, one row per pairing, lowest kingdom number first. The table holds
    /// only the season being played and has no power column, so the order is the kingdom number, not strength. Empty when the
    /// stored stage is blank (no season in play).
    /// </summary>
    public async Task<IReadOnlyList<KvkMatchupRowVm>> LiveAsync(int limit, CancellationToken ct)
    {
        if (limit <= 0)
            return [];
        var rows = await db.QueryAsync<KvkMatchupRowVm>(
            "SELECT m.kid AS Kid, m.name AS Name, m.opponent_kid AS OpponentKid, m.opponent_name AS OpponentName "
                + "FROM kvk_matchups m WHERE m.opponent_kid IS NOT NULL AND m.stage IS NOT NULL AND m.stage <> '' "
                + "AND (m.kid < m.opponent_kid OR NOT EXISTS (SELECT 1 FROM kvk_matchups o WHERE o.kid = m.opponent_kid)) "
                + "ORDER BY m.kid LIMIT @Limit",
            new { Limit = limit },
            ct: ct
        );
        return rows.ToList();
    }

    /// <summary>Season, stage and row count; null when the table is empty.</summary>
    public async Task<KvkSeasonFacts?> FactsAsync(CancellationToken ct)
    {
        var facts = await db.QuerySingleOrDefaultAsync<KvkSeasonFacts>(
            "SELECT MAX(season) AS Season, MAX(stage) AS Stage, COUNT(*) AS Pairings FROM kvk_matchups",
            ct: ct
        );
        return facts is { Pairings: > 0 } ? facts : null;
    }

    private sealed record Row(
        int Kid,
        string? Name,
        int? OpponentKid,
        string? OpponentName,
        int? Season,
        string? Stage,
        DateTime DataTime
    );

    private static IReadOnlyList<Row> Rows(KvkMatchupsDto dto, DateTime dataTime) =>
        (dto.Matchups ?? [])
            .Where(x => x.Kingdom is > 0 and <= int.MaxValue)
            .GroupBy(x => (int)x.Kingdom!.Value)
            .Select(g => g.First())
            .Select(x => new Row(
                (int)x.Kingdom!.Value,
                Cut(x.KingdomName, 120),
                x.Opponent is > 0 and <= int.MaxValue ? (int)x.Opponent.Value : null,
                x.Opponent is > 0 and <= int.MaxValue ? Cut(x.OpponentName, 120) : null,
                dto.Season,
                Cut(dto.Stage, 40),
                dataTime
            ))
            .ToList();

    private static string? Cut(string? value, int max) => value is null || value.Length <= max ? value : value[..max];
}
