using Kingshot_Utils.Data;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.History;

public sealed record PlayerDay(
    DateOnly Day,
    long? GovernorId,
    string? Name,
    long? AllianceAid,
    string? AllianceTag,
    long? Power,
    long? Kills,
    int? TcLevel,
    int? Kid = null
);

public sealed record AllianceDay(DateOnly Day, int Kid, string Tag, string? Name, long? Power, int? MemberCount);

/// <summary>One kingdom on one day. The composition columns and <see cref="ActivePlayers"/> are null for days stored before they were recorded.</summary>
public sealed record KingdomDay(
    DateOnly Day,
    long? Power,
    long? PlayerCount,
    long? ActivePlayers = null,
    long? HeroPower = null,
    long? TroopPower = null,
    long? BuildingPower = null,
    long? ResearchPower = null,
    long? PetPower = null,
    long? MasterPower = null
);

/// <summary>Row counts of the history tables (Admin → History).</summary>
public sealed record HistoryCounts(long Players, long Alliances, long Kingdoms, long RosterDays, DateOnly? Oldest, DateOnly? Newest);

/// <summary>Reads the snapshot tables by uid, aid and kingdom (every series oldest first) and prunes old days.</summary>
public sealed class HistoryStore(IMySqlDb db, SummaryCache? cache = null, ISiteSettingsService? settings = null)
{
    private const string CountsCacheKey = "history|counts";

    private static readonly string[] SnapshotTables =
    [
        "player_snapshots",
        "alliance_snapshots",
        "alliance_roster_days",
        "alliance_roster_complete",
        "kingdom_snapshots",
    ];

    private sealed class PlayerRow
    {
        public DateTime Day { get; set; }
        public long? GovernorId { get; set; }
        public string? Name { get; set; }
        public long? AllianceAid { get; set; }
        public string? AllianceTag { get; set; }
        public long? Power { get; set; }
        public long? Kills { get; set; }
        public int? TcLevel { get; set; }
        public int? Kid { get; set; }
    }

    private sealed class AllianceRow
    {
        public DateTime Day { get; set; }
        public int Kid { get; set; }
        public string Tag { get; set; } = "";
        public string? Name { get; set; }
        public long? Power { get; set; }
        public int? MemberCount { get; set; }
    }

    private sealed class KingdomRow
    {
        public DateTime Day { get; set; }
        public long? Power { get; set; }
        public long? PlayerCount { get; set; }
        public long? ActivePlayers { get; set; }
        public long? HeroPower { get; set; }
        public long? TroopPower { get; set; }
        public long? BuildingPower { get; set; }
        public long? ResearchPower { get; set; }
        public long? PetPower { get; set; }
        public long? MasterPower { get; set; }
    }

    private sealed class RosterRow
    {
        public DateTime Day { get; set; }
        public long Uid { get; set; }
    }

    private sealed class MemberRow
    {
        public long Uid { get; set; }
        public DateTime Day { get; set; }
        public long? Power { get; set; }
    }

    private sealed class CountRow
    {
        public long Players { get; set; }
        public long Alliances { get; set; }
        public long Kingdoms { get; set; }
        public long RosterDays { get; set; }
        public DateTime? Oldest { get; set; }
        public DateTime? Newest { get; set; }
    }

    private static DateTime At(DateOnly d) => d.ToDateTime(TimeOnly.MinValue);

    private static DateOnly Day(DateTime d) => DateOnly.FromDateTime(d);

    public async Task<IReadOnlyList<PlayerDay>> PlayerAsync(long uid, DateOnly from, CancellationToken ct)
    {
        var rows = await db.QueryAsync<PlayerRow>(
            "SELECT day AS Day, governor_id AS GovernorId, nick_name AS Name, alliance_aid AS AllianceAid, alliance_tag AS AllianceTag, "
                + "power AS Power, kills AS Kills, tc_level AS TcLevel, kid AS Kid FROM player_snapshots WHERE uid = @uid AND day >= @from ORDER BY day",
            new { uid, from = At(from) },
            readOnly: true,
            ct: ct
        );
        return rows.Select(r => new PlayerDay(Day(r.Day), r.GovernorId, r.Name, r.AllianceAid, r.AllianceTag, r.Power, r.Kills, r.TcLevel, r.Kid))
            .ToList();
    }

    /// <summary>The uid last seen with this governor ID.</summary>
    public Task<long?> UidOfGovernorAsync(long governorId, CancellationToken ct) =>
        db.ExecuteScalarAsync<long?>(
            "SELECT uid FROM player_snapshots WHERE governor_id = @governorId ORDER BY day DESC LIMIT 1",
            new { governorId },
            ct
        );

    public async Task<IReadOnlyList<AllianceDay>> AllianceAsync(long aid, DateOnly from, CancellationToken ct)
    {
        var rows = await db.QueryAsync<AllianceRow>(
            "SELECT day AS Day, kid AS Kid, tag AS Tag, name AS Name, power AS Power, member_count AS MemberCount "
                + "FROM alliance_snapshots WHERE aid = @aid AND day >= @from ORDER BY day",
            new { aid, from = At(from) },
            readOnly: true,
            ct: ct
        );
        return rows.Select(r => new AllianceDay(Day(r.Day), r.Kid, r.Tag, r.Name, r.Power, r.MemberCount)).ToList();
    }

    /// <summary>The aid of the alliance most recently seen with this exact tag in this kingdom (so an old tag still finds it).</summary>
    public Task<long?> AidOfAsync(int kid, string tag, CancellationToken ct) =>
        db.ExecuteScalarAsync<long?>(
            "SELECT aid FROM alliance_snapshots WHERE kid = @kid AND tag = @tag ORDER BY day DESC LIMIT 1",
            new { kid, tag },
            ct
        );

    private sealed class GovernorUidRow
    {
        public long GovernorId { get; set; }
        public long Uid { get; set; }
    }

    /// <summary>The uid last seen with each of these governor IDs, in one query (governor IDs never seen are left out).</summary>
    public async Task<IReadOnlyDictionary<long, long>> UidsOfGovernorsAsync(IReadOnlyCollection<long> governorIds, CancellationToken ct)
    {
        if (governorIds.Count == 0)
            return new Dictionary<long, long>();
        var rows = await db.QueryAsync<GovernorUidRow>(
            "SELECT s.governor_id AS GovernorId, s.uid AS Uid FROM player_snapshots s "
                + "JOIN (SELECT governor_id, MAX(day) AS day FROM player_snapshots WHERE governor_id IN @governorIds GROUP BY governor_id) m "
                + "ON m.governor_id = s.governor_id AND m.day = s.day ORDER BY s.uid",
            new { governorIds },
            readOnly: true,
            ct: ct
        );
        return rows.GroupBy(r => r.GovernorId).ToDictionary(g => g.Key, g => g.First().Uid);
    }

    private sealed class GovernorNameRow
    {
        public string? Name { get; set; }
    }

    /// <summary>Every nickname stored for these governor IDs, snapshots and the name kept with a removal (so a name printed without an ID can be matched to an opted-out player).</summary>
    public async Task<IReadOnlySet<string>> NamesOfGovernorsAsync(IReadOnlyCollection<long> governorIds, CancellationToken ct)
    {
        if (governorIds.Count == 0)
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var rows = await db.QueryAsync<GovernorNameRow>(
            "SELECT nick_name AS Name FROM player_snapshots WHERE governor_id IN @governorIds AND nick_name IS NOT NULL "
                + "UNION SELECT hidden_name FROM player_removals WHERE CAST(governor_id AS UNSIGNED) IN @governorIds AND hidden_name IS NOT NULL",
            new { governorIds },
            readOnly: true,
            ct: ct
        );
        return rows.Select(r => r.Name!.Trim()).Where(n => n.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private sealed class PlayerSeriesRow
    {
        public long Uid { get; set; }
        public DateTime Day { get; set; }
        public string? Name { get; set; }
        public long? Power { get; set; }
    }

    /// <summary>The name and power series of these players since <paramref name="from"/>, oldest first, in one query.</summary>
    public async Task<IReadOnlyDictionary<long, IReadOnlyList<(DateOnly Day, string? Name, long? Power)>>> PlayerSeriesAsync(
        IReadOnlyCollection<long> uids,
        DateOnly from,
        CancellationToken ct
    )
    {
        if (uids.Count == 0)
            return new Dictionary<long, IReadOnlyList<(DateOnly, string?, long?)>>();
        var rows = await db.QueryAsync<PlayerSeriesRow>(
            "SELECT uid AS Uid, day AS Day, nick_name AS Name, power AS Power FROM player_snapshots WHERE uid IN @uids AND day >= @from ORDER BY uid, day",
            new { uids, from = At(from) },
            readOnly: true,
            ct: ct
        );
        return rows.GroupBy(r => r.Uid)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<(DateOnly, string?, long?)>)g.Select(r => (Day(r.Day), r.Name, r.Power)).ToList());
    }

    private sealed class AllianceAidRow
    {
        public int Kid { get; set; }
        public string Tag { get; set; } = "";
        public long Aid { get; set; }
    }

    /// <summary>
    /// The aid of the alliance most recently seen with each of these kingdom and tag pairs, in one query (the tag is matched
    /// without regard to case, as <see cref="AidOfAsync"/> does). Pairs never seen are left out. The keys carry the tag in upper case.
    /// </summary>
    public async Task<IReadOnlyDictionary<(int Kid, string Tag), long>> AidsOfAsync(
        IReadOnlyCollection<(int Kid, string Tag)> alliances,
        CancellationToken ct
    )
    {
        if (alliances.Count == 0)
            return new Dictionary<(int, string), long>();
        var kids = alliances.Select(a => a.Kid).Distinct().ToList();
        var tags = alliances.Select(a => a.Tag).Distinct(StringComparer.Ordinal).ToList();
        var rows = await db.QueryAsync<AllianceAidRow>(
            "SELECT s.kid AS Kid, s.tag AS Tag, s.aid AS Aid FROM alliance_snapshots s "
                + "JOIN (SELECT kid, tag, MAX(day) AS day FROM alliance_snapshots WHERE kid IN @kids AND tag IN @tags GROUP BY kid, tag) m "
                + "ON m.kid = s.kid AND m.tag = s.tag AND m.day = s.day ORDER BY s.aid",
            new { kids, tags },
            readOnly: true,
            ct: ct
        );
        var wanted = alliances.Select(a => (a.Kid, a.Tag)).ToHashSet();
        return rows.Where(r => wanted.Contains((r.Kid, r.Tag)))
            .GroupBy(r => (r.Kid, r.Tag))
            .ToDictionary(g => g.Key, g => g.First().Aid);
    }

    private sealed class AllianceSeriesRow
    {
        public long Aid { get; set; }
        public DateTime Day { get; set; }
        public string? Name { get; set; }
        public long? Power { get; set; }
    }

    /// <summary>The name and power series of these alliances since <paramref name="from"/>, oldest first, in one query.</summary>
    public async Task<IReadOnlyDictionary<long, IReadOnlyList<(DateOnly Day, string? Name, long? Power)>>> AllianceSeriesAsync(
        IReadOnlyCollection<long> aids,
        DateOnly from,
        CancellationToken ct
    )
    {
        if (aids.Count == 0)
            return new Dictionary<long, IReadOnlyList<(DateOnly, string?, long?)>>();
        var rows = await db.QueryAsync<AllianceSeriesRow>(
            "SELECT aid AS Aid, day AS Day, name AS Name, power AS Power FROM alliance_snapshots WHERE aid IN @aids AND day >= @from ORDER BY aid, day",
            new { aids, from = At(from) },
            readOnly: true,
            ct: ct
        );
        return rows.GroupBy(r => r.Aid)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<(DateOnly, string?, long?)>)g.Select(r => (Day(r.Day), r.Name, r.Power)).ToList());
    }

    public async Task<IReadOnlyList<KingdomDay>> KingdomAsync(int kid, DateOnly from, CancellationToken ct)
    {
        var rows = await db.QueryAsync<KingdomRow>(
            "SELECT day AS Day, power AS Power, player_count AS PlayerCount, active_players AS ActivePlayers, hero_power AS HeroPower, "
                + "troop_power AS TroopPower, building_power AS BuildingPower, research_power AS ResearchPower, pet_power AS PetPower, "
                + "master_power AS MasterPower FROM kingdom_snapshots WHERE kid = @kid AND day >= @from ORDER BY day",
            new { kid, from = At(from) },
            readOnly: true,
            ct: ct
        );
        return rows.Select(r => new KingdomDay(
                Day(r.Day),
                r.Power,
                r.PlayerCount,
                r.ActivePlayers,
                r.HeroPower,
                r.TroopPower,
                r.BuildingPower,
                r.ResearchPower,
                r.PetPower,
                r.MasterPower
            ))
            .ToList();
    }

    /// <summary>The membership on each day with a complete roster, oldest first.</summary>
    public async Task<IReadOnlyList<(DateOnly Day, IReadOnlySet<long> Members)>> RosterDaysAsync(
        long aid,
        DateOnly from,
        CancellationToken ct
    )
    {
        var rows = await db.QueryAsync<RosterRow>(
            "SELECT r.day AS Day, r.uid AS Uid FROM alliance_roster_days r "
                + "JOIN alliance_roster_complete c ON c.aid = r.aid AND c.day = r.day WHERE r.aid = @aid AND r.day >= @from ORDER BY r.day",
            new { aid, from = At(from) },
            readOnly: true,
            ct: ct
        );
        return rows.GroupBy(r => r.Day)
            .OrderBy(g => g.Key)
            .Select(g => (Day(g.Key), (IReadOnlySet<long>)g.Select(r => r.Uid).ToHashSet()))
            .ToList();
    }

    /// <summary>The power series of everyone snapshotted in this alliance since <paramref name="from"/>, by uid.</summary>
    public async Task<IReadOnlyDictionary<long, IReadOnlyList<Point>>> MemberPowerAsync(long aid, DateOnly from, CancellationToken ct)
    {
        var rows = await db.QueryAsync<MemberRow>(
            "SELECT uid AS Uid, day AS Day, power AS Power FROM player_snapshots WHERE alliance_aid = @aid AND day >= @from ORDER BY uid, day",
            new { aid, from = At(from) },
            readOnly: true,
            ct: ct
        );
        return rows.GroupBy(r => r.Uid)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<Point>)g.Select(r => new Point(Day(r.Day), r.Power)).ToList());
    }

    /// <summary>The power series of these players since <paramref name="from"/>, whatever alliance they were in.</summary>
    public async Task<IReadOnlyDictionary<long, IReadOnlyList<Point>>> PowerOfAsync(
        IReadOnlyCollection<long> uids,
        DateOnly from,
        CancellationToken ct
    )
    {
        if (uids.Count == 0)
            return new Dictionary<long, IReadOnlyList<Point>>();
        var rows = await db.QueryAsync<MemberRow>(
            "SELECT uid AS Uid, day AS Day, power AS Power FROM player_snapshots WHERE uid IN @uids AND day >= @from ORDER BY uid, day",
            new { uids, from = At(from) },
            readOnly: true,
            ct: ct
        );
        return rows.GroupBy(r => r.Uid)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<Point>)g.Select(r => new Point(Day(r.Day), r.Power)).ToList());
    }

    /// <summary>The earliest stored snapshot day of each of these players (uids never stored are left out).</summary>
    public async Task<IReadOnlyDictionary<long, DateOnly>> FirstDayOfAsync(IReadOnlyCollection<long> uids, CancellationToken ct)
    {
        if (uids.Count == 0)
            return new Dictionary<long, DateOnly>();
        var rows = await db.QueryAsync<MemberRow>(
            "SELECT uid AS Uid, MIN(day) AS Day FROM player_snapshots WHERE uid IN @uids GROUP BY uid",
            new { uids },
            readOnly: true,
            ct: ct
        );
        return rows.ToDictionary(r => r.Uid, r => Day(r.Day));
    }

    /// <summary>Deletes every snapshot row older than <paramref name="before"/>; returns how many rows went.</summary>
    public async Task<int> PruneAsync(DateOnly before, CancellationToken ct)
    {
        var deleted = 0;
        foreach (var table in SnapshotTables)
            deleted += await db.ExecuteAsync($"DELETE FROM {table} WHERE day < @before", new { before = At(before) }, ct);
        InvalidateCounts();
        return deleted;
    }

    /// <summary>
    /// The row counts of the snapshot tables (the counting is slow on big tables). Kept for
    /// <see cref="SiteSettings.HistoryCountsCacheSeconds"/> seconds (0 = always count afresh), and dropped by
    /// <see cref="InvalidateCounts"/> whenever snapshots are written, pruned or wiped.
    /// </summary>
    public async Task<HistoryCounts> CountsAsync(CancellationToken ct)
    {
        if (cache is null || settings is null)
            return await CountAsync(ct);
        var seconds = (await settings.GetAsync(ct)).HistoryCountsCacheSeconds;
        if (seconds <= 0)
            return await CountAsync(ct); // not shared: this caller owns the query
        // The count is shared by every caller waiting on it, so it must not run on the first caller's token: that caller
        // leaving would cancel it for the rest. Each caller stops waiting on its own token instead.
        return await cache.GetOrAddAsync(CountsCacheKey, TimeSpan.FromSeconds(seconds), () => CountAsync(CancellationToken.None), ct);
    }

    /// <summary>Forgets the cached counts: the snapshot tables changed.</summary>
    public void InvalidateCounts() => cache?.Remove(CountsCacheKey);

    private async Task<HistoryCounts> CountAsync(CancellationToken ct)
    {
        var r = await db.QuerySingleOrDefaultAsync<CountRow>(
            """
            SELECT (SELECT COUNT(*) FROM player_snapshots) AS Players, (SELECT COUNT(*) FROM alliance_snapshots) AS Alliances,
                (SELECT COUNT(*) FROM kingdom_snapshots) AS Kingdoms, (SELECT COUNT(*) FROM alliance_roster_complete) AS RosterDays,
                (SELECT MIN(day) FROM player_snapshots) AS Oldest, (SELECT MAX(day) FROM player_snapshots) AS Newest
            """,
            readOnly: true,
            ct: ct
        );
        return r is null
            ? new HistoryCounts(0, 0, 0, 0, null, null)
            : new HistoryCounts(
                r.Players,
                r.Alliances,
                r.Kingdoms,
                r.RosterDays,
                r.Oldest is { } o ? Day(o) : null,
                r.Newest is { } n ? Day(n) : null
            );
    }

    private const string LastJobDayName = "snapshot.lastDay";

    /// <summary>The last UTC day the snapshot job finished, kept in <c>crawl_state</c> so a restart does not repeat it.</summary>
    public async Task<DateOnly?> LastJobDayAsync(CancellationToken ct)
    {
        var value = await db.QuerySingleOrDefaultAsync<string>("SELECT value FROM crawl_state WHERE name = @name", new { name = LastJobDayName }, ct: ct);
        return DateOnly.TryParseExact(value, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var d)
            ? d
            : null;
    }

    public Task SetLastJobDayAsync(DateOnly day, DateTimeOffset now, CancellationToken ct) =>
        db.ExecuteAsync(
            "INSERT INTO crawl_state (name, value, updated_utc) VALUES (@name, @value, @now) AS new "
                + "ON DUPLICATE KEY UPDATE value = new.value, updated_utc = new.updated_utc",
            new
            {
                name = LastJobDayName,
                value = day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                now = now.UtcDateTime,
            },
            ct
        );

    /// <summary>Whether this alliance already has a snapshot for <paramref name="day"/>.</summary>
    public async Task<bool> HasAllianceDayAsync(long aid, DateOnly day, CancellationToken ct) =>
        await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM alliance_snapshots WHERE aid = @aid AND day = @day", new { aid, day = At(day) }, ct) > 0;

    /// <summary>Whether this kingdom already has a snapshot for <paramref name="day"/>.</summary>
    public async Task<bool> HasKingdomDayAsync(int kid, DateOnly day, CancellationToken ct) =>
        await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM kingdom_snapshots WHERE kid = @kid AND day = @day", new { kid, day = At(day) }, ct) > 0;

    /// <summary>Whether this player (by uid, or by governor ID when the uid is unknown) has a snapshot for <paramref name="day"/>.</summary>
    public async Task<bool> HasPlayerDayAsync(long? uid, long? governorId, DateOnly day, CancellationToken ct) =>
        (uid ?? governorId) is not null
        && await db.ExecuteScalarAsync<long>(
            uid is not null
                ? "SELECT COUNT(*) FROM player_snapshots WHERE uid = @uid AND day = @day"
                : "SELECT COUNT(*) FROM player_snapshots WHERE governor_id = @governorId AND day = @day",
            new
            {
                uid,
                governorId,
                day = At(day),
            },
            ct
        ) > 0;

    private sealed class GidRow
    {
        public long Uid { get; set; }
        public long GovernorId { get; set; }
    }

    /// <summary>The governor ID last seen for each of these uids (uids never seen with one are left out).</summary>
    public async Task<IReadOnlyDictionary<long, long>> GovernorIdsOfAsync(IReadOnlyCollection<long> uids, CancellationToken ct)
    {
        if (uids.Count == 0)
            return new Dictionary<long, long>();
        var rows = await db.QueryAsync<GidRow>(
            "SELECT s.uid AS Uid, s.governor_id AS GovernorId FROM player_snapshots s "
                + "JOIN (SELECT uid, MAX(day) AS day FROM player_snapshots WHERE uid IN @uids AND governor_id IS NOT NULL GROUP BY uid) m "
                + "ON m.uid = s.uid AND m.day = s.day",
            new { uids },
            ct: ct
        );
        return rows.ToDictionary(r => r.Uid, r => r.GovernorId);
    }

    private sealed class LatestRow
    {
        public long Uid { get; set; }
        public long? GovernorId { get; set; }
        public string? Name { get; set; }
        public long? Power { get; set; }
        public long? AllianceAid { get; set; }
        public DateTime Day { get; set; }
    }

    /// <summary>The latest snapshot of each of these players.</summary>
    public async Task<IReadOnlyDictionary<long, (long? GovernorId, string? Name, long? Power, long? AllianceAid, DateOnly Day)>> LatestAsync(
        IReadOnlyCollection<long> uids,
        CancellationToken ct
    )
    {
        if (uids.Count == 0)
            return new Dictionary<long, (long?, string?, long?, long?, DateOnly)>();
        var rows = await db.QueryAsync<LatestRow>(
            "SELECT s.uid AS Uid, s.governor_id AS GovernorId, s.nick_name AS Name, s.power AS Power, s.alliance_aid AS AllianceAid, s.day AS Day "
                + "FROM player_snapshots s JOIN (SELECT uid, MAX(day) AS day FROM player_snapshots WHERE uid IN @uids GROUP BY uid) m "
                + "ON m.uid = s.uid AND m.day = s.day",
            new { uids },
            readOnly: true,
            ct: ct
        );
        return rows.ToDictionary(r => r.Uid, r => (r.GovernorId, r.Name, r.Power, r.AllianceAid, Day(r.Day)));
    }

    /// <summary>Everyone whose latest snapshot day in this alliance is its latest day (for alliances without a complete roster).</summary>
    public Task<IReadOnlyList<long>> MembersOnLatestDayAsync(long aid, CancellationToken ct) =>
        db.QueryAsync<long>(
            "SELECT uid FROM player_snapshots WHERE alliance_aid = @aid AND day = (SELECT MAX(day) FROM player_snapshots WHERE alliance_aid = @aid)",
            new { aid },
            readOnly: true,
            ct: ct
        );

    /// <summary>The kills and town-centre series of these players since <paramref name="from"/>.</summary>
    public async Task<IReadOnlyDictionary<long, (IReadOnlyList<Point> Kills, IReadOnlyList<Point> TcLevel)>> SignalsOfAsync(
        IReadOnlyCollection<long> uids,
        DateOnly from,
        CancellationToken ct
    )
    {
        if (uids.Count == 0)
            return new Dictionary<long, (IReadOnlyList<Point>, IReadOnlyList<Point>)>();
        var rows = await db.QueryAsync<SignalRow>(
            "SELECT uid AS Uid, day AS Day, kills AS Kills, tc_level AS TcLevel FROM player_snapshots WHERE uid IN @uids AND day >= @from ORDER BY uid, day",
            new { uids, from = At(from) },
            readOnly: true,
            ct: ct
        );
        return rows.GroupBy(r => r.Uid)
            .ToDictionary(
                g => g.Key,
                g =>
                    (
                        (IReadOnlyList<Point>)g.Select(r => new Point(Day(r.Day), r.Kills)).ToList(),
                        (IReadOnlyList<Point>)g.Select(r => new Point(Day(r.Day), (long?)r.TcLevel)).ToList()
                    )
            );
    }

    private sealed class SignalRow
    {
        public long Uid { get; set; }
        public DateTime Day { get; set; }
        public long? Kills { get; set; }
        public int? TcLevel { get; set; }
    }
}
