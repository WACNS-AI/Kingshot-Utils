using Kingshot_Utils.Features.Privacy;
using Kingshot_Utils.Data;
using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Paging;
using Kingshot_Utils.Features.SitePages;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.BearHunt;

/// <summary>A hunt's results were saved (typed or imported). A bot would announce them; nothing consumes it yet.</summary>
public sealed record BearHuntResultsSaved(long HuntId, DateTime HuntUtc, long? TotalDamage, int Joined, DateTime OccurredUtc)
    : IDomainEvent;

/// <summary>The owner's changes to one line, as typed on the hunt page. Null numbers clear the value.</summary>
public sealed record EntryEdit(long Id, bool Expected, bool? Joined, long? Damage, int? Rank, int? Row);

/// <summary>
/// Hunts and their per-player lines. Players on the removal list are never added. Every write that changes results
/// raises <see cref="BearHuntResultsSaved"/>.
/// </summary>
[ListsPlayers(PrivacySurface.Board)]
public sealed class BearHuntStore(IMySqlDb db, IDomainEventPublisher events, TimeProvider time, Kingshot_Utils.Features.Privacy.IPlayerPrivacy privacy)
{
    public const int MaxNote = 500;
    public const int MaxName = 64;

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    private static DateTime Utc(DateTime d) => DateTime.SpecifyKind(d, DateTimeKind.Utc);

    private sealed class HuntRow
    {
        public long Id { get; set; }
        public DateTime HuntUtc { get; set; }
        public long? EventId { get; set; }
        public int? Trap { get; set; }
        public string? Note { get; set; }
        public DateTime UpdatedUtc { get; set; }

        public Hunt ToHunt() => new(Id, Utc(HuntUtc), EventId, Trap, Note, Utc(UpdatedUtc));
    }

    private sealed class EntryRow
    {
        public long Id { get; set; }
        public long HuntId { get; set; }
        public string PlayerKey { get; set; } = "";
        public string? GovernorId { get; set; }
        public string? Name { get; set; }
        public bool Expected { get; set; }
        public bool? Joined { get; set; }
        public long? Damage { get; set; }
        public int? RankNo { get; set; }
        public int? RowNo { get; set; }

        public HuntEntry ToEntry() => new(Id, HuntId, PlayerKey, GovernorId, Name, Expected, Joined, Damage, RankNo, RowNo);
    }

    private sealed class SummaryRow
    {
        public long Expected { get; set; }
        public long Joined { get; set; }
        public long Marked { get; set; }
        public long DamageCount { get; set; }
        public long? TotalDamage { get; set; }
    }

    private const string HuntColumns =
        "id AS Id, hunt_utc AS HuntUtc, event_id AS EventId, trap AS Trap, note AS Note, updated_utc AS UpdatedUtc";

    private const string EntryColumns =
        "id AS Id, hunt_id AS HuntId, player_key AS PlayerKey, governor_id AS GovernorId, name AS Name, expected AS Expected, "
        + "joined AS Joined, damage AS Damage, rank_no AS RankNo, row_no AS RowNo";

    private static string? CleanNote(string? note) => string.IsNullOrWhiteSpace(note) ? null : note.Trim();

    // ------------------------------------------------------------------ hunts --

    public async Task<Hunt> CreateAsync(DateTime huntUtc, int? trap, string? note, long? eventId, CancellationToken ct = default)
    {
        var id = await db.ExecuteScalarAsync<long>(
            """
            INSERT INTO bear_hunts (hunt_utc, event_id, trap, note, created_utc, updated_utc) VALUES (@huntUtc, @eventId, @trap, @note, @now, @now);
            SELECT LAST_INSERT_ID();
            """,
            new
            {
                huntUtc = Utc(huntUtc),
                eventId,
                trap,
                note = CleanNote(note),
                now = Now,
            },
            ct
        );
        return (await GetAsync(id, ct))!;
    }

    /// <summary>True when a hunt is already recorded at exactly this time (the mapping makes an unlinked hunt only once).</summary>
    public async Task<bool> ExistsAtAsync(DateTime huntUtc, CancellationToken ct = default) =>
        await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM bear_hunts WHERE hunt_utc = @huntUtc", new { huntUtc = Utc(huntUtc) }, ct) > 0;

    /// <summary>The hunt linked to an event follows the event's new start.</summary>
    public async Task<bool> MoveLinkedAsync(long eventId, DateTime huntUtc, CancellationToken ct = default) =>
        await db.ExecuteAsync(
            "UPDATE bear_hunts SET hunt_utc = @huntUtc, updated_utc = @now WHERE event_id = @eventId",
            new
            {
                eventId,
                huntUtc = Utc(huntUtc),
                now = Now,
            },
            ct
        ) > 0;

    public async Task<Hunt?> GetAsync(long id, CancellationToken ct = default) =>
        (await db.QuerySingleOrDefaultAsync<HuntRow>($"SELECT {HuntColumns} FROM bear_hunts WHERE id = @id", new { id }, ct: ct))?.ToHunt();

    /// <summary>The latest hunts, newest first.</summary>
    public async Task<IReadOnlyList<Hunt>> RecentAsync(int limit, CancellationToken ct = default) =>
        (
            await db.QueryAsync<HuntRow>(
                $"SELECT {HuntColumns} FROM bear_hunts ORDER BY hunt_utc DESC, id DESC LIMIT @limit",
                new { limit = Math.Max(1, limit) },
                ct: ct
            )
        )
            .Select(r => r.ToHunt())
            .ToList();

    /// <summary>The hunts not linked to an event that start in [<paramref name="fromUtc"/>, <paramref name="toUtc"/>), by time, at most <paramref name="limit"/> (the schedule lists these; linked ones ride on their event).</summary>
    public async Task<IReadOnlyList<Hunt>> UnlinkedBetweenAsync(DateTime fromUtc, DateTime toUtc, int limit, CancellationToken ct = default) =>
        (
            await db.QueryAsync<HuntRow>(
                $"SELECT {HuntColumns} FROM bear_hunts WHERE event_id IS NULL AND hunt_utc >= @fromUtc AND hunt_utc < @toUtc ORDER BY hunt_utc, id LIMIT @limit",
                new
                {
                    fromUtc,
                    toUtc,
                    limit = Math.Max(1, limit),
                },
                ct: ct
            )
        )
            .Select(r => r.ToHunt())
            .ToList();

    /// <summary>The hunt id of each of these events that has one (the lowest id when an event has several).</summary>
    public async Task<IReadOnlyDictionary<long, long>> HuntIdsByEventAsync(IReadOnlyCollection<long> eventIds, CancellationToken ct = default)
    {
        if (eventIds.Count == 0)
            return new Dictionary<long, long>();
        var rows = await db.QueryAsync<(long EventId, long HuntId)>(
            "SELECT event_id, MIN(id) FROM bear_hunts WHERE event_id IN @eventIds GROUP BY event_id",
            new { eventIds },
            ct: ct
        );
        return rows.ToDictionary(r => r.EventId, r => r.HuntId);
    }

    public async Task<long> CountAsync(CancellationToken ct = default) =>
        await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM bear_hunts", null, ct);

    /// <summary>One page of hunts, newest first, with the total.</summary>
    public async Task<Paged<Hunt>> HuntsPageAsync(PageRequest page, CancellationToken ct = default)
    {
        var total = await CountAsync(ct);
        page = page.ClampTo(total);
        var rows = await db.QueryAsync<HuntRow>(
            $"SELECT {HuntColumns} FROM bear_hunts ORDER BY hunt_utc DESC, id DESC LIMIT @Size OFFSET @Offset",
            new { page.Size, page.Offset },
            ct: ct
        );
        return Paged<Hunt>.Of(rows.Select(r => r.ToHunt()).ToList(), total, page);
    }

    public async Task<bool> UpdateAsync(long id, DateTime huntUtc, int? trap, string? note, CancellationToken ct = default) =>
        await db.ExecuteAsync(
            "UPDATE bear_hunts SET hunt_utc = @huntUtc, trap = @trap, note = @note, updated_utc = @now WHERE id = @id",
            new
            {
                id,
                huntUtc = Utc(huntUtc),
                trap,
                note = CleanNote(note),
                now = Now,
            },
            ct
        ) > 0;

    public async Task<bool> DeleteAsync(long id, CancellationToken ct = default) =>
        await db.ExecuteAsync("DELETE FROM bear_hunts WHERE id = @id", new { id }, ct) > 0;

    // ------------------------------------------------------------------ entries --

    public async Task<IReadOnlyList<HuntEntry>> EntriesAsync(long huntId, CancellationToken ct = default) =>
        await EntriesForAsync([huntId], ct);

    /// <summary>Lines of several hunts, best damage first, then name.</summary>
    public async Task<IReadOnlyList<HuntEntry>> EntriesForAsync(IEnumerable<long> huntIds, CancellationToken ct = default)
    {
        var ids = huntIds.Distinct().ToList();
        if (ids.Count == 0)
            return [];
        return (
            await db.QueryAsync<EntryRow>(
                $"SELECT {EntryColumns} FROM bear_hunt_entries WHERE hunt_id IN @ids ORDER BY damage IS NULL, damage DESC, rank_no IS NULL, rank_no, name, id",
                new { ids },
                ct: ct
            )
        )
            .Select(r => r.ToEntry())
            .ToList();
    }

    /// <summary>
    /// One page of a hunt's lines in the order of <paramref name="sort"/>: "rank" or "row"; anything else is "damage".
    /// The ORDER BY text comes from this switch only, never from the input.
    /// </summary>
    public async Task<Paged<HuntEntry>> EntriesPageAsync(long huntId, string sort, PageRequest page, CancellationToken ct = default)
    {
        var order = sort switch
        {
            "rank" => "rank_no IS NULL, rank_no, damage IS NULL, damage DESC, name, id",
            "row" => "row_no IS NULL, row_no, damage IS NULL, damage DESC, name, id",
            _ => "damage IS NULL, damage DESC, rank_no IS NULL, rank_no, name, id",
        };
        var total = await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM bear_hunt_entries WHERE hunt_id = @huntId", new { huntId }, ct);
        page = page.ClampTo(total);
        var rows = await db.QueryAsync<EntryRow>(
            $"SELECT {EntryColumns} FROM bear_hunt_entries WHERE hunt_id = @huntId ORDER BY {order} LIMIT @Size OFFSET @Offset",
            new
            {
                huntId,
                page.Size,
                page.Offset,
            },
            ct: ct
        );
        return Paged<HuntEntry>.Of(rows.Select(r => r.ToEntry()).ToList(), total, page);
    }

    /// <summary>A hunt's headline numbers in one query; the same figures as <see cref="BearHuntStats.Summarize"/>.</summary>
    public async Task<HuntSummary> SummaryAsync(Hunt hunt, CancellationToken ct = default)
    {
        var row = (
            await db.QuerySingleOrDefaultAsync<SummaryRow>(
                "SELECT COALESCE(SUM(expected),0) AS Expected, COALESCE(SUM(joined = TRUE),0) AS Joined, COUNT(joined) AS Marked, "
                    + "COUNT(damage) AS DamageCount, SUM(damage) AS TotalDamage FROM bear_hunt_entries WHERE hunt_id = @id",
                new { id = hunt.Id },
                ct: ct
            )
        )!;
        return new HuntSummary(hunt, (int)row.Expected, (int)row.Joined, (int)row.Marked, row.DamageCount == 0 ? null : row.TotalDamage);
    }

    public async Task<HuntEntry?> GetEntryAsync(long id, CancellationToken ct = default) =>
        (
            await db.QuerySingleOrDefaultAsync<EntryRow>($"SELECT {EntryColumns} FROM bear_hunt_entries WHERE id = @id", new { id }, ct: ct)
        )?.ToEntry();

    /// <summary>Adds one expected player. False when the line already exists, the player was removed, or there is no name and no ID.</summary>
    public async Task<bool> AddAsync(long huntId, string? name, string? governorId, SiteSettings s, CancellationToken ct = default)
    {
        name = CleanName(name);
        governorId = string.IsNullOrWhiteSpace(governorId) ? null : governorId.Trim();
        if (name is null && governorId is null)
            return false;
        if (governorId is null && name is not null)
            governorId = (await HomeIdsByNameAsync([name], s, ct)).GetValueOrDefault(name.ToLowerInvariant());
        else if (governorId is not null && name is null)
            name = await NameOfAsync(governorId, ct);
        return await InsertAsync(huntId, governorId, name, true, null, null, null, null, ct);
    }

    /// <summary>Starts the roster from an event's sign-ups: everyone expected, attendance carried over when the owner marked it.</summary>
    public async Task<int> FromSignupsAsync(long huntId, IReadOnlyList<Signup> signups, CancellationToken ct = default)
    {
        var added = 0;
        foreach (var s in signups)
        {
            bool? joined = s.Attendance switch
            {
                SignupService.Joined => true,
                SignupService.NoShow => false,
                _ => null,
            };
            if (await InsertAsync(huntId, s.GovernorId, CleanName(s.Nickname), true, joined, null, null, null, ct))
                added++;
        }

        return added;
    }

    /// <summary>
    /// Copies the roster and rows of the hunt before <paramref name="hunt"/> (the same trap first when it has one),
    /// with attendance, damage and rank reset. Returns how many lines were copied, or null when there is no earlier hunt.
    /// </summary>
    public async Task<int?> CopyPreviousAsync(Hunt hunt, CancellationToken ct = default)
    {
        var previousId =
            (
                hunt.Trap is { } trap
                    ? await db.ExecuteScalarAsync<long?>(
                        "SELECT id FROM bear_hunts WHERE id <> @id AND trap = @trap AND hunt_utc <= @at ORDER BY hunt_utc DESC, id DESC LIMIT 1",
                        new
                        {
                            id = hunt.Id,
                            trap,
                            at = hunt.HuntUtc,
                        },
                        ct
                    )
                    : null
            )
            ?? await db.ExecuteScalarAsync<long?>(
                "SELECT id FROM bear_hunts WHERE id <> @id AND hunt_utc <= @at ORDER BY hunt_utc DESC, id DESC LIMIT 1",
                new { id = hunt.Id, at = hunt.HuntUtc },
                ct
            );
        if (previousId is null)
            return null;
        var copied = 0;
        foreach (var e in await EntriesAsync(previousId.Value, ct))
        {
            if (await InsertAsync(hunt.Id, e.GovernorId, e.Name, e.Expected, null, null, null, e.Row, ct))
                copied++;
        }

        return copied;
    }

    /// <summary>Adds every stored member of the home alliance(s) in the home kingdom as expected. Returns how many were added.</summary>
    public async Task<int> AddHomeAllianceAsync(long huntId, SiteSettings s, CancellationToken ct = default)
    {
        var tags = SignupService.HomeAllianceTags(s);
        if (s.HomeKingdomId is not { } kid || tags.Count == 0)
            return 0;
        var members = await db.QueryAsync<(long GovernorId, string NickName)>(
            "SELECT governor_id AS GovernorId, nick_name AS NickName FROM search_players WHERE kid = @kid AND alliance_tag IN @tags ORDER BY power DESC",
            new { kid, tags = tags.ToList() },
            ct: ct
        );
        var added = 0;
        foreach (var m in members)
        {
            if (
                await InsertAsync(
                    huntId,
                    m.GovernorId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    CleanName(m.NickName),
                    true,
                    null,
                    null,
                    null,
                    null,
                    ct
                )
            )
                added++;
        }

        return added;
    }

    /// <summary>Saves the owner's edits of several lines of one hunt; lines of other hunts are ignored.</summary>
    public async Task SaveEntriesAsync(Hunt hunt, IReadOnlyList<EntryEdit> edits, CancellationToken ct = default)
    {
        foreach (var e in edits)
        {
            await db.ExecuteAsync(
                """
                UPDATE bear_hunt_entries SET expected = @Expected, joined = @Joined, damage = @Damage, rank_no = @Rank, row_no = @Row, updated_utc = @now
                WHERE id = @Id AND hunt_id = @huntId
                """,
                new
                {
                    e.Id,
                    e.Expected,
                    e.Joined,
                    e.Damage,
                    e.Rank,
                    e.Row,
                    now = Now,
                    huntId = hunt.Id,
                },
                ct
            );
        }

        await RaiseSavedAsync(hunt, ct);
    }

    /// <summary>
    /// Merges imported rows into the hunt. A row matches a line by governor ID, else by name (any case), else by the
    /// governor ID found for that name in the home alliance; a match gets the row's values, the rest are added as not
    /// expected. A row with damage and no joined column counts as joined. Invalid rows are skipped.
    /// </summary>
    public async Task<(int Updated, int Added)> ApplyImportAsync(
        Hunt hunt,
        IReadOnlyList<ImportRow> rows,
        SiteSettings s,
        CancellationToken ct = default
    )
    {
        var existing = (await EntriesAsync(hunt.Id, ct)).ToList();
        var valid = rows.Where(r => !r.Invalid).ToList();
        var lookup = await HomeIdsByNameAsync(valid.Where(r => r.GovernorId is null && r.Name is not null).Select(r => r.Name!), s, ct);
        var (updated, added) = (0, 0);
        foreach (var r in valid)
        {
            var name = CleanName(r.Name);
            var gid = r.GovernorId ?? (name is null ? null : lookup.GetValueOrDefault(name.ToLowerInvariant()));
            var match =
                (gid is null ? null : existing.FirstOrDefault(e => e.GovernorId == gid))
                ?? (name is null ? null : existing.FirstOrDefault(e =>
                    (gid is null || e.GovernorId is null) && string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase)));
            var joinedFromDamage = r.Damage > 0 ? true : (bool?)null;
            if (match is not null)
            {
                var resolvedId = match.GovernorId ?? gid;
                if (resolvedId is not null && await privacy.IsOptedOutAsync(resolvedId, null, ct))
                    continue;
                var joined = r.Joined ?? joinedFromDamage ?? match.Joined;
                var next = match with
                {
                    GovernorId = resolvedId,
                    PlayerKey = resolvedId is not null ? HuntEntry.KeyFor(resolvedId, null) : match.PlayerKey,
                    Name = name ?? match.Name,
                    Joined = joined,
                    Damage = r.Damage ?? match.Damage,
                    Rank = r.Rank ?? match.Rank,
                    Row = r.Row ?? match.Row,
                };
                await db.ExecuteAsync(
                    """
                    UPDATE bear_hunt_entries SET governor_id = @GovernorId, player_key = @PlayerKey, name = @Name,
                        joined = @Joined, damage = @Damage, rank_no = @Rank,
                        row_no = @Row, updated_utc = @now
                    WHERE id = @Id
                    """,
                    new
                    {
                        next.GovernorId,
                        next.PlayerKey,
                        next.Name,
                        next.Joined,
                        next.Damage,
                        next.Rank,
                        next.Row,
                        next.Id,
                        now = Now,
                    },
                    ct
                );
                existing[existing.IndexOf(match)] = next;
                updated++;
            }
            else if (await InsertAsync(hunt.Id, gid, name, false, r.Joined ?? joinedFromDamage, r.Damage, r.Rank, r.Row, ct))
            {
                var key = HuntEntry.KeyFor(gid, name);
                var insertedId = await db.ExecuteScalarAsync<long?>(
                    "SELECT id FROM bear_hunt_entries WHERE hunt_id = @huntId AND player_key = @key",
                    new { huntId = hunt.Id, key },
                    ct);
                if (insertedId is null)
                    continue;
                existing.Add(
                    new HuntEntry(
                        insertedId.Value,
                        hunt.Id,
                        HuntEntry.KeyFor(gid, name),
                        gid,
                        name,
                        false,
                        r.Joined ?? joinedFromDamage,
                        r.Damage,
                        r.Rank,
                        r.Row
                    )
                );
                added++;
            }
        }

        await RaiseSavedAsync(hunt, ct);
        return (updated, added);
    }

    public async Task<bool> RemoveEntryAsync(long huntId, long entryId, CancellationToken ct = default) =>
        await db.ExecuteAsync("DELETE FROM bear_hunt_entries WHERE id = @entryId AND hunt_id = @huntId", new { entryId, huntId }, ct) > 0;

    // ------------------------------------------------------------------ helpers --

    private async Task<bool> InsertAsync(
        long huntId,
        string? governorId,
        string? name,
        bool expected,
        bool? joined,
        long? damage,
        int? rank,
        int? row,
        CancellationToken ct
    )
    {
        if (governorId is null && name is null)
            return false;
        if (governorId is not null && await privacy.IsOptedOutAsync(governorId, null, ct))
            return false;
        var now = Now;
        return await db.ExecuteAsync(
                """
                INSERT IGNORE INTO bear_hunt_entries (hunt_id, player_key, governor_id, name, expected, joined, damage, rank_no, row_no, created_utc, updated_utc)
                VALUES (@huntId, @key, @governorId, @name, @expected, @joined, @damage, @rank, @row, @now, @now)
                """,
                new
                {
                    huntId,
                    key = HuntEntry.KeyFor(governorId, name),
                    governorId,
                    name,
                    expected,
                    joined,
                    damage,
                    rank,
                    row,
                    now,
                },
                ct
            ) > 0;
    }

    private async Task RaiseSavedAsync(Hunt hunt, CancellationToken ct)
    {
        var summary = BearHuntStats.Summarize(hunt, await EntriesAsync(hunt.Id, ct));
        await db.ExecuteAsync("UPDATE bear_hunts SET updated_utc = @now WHERE id = @id", new { id = hunt.Id, now = Now }, ct);
        await events.PublishAsync(new BearHuntResultsSaved(hunt.Id, hunt.HuntUtc, summary.TotalDamage, summary.Joined, Now), ct);
    }

    private static string? CleanName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return null;
        name = name.Trim();
        return name.Length > MaxName ? name[..MaxName] : name;
    }

    private async Task<string?> NameOfAsync(string governorId, CancellationToken ct) =>
        long.TryParse(governorId, out var gid)
            ? CleanName(
                await db.ExecuteScalarAsync<string>("SELECT nick_name FROM search_players WHERE governor_id = @gid", new { gid }, ct)
            )
            : null;

    /// <summary>Lower-cased name → governor ID for names that match exactly one stored home-alliance member.</summary>
    private async Task<IReadOnlyDictionary<string, string>> HomeIdsByNameAsync(
        IEnumerable<string> names,
        SiteSettings s,
        CancellationToken ct
    )
    {
        var list = names.Select(n => n.Trim()).Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var tags = SignupService.HomeAllianceTags(s);
        if (list.Count == 0 || s.HomeKingdomId is not { } kid || tags.Count == 0)
            return new Dictionary<string, string>();
        var hits = await db.QueryAsync<(long GovernorId, string NickName)>(
            "SELECT governor_id AS GovernorId, nick_name AS NickName FROM search_players WHERE kid = @kid AND alliance_tag IN @tags AND nick_name IN @names",
            new
            {
                kid,
                tags = tags.ToList(),
                names = list,
            },
            ct: ct
        );
        return hits.GroupBy(h => h.NickName.Trim().ToLowerInvariant())
            .Where(g => g.Count() == 1)
            .ToDictionary(g => g.Key, g => g.Single().GovernorId.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }
}
