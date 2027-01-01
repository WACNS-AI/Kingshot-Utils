using System.Text;
using Dapper;
using Kingshot_Utils.Data;
using MySqlConnector;

namespace Kingshot_Utils.Features.Transfers;

public static class TransferLoadOutcome
{
    public const string Ok = "ok",
        NotFound = "not_found",
        Failed = "failed";
}

/// <summary>
/// ReadUtc: when the stored answer that covers this kingdom was read, its group's or its own load's, whichever is later; null = never.
/// TriedUtc: the last attempt that concerns this kingdom, good or not. Group: the listed group it lies in, null for none (whether the job
/// reads that group is TransferSchedule's question, not the store's). Outcome: the result of its own last load, null without one.
/// </summary>
public sealed record TransferCoverage(DateTime? ReadUtc, DateTime? TriedUtc, int? Group, string? Outcome);

public sealed record KingdomTransferTotals(int Kid, int In, int Out, long PowerIn, long PowerOut, int UnknownPower = 0)
{
    public int Net => In - Out;

    public long NetPower => PowerIn - PowerOut;
}

public sealed record TransferStoreCounts(int Months, int Groups, long Moves, DateTime? LastReadUtc);

/// <summary>
/// The transfer tables. Never reads <c>PlayerRemovals</c>: callers leave removed players out before saving and filter again when reading,
/// through <c>IPlayerPrivacy</c>.
/// <para>Saves may finish in another order than their reads started (<c>now</c>): per kingdom the read that started later wins.</para>
/// </summary>
public sealed class TransferStore(IMySqlDb db)
{
    private const int WriteBatch = 500;
    private const int PurgeBatch = 5000;
    private const int NameLength = 100;
    private const int TagLength = 20;
    private const int WindowNameLength = 60;

    private const string MoveColumns =
        "uid AS Uid, governor_id AS GovernorId, nick_name AS Name, alliance_tag AS Tag, power AS Power, town_center AS TownCenter, "
        + "from_kid AS FromKid, to_kid AS ToKid, seen_utc AS SeenUtc";

    internal const string MovesOfSql =
        $"""
        SELECT {MoveColumns} FROM transfer_moves WHERE month = @month AND to_kid = @kid
        UNION ALL
        SELECT {MoveColumns} FROM transfer_moves WHERE month = @month AND from_kid = @kid AND to_kid <> @kid
        ORDER BY Power DESC, Uid
        """;

    private sealed class MoveRow
    {
        public long Uid { get; set; }
        public long GovernorId { get; set; }
        public string? Name { get; set; }
        public string? Tag { get; set; }
        public long? Power { get; set; }
        public int? TownCenter { get; set; }
        public int FromKid { get; set; }
        public int ToKid { get; set; }
        public DateTime? SeenUtc { get; set; }

        public TransferMove ToMove() => new(Uid, GovernorId, Name, Tag, Power, TownCenter, FromKid, ToKid, AsUtc(SeenUtc));
    }

    private sealed class WindowRow
    {
        public string Month { get; set; } = "";
        public string? Name { get; set; }
        public DateTime? StartsUtc { get; set; }
        public DateTime? EndsUtc { get; set; }
        public bool Live { get; set; }
        public int? GroupNo { get; set; }
        public int? FirstKid { get; set; }
        public int? LastKid { get; set; }
        public DateTime? ReadUtc { get; set; }
    }

    private sealed class CoverageRow
    {
        public int? GroupNo { get; set; }
        public DateTime? GroupReadUtc { get; set; }
        public DateTime? ReadUtc { get; set; }
        public DateTime? TriedUtc { get; set; }
        public string? Outcome { get; set; }
    }

    private sealed class TotalsRow
    {
        public int Kid { get; set; }
        public int MovedIn { get; set; }
        public int MovedOut { get; set; }
        public long PowerIn { get; set; }
        public long PowerOut { get; set; }
        public int UnknownPower { get; set; }
    }

    private sealed class RangeRow
    {
        public int First { get; set; }
        public int Last { get; set; }
    }

    private sealed class CountsRow
    {
        public int Months { get; set; }
        public int Groups { get; set; }
        public long Moves { get; set; }
        public DateTime? LastReadUtc { get; set; }
    }

    /// <summary>
    /// Saves the list of transfers. A group already there with the same range keeps what was read; one with a new range is to be read again. A
    /// month listed with groups loses the ones no longer listed, a month listed without any keeps what it has.
    /// </summary>
    public Task SaveIndexAsync(IReadOnlyList<TransferWindow> windows, DateTime now, CancellationToken ct) =>
        db.InTransactionAsync(
            async (conn, tx) =>
            {
                foreach (var w in windows)
                {
                    await conn.ExecuteAsync(new CommandDefinition(
                        """
                        INSERT INTO transfer_windows (month, name, starts_utc, ends_utc, live, seen_utc)
                        VALUES (@Month, @name, @StartsUtc, @EndsUtc, @Live, @now) AS new
                        ON DUPLICATE KEY UPDATE name = new.name, starts_utc = new.starts_utc, ends_utc = new.ends_utc, live = new.live, seen_utc = new.seen_utc
                        """,
                        new { w.Month, name = Cut(w.Name, WindowNameLength), w.StartsUtc, w.EndsUtc, w.Live, now },
                        tx,
                        cancellationToken: ct
                    ));
                    if (w.Groups.Count == 0)
                        continue;

                    await conn.ExecuteAsync(new CommandDefinition(
                        "DELETE FROM transfer_groups WHERE month = @Month AND group_no NOT IN @numbers",
                        new { w.Month, numbers = w.Groups.Select(g => g.Group).ToArray() },
                        tx,
                        cancellationToken: ct
                    ));
                    foreach (var g in w.Groups)
                    {
                        // MySQL assigns left to right: the range must be compared before it is overwritten.
                        await conn.ExecuteAsync(new CommandDefinition(
                            """
                            INSERT INTO transfer_groups (month, group_no, first_kid, last_kid)
                            VALUES (@Month, @Group, @FirstKid, @LastKid) AS new
                            ON DUPLICATE KEY UPDATE
                                read_utc = IF(transfer_groups.first_kid = new.first_kid AND transfer_groups.last_kid = new.last_kid, transfer_groups.read_utc, NULL),
                                source_updated_utc = IF(transfer_groups.first_kid = new.first_kid AND transfer_groups.last_kid = new.last_kid, transfer_groups.source_updated_utc, NULL),
                                moves = IF(transfer_groups.first_kid = new.first_kid AND transfer_groups.last_kid = new.last_kid, transfer_groups.moves, 0),
                                first_kid = new.first_kid,
                                last_kid = new.last_kid
                            """,
                            new { w.Month, g.Group, g.FirstKid, g.LastKid },
                            tx,
                            cancellationToken: ct
                        ));
                    }
                }
            },
            ct
        );

    /// <summary>When the list of transfers was last saved; null before the first time.</summary>
    public async Task<DateTime?> IndexSeenAsync(CancellationToken ct) =>
        AsUtc(await db.ExecuteScalarAsync<DateTime?>("SELECT MAX(seen_utc) FROM transfer_windows", ct: ct));

    /// <summary>Newest month first, groups by number.</summary>
    public async Task<IReadOnlyList<TransferWindow>> WindowsAsync(CancellationToken ct)
    {
        // One row per month and group; a month without groups has one row with no group.
        var rows = await db.QueryAsync<WindowRow>(
            """
            SELECT w.month AS Month, w.name AS Name, w.starts_utc AS StartsUtc, w.ends_utc AS EndsUtc, w.live AS Live,
                   g.group_no AS GroupNo, g.first_kid AS FirstKid, g.last_kid AS LastKid, g.read_utc AS ReadUtc
            FROM transfer_windows w LEFT JOIN transfer_groups g ON g.month = w.month
            ORDER BY w.month DESC, g.group_no
            """,
            ct: ct
        );
        return
        [
            .. rows.GroupBy(r => r.Month).Select(month =>
            {
                var w = month.First();
                TransferGroupRow[] groups =
                [
                    .. from g in month where g.GroupNo is not null select new TransferGroupRow(g.GroupNo!.Value, g.FirstKid!.Value, g.LastKid!.Value, AsUtc(g.ReadUtc)),
                ];
                return new TransferWindow(w.Month, w.Name, AsUtc(w.StartsUtc), AsUtc(w.EndsUtc), w.Live, groups);
            }),
        ];
    }

    /// <summary>Saves a group's answer over the stored moves of its kingdoms; returns the rows written or deleted.</summary>
    public async Task<int> SaveGroupAsync(
        string month, TransferGroupRow group, IReadOnlyList<TransferMove> moves, DateTime? sourceUpdated, DateTime now, CancellationToken ct
    )
    {
        var changed = 0;
        await db.InTransactionAsync(
            async (conn, tx) =>
            {
                await LockMonthAsync(conn, tx, month, ct);
                changed = await ReplaceAsync(conn, tx, month, group.FirstKid, group.LastKid, moves, now, ct);
                var values = new { month, group.Group, group.FirstKid, group.LastKid, now, sourceUpdated, count = moves.Count };
                await conn.ExecuteAsync(new CommandDefinition(
                    "INSERT IGNORE INTO transfer_groups (month, group_no, first_kid, last_kid) VALUES (@month, @Group, @FirstKid, @LastKid)",
                    values,
                    tx,
                    cancellationToken: ct
                ));
                // A range that changed since the answer was asked for stays unread, and an older read leaves a newer one's values.
                await conn.ExecuteAsync(new CommandDefinition(
                    "UPDATE transfer_groups SET read_utc = @now, source_updated_utc = @sourceUpdated, moves = @count "
                        + "WHERE month = @month AND group_no = @Group AND first_kid = @FirstKid AND last_kid = @LastKid "
                        + "AND (read_utc IS NULL OR read_utc <= @now)",
                    values,
                    tx,
                    cancellationToken: ct
                ));
            },
            ct
        );
        return changed;
    }

    /// <summary>Saves one kingdom's answer over its stored moves and remembers that it was read.</summary>
    public Task SaveKingdomAsync(string month, int kid, IReadOnlyList<TransferMove> moves, DateTime? sourceUpdated, DateTime now, CancellationToken ct) =>
        db.InTransactionAsync(
            async (conn, tx) =>
            {
                await LockMonthAsync(conn, tx, month, ct);
                await ReplaceAsync(conn, tx, month, kid, kid, moves, now, ct);
                await conn.ExecuteAsync(new CommandDefinition(
                    """
                    INSERT INTO transfer_loads (month, kid, read_utc, outcome, source_updated_utc, tried_utc)
                    VALUES (@month, @kid, @now, @outcome, @sourceUpdated, @now) AS new
                    ON DUPLICATE KEY UPDATE
                        outcome = IF(new.tried_utc >= transfer_loads.tried_utc, new.outcome, transfer_loads.outcome),
                        tried_utc = GREATEST(transfer_loads.tried_utc, new.tried_utc),
                        source_updated_utc = IF(transfer_loads.read_utc > new.read_utc, transfer_loads.source_updated_utc, new.source_updated_utc),
                        read_utc = IF(transfer_loads.read_utc > new.read_utc, transfer_loads.read_utc, new.read_utc)
                    """,
                    new { month, kid, now, outcome = TransferLoadOutcome.Ok, sourceUpdated },
                    tx,
                    cancellationToken: ct
                ));
            },
            ct
        );

    /// <summary>
    /// Remembers a load that brought no moves (not recorded, or failed). The stored moves and the last good answer's times stay, and an
    /// attempt that started before the last one changes nothing.
    /// </summary>
    public Task SaveLoadResultAsync(string month, int kid, string outcome, DateTime now, CancellationToken ct) =>
        db.ExecuteAsync(
            """
            INSERT INTO transfer_loads (month, kid, outcome, tried_utc)
            VALUES (@month, @kid, @outcome, @now) AS new
            ON DUPLICATE KEY UPDATE
                outcome = IF(new.tried_utc >= transfer_loads.tried_utc, new.outcome, transfer_loads.outcome),
                tried_utc = GREATEST(transfer_loads.tried_utc, new.tried_utc)
            """,
            new { month, kid, now, outcome },
            ct
        );

    public async Task<TransferCoverage> CoverageAsync(string month, int kid, CancellationToken ct)
    {
        // The kingdom's group (the one read last) and its own load, either of which may be missing.
        var r = await db.QuerySingleOrDefaultAsync<CoverageRow>(
            """
            SELECT g.group_no AS GroupNo, g.read_utc AS GroupReadUtc, l.read_utc AS ReadUtc, l.tried_utc AS TriedUtc, l.outcome AS Outcome
            FROM (SELECT 1) one
            LEFT JOIN (
                SELECT group_no, read_utc FROM transfer_groups WHERE month = @month AND @kid BETWEEN first_kid AND last_kid
                ORDER BY read_utc DESC LIMIT 1
            ) g ON TRUE
            LEFT JOIN transfer_loads l ON l.month = @month AND l.kid = @kid
            """,
            new { month, kid },
            ct: ct
        );
        return new TransferCoverage(
            AsUtc(Later(r!.GroupReadUtc, r.ReadUtc)), AsUtc(Later(r.GroupReadUtc, r.TriedUtc)), r.GroupNo, r.Outcome
        );
    }

    /// <summary>Everyone who moved into or out of the kingdom, strongest first.</summary>
    public async Task<IReadOnlyList<TransferMove>> MovesOfAsync(string month, int kid, CancellationToken ct)
    {
        var rows = await db.QueryAsync<MoveRow>(MovesOfSql, new { month, kid }, ct: ct);
        return [.. rows.Select(r => r.ToMove())];
    }

    /// <summary>
    /// The kingdoms with a move that lie in a group that was read, by net power, highest first; <paramref name="group"/> keeps the
    /// kingdoms of one group. Elsewhere only single kingdoms are loaded, so their counterparts' totals would be wrong.
    /// <paramref name="removed"/>: governor ids that are not counted (the removal list, which the caller reads).
    /// </summary>
    public async Task<IReadOnlyList<KingdomTransferTotals>> RankingAsync(
        string month, int? group, IReadOnlyCollection<long> removed, CancellationToken ct
    )
    {
        var read = await db.QueryAsync<RangeRow>(
            "SELECT first_kid AS First, last_kid AS Last FROM transfer_groups "
                + "WHERE month = @month AND read_utc IS NOT NULL AND (@group IS NULL OR group_no = @group) ORDER BY first_kid",
            new { month, group },
            ct: ct
        );
        var ranges = Merge(read);
        if (ranges.Count == 0)
            return [];

        var param = new DynamicParameters();
        param.Add("month", month);
        if (removed.Count > 0)
            param.Add("removed", removed);
        for (var i = 0; i < ranges.Count; i++)
        {
            param.Add($"first{i}", ranges[i].First);
            param.Add($"last{i}", ranges[i].Last);
        }

        var rows = await db.QueryAsync<TotalsRow>(RankingSql(ranges.Count, removed.Count > 0), param, ct: ct);
        return [.. rows.Select(r => new KingdomTransferTotals(r.Kid, r.MovedIn, r.MovedOut, r.PowerIn, r.PowerOut, r.UnknownPower))];
    }

    /// <summary>
    /// Each side is kept to the kingdoms of the read ranges and added up by kingdom before the two are put together, and reads no
    /// more than its index on <c>transfer_moves</c>. <paramref name="ranges"/> pairs of <c>@first0</c>, <c>@last0</c> and so on.
    /// </summary>
    private static string RankingSql(int ranges, bool anyRemoved)
    {
        // Left out when nobody is removed: Dapper writes an empty list as a subquery that MySQL runs for every row.
        var kept = anyRemoved ? " AND governor_id NOT IN @removed" : "";
        string Within(string column) => string.Join(" OR ", Enumerable.Range(0, ranges).Select(i => $"{column} BETWEEN @first{i} AND @last{i}"));
        return $"""
            SELECT x.kid AS Kid, CAST(SUM(x.moved_in) AS SIGNED) AS MovedIn, CAST(SUM(x.moved_out) AS SIGNED) AS MovedOut,
                   CAST(SUM(x.power_in) AS SIGNED) AS PowerIn, CAST(SUM(x.power_out) AS SIGNED) AS PowerOut,
                   CAST(SUM(x.unknown_power) AS SIGNED) AS UnknownPower
            FROM (
                SELECT to_kid AS kid, COUNT(*) AS moved_in, 0 AS moved_out, SUM(COALESCE(power, 0)) AS power_in, 0 AS power_out,
                    SUM(power IS NULL) AS unknown_power
                FROM transfer_moves WHERE month = @month AND ({Within("to_kid")}){kept} GROUP BY to_kid
                UNION ALL
                SELECT from_kid, 0, COUNT(*), 0, SUM(COALESCE(power, 0)), SUM(power IS NULL)
                FROM transfer_moves WHERE month = @month AND ({Within("from_kid")}){kept} GROUP BY from_kid
            ) x
            GROUP BY x.kid
            ORDER BY SUM(x.power_in) - SUM(x.power_out) DESC, x.kid
            """;
    }

    /// <summary>Ranges ordered by their first kingdom, with those that overlap or touch made one.</summary>
    private static List<(int First, int Last)> Merge(IEnumerable<RangeRow> ordered)
    {
        var merged = new List<(int First, int Last)>();
        foreach (var r in ordered)
        {
            if (merged.Count > 0 && r.First <= (long)merged[^1].Last + 1)
                merged[^1] = (merged[^1].First, Math.Max(merged[^1].Last, r.Last));
            else
                merged.Add((r.First, r.Last));
        }

        return merged;
    }

    /// <summary>Removes a player's moves from every month (opt-out).</summary>
    public async Task DeleteForPlayerAsync(long? governorId, long? uid, CancellationToken ct)
    {
        if (governorId is not null)
            await db.ExecuteAsync("DELETE FROM transfer_moves WHERE governor_id = @governorId", new { governorId }, ct);
        if (uid is not null)
            await db.ExecuteAsync("DELETE FROM transfer_moves WHERE uid = @uid", new { uid }, ct);
    }

    /// <summary>
    /// Deletes the moves of players on the removal list, by governor id and by uid; returns the rows deleted. It catches a removal accepted
    /// between a caller's filter and its save.
    /// </summary>
    public async Task<int> DeleteRemovedAsync(CancellationToken ct)
    {
        var deleted = 0;
        // Both tables call the two columns the same. One statement each, so each uses its own index on transfer_moves.
        foreach (var column in new[] { "governor_id", "uid" })
        {
            // The list holds text: it is turned into a number here, never the column of transfer_moves.
            deleted += await db.ExecuteAsync(
                $$"""
                DELETE m FROM player_removals r
                STRAIGHT_JOIN transfer_moves m ON m.{{column}} = CASE WHEN r.{{column}} REGEXP '^[0-9]{1,19}$' THEN CAST(r.{{column}} AS UNSIGNED) END
                """,
                ct: ct
            );
        }

        return deleted;
    }

    /// <summary>Deletes everything of the months before <paramref name="beforeMonth"/>; returns the rows deleted.</summary>
    public async Task<int> PurgeAsync(string beforeMonth, CancellationToken ct)
    {
        var param = new { beforeMonth };
        var deleted = 0;
        int batch;
        do
        {
            batch = await db.ExecuteAsync($"DELETE FROM transfer_moves WHERE month < @beforeMonth LIMIT {PurgeBatch}", param, ct);
            deleted += batch;
        } while (batch == PurgeBatch);

        foreach (var table in new[] { "transfer_loads", "transfer_groups", "transfer_windows" })
            deleted += await db.ExecuteAsync($"DELETE FROM {table} WHERE month < @beforeMonth", param, ct);
        return deleted;
    }

    public async Task<TransferStoreCounts> CountsAsync(CancellationToken ct)
    {
        var r = await db.QuerySingleOrDefaultAsync<CountsRow>(
            """
            SELECT (SELECT COUNT(*) FROM transfer_windows) AS Months,
                   (SELECT COUNT(*) FROM transfer_groups) AS `Groups`,
                   (SELECT COUNT(*) FROM transfer_moves) AS Moves,
                   (SELECT MAX(t.read_utc) FROM (
                        SELECT read_utc FROM transfer_groups
                        UNION ALL
                        SELECT read_utc FROM transfer_loads) t) AS LastReadUtc
            """,
            ct: ct
        );
        return new TransferStoreCounts(r!.Months, r.Groups, r.Moves, AsUtc(r.LastReadUtc));
    }

    /// <summary>
    /// Makes the saves of one month run one after the other, so each sees what the one before it wrote. It must be the transaction's
    /// first statement. Every writer that takes this row takes it before the other transfer tables (<see cref="SaveIndexAsync"/> too),
    /// so no two wait for each other. A month without its row is not held.
    /// </summary>
    private static Task LockMonthAsync(MySqlConnection conn, MySqlTransaction tx, string month, CancellationToken ct) =>
        conn.ExecuteAsync(new CommandDefinition(
            "SELECT month FROM transfer_windows WHERE month = @month FOR UPDATE", new { month }, tx, cancellationToken: ct
        ));

    /// <summary>The month's kingdoms whose stored answer comes from a read that started after <paramref name="started"/>.</summary>
    private static async Task<List<RangeRow>> NewerReadAsync(
        MySqlConnection conn, MySqlTransaction tx, string month, DateTime started, CancellationToken ct
    ) =>
        [
            .. await conn.QueryAsync<RangeRow>(new CommandDefinition(
                """
                SELECT kid AS First, kid AS Last FROM transfer_loads WHERE month = @month AND read_utc > @started
                UNION ALL
                SELECT first_kid, last_kid FROM transfer_groups WHERE month = @month AND read_utc > @started
                """,
                new { month, started },
                tx,
                cancellationToken: ct
            )),
        ];

    /// <summary>
    /// Makes the stored moves of the month's kingdoms <paramref name="firstKid"/> to <paramref name="lastKid"/> equal to the answer, writing only
    /// what differs. A player of the answer who is stored under other kingdoms is updated in place. A move with either end in a kingdom
    /// read later than <paramref name="started"/> is left as it is: not deleted, not overwritten, not added.
    /// </summary>
    private static async Task<int> ReplaceAsync(
        MySqlConnection conn, MySqlTransaction tx, string month, int firstKid, int lastKid, IReadOnlyList<TransferMove> moves, DateTime started,
        CancellationToken ct
    )
    {
        var answer = new Dictionary<long, TransferMove>();
        foreach (var m in moves)
            answer[m.Uid] = Fit(m);

        async Task<IEnumerable<TransferMove>> ReadAsync(string where, object param) =>
            (await conn.QueryAsync<MoveRow>(new CommandDefinition(
                $"SELECT {MoveColumns} FROM transfer_moves WHERE month = @month AND {where}", param, tx, cancellationToken: ct
            ))).Select(r => r.ToMove());

        var stored = (await ReadAsync(
            "(from_kid BETWEEN @firstKid AND @lastKid OR to_kid BETWEEN @firstKid AND @lastKid)", new { month, firstKid, lastKid }
        )).ToDictionary(m => m.Uid);

        var newer = await NewerReadAsync(conn, tx, month, started, ct);
        bool Newer(TransferMove m) => newer.Any(r => m.FromKid >= r.First && m.FromKid <= r.Last || m.ToKid >= r.First && m.ToKid <= r.Last);

        // A stored row of these kingdoms that the answer does not have is gone. In uid order, so two writers lock rows in the same order.
        var gone = stored.Values.Where(m => !answer.ContainsKey(m.Uid) && !Newer(m)).Select(m => m.Uid).Order().ToList();

        // Players of the answer who are stored under other kingdoms, or not at all.
        foreach (var uids in answer.Keys.Where(uid => !stored.ContainsKey(uid)).Order().Chunk(WriteBatch))
        {
            foreach (var m in await ReadAsync("uid IN @uids", new { month, uids }))
                stored[m.Uid] = m;
        }

        var changed = answer.Values
            .Where(m => !Newer(m) && (!stored.TryGetValue(m.Uid, out var old) || old != m && !Newer(old)))
            .OrderBy(m => m.Uid)
            .ToList();

        foreach (var uids in gone.Chunk(WriteBatch))
        {
            await conn.ExecuteAsync(new CommandDefinition(
                "DELETE FROM transfer_moves WHERE month = @month AND uid IN @uids", new { month, uids }, tx, cancellationToken: ct
            ));
        }

        foreach (var rows in changed.Chunk(WriteBatch))
            await UpsertAsync(conn, tx, month, rows, ct);

        return gone.Count + changed.Count;
    }

    private static Task UpsertAsync(MySqlConnection conn, MySqlTransaction tx, string month, IReadOnlyList<TransferMove> rows, CancellationToken ct)
    {
        var sql = new StringBuilder("INSERT INTO transfer_moves (month, uid, governor_id, nick_name, alliance_tag, power, town_center, from_kid, to_kid, seen_utc) VALUES ");
        var param = new DynamicParameters();
        param.Add("month", month);
        for (var i = 0; i < rows.Count; i++)
        {
            var m = rows[i];
            sql.Append(i == 0 ? "" : ",").Append($"(@month, @u{i}, @g{i}, @n{i}, @a{i}, @p{i}, @t{i}, @f{i}, @k{i}, @s{i})");
            param.Add($"u{i}", m.Uid);
            param.Add($"g{i}", m.GovernorId);
            param.Add($"n{i}", m.Name);
            param.Add($"a{i}", m.Tag);
            param.Add($"p{i}", m.Power);
            param.Add($"t{i}", m.TownCenter);
            param.Add($"f{i}", m.FromKid);
            param.Add($"k{i}", m.ToKid);
            param.Add($"s{i}", m.SeenUtc);
        }

        sql.Append(
            " AS new ON DUPLICATE KEY UPDATE governor_id = new.governor_id, nick_name = new.nick_name, alliance_tag = new.alliance_tag, "
                + "power = new.power, town_center = new.town_center, from_kid = new.from_kid, to_kid = new.to_kid, seen_utc = new.seen_utc"
        );
        return conn.ExecuteAsync(new CommandDefinition(sql.ToString(), param, tx, cancellationToken: ct));
    }

    /// <summary>The move as the table will give it back (texts cut to their columns, time to microseconds), so it compares equal next time.</summary>
    private static TransferMove Fit(TransferMove m) =>
        m with
        {
            Name = Cut(m.Name, NameLength),
            Tag = Cut(m.Tag, TagLength),
            SeenUtc = m.SeenUtc is { } seen ? seen.AddTicks(-(seen.Ticks % TimeSpan.TicksPerMicrosecond)) : null,
        };

    /// <summary>At most <paramref name="length"/> characters as MySQL counts them: an emoji is one and is never split.</summary>
    private static string? Cut(string? text, int length) =>
        text is null || text.Length <= length ? text : string.Concat(text.EnumerateRunes().Take(length));

    private static DateTime? Later(DateTime? a, DateTime? b) => a is null || b > a ? b : a;

    private static DateTime? AsUtc(DateTime? value) => value is { } v ? DateTime.SpecifyKind(v, DateTimeKind.Utc) : null;
}
