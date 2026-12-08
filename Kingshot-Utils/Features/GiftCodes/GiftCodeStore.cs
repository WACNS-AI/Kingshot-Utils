using System.Text.RegularExpressions;
using Dapper;
using Kingshot_Utils.Data;
using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Paging;

namespace Kingshot_Utils.Features.GiftCodes;

public enum GiftCodeStatus
{
    /// <summary>Found by an untrusted source; waits in the owner's review queue.</summary>
    Pending,

    /// <summary>On the public list.</summary>
    Active,

    /// <summary>Taken off the list by the owner.</summary>
    Ended,

    /// <summary>Turned down from the review queue; a source listing it again does not bring it back.</summary>
    Rejected,

    /// <summary>Past its expiry.</summary>
    Expired,
}

public sealed record GiftCode(
    long Id,
    string Code,
    GiftCodeStatus Status,
    DateTime? ExpiresUtc,
    DateTime FirstSeenUtc,
    DateTime? PublishedUtc,
    DateTime? EndedUtc,
    string Origin,
    string? FoundBy,
    DateTime? ExpiryCheckedUtc = null,
    string? ExpiryCheckNote = null
);

/// <summary>How many codes are on the public list, and the earliest expiry among them (null when none expires).</summary>
public sealed record ActiveSummary(long Total, DateTime? SoonestExpiryUtc);

public enum AddResult
{
    Added,
    Duplicate,
    Invalid,
}

/// <summary>What one source's listing of a code meant: a code the site did not know, one it knew, or nothing usable.</summary>
public enum SourceSighting
{
    New,
    Duplicate,
    Ignored,
}

/// <summary>
/// The gift codes the site knows. Codes are compared without regard to case (the column's collation), and keep the
/// spelling first seen. Publishing (owner add, a trusted find, an approval) raises <see cref="GiftCodePublished"/> once.
/// </summary>
public sealed partial class GiftCodeStore(IMySqlDb db, TimeProvider time, IDomainEventPublisher events)
{
    public const int MaxCodeLength = 40;
    private const int MaxFoundBy = 400;
    private const int MaxBoundedLimit = 100;

    [GeneratedRegex("^[A-Za-z0-9_-]{4,40}$")]
    private static partial Regex CodePattern();

    /// <summary>4 to 40 letters, digits, underscores or hyphens: what the game's codes look like.</summary>
    public static bool IsValidCode(string? code) => code is not null && CodePattern().IsMatch(code);

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    private const string Columns =
        "id AS Id, code AS Code, status AS Status, expires_utc AS ExpiresUtc, first_seen_utc AS FirstSeenUtc, "
        + "published_utc AS PublishedUtc, ended_utc AS EndedUtc, origin AS Origin, found_by AS FoundBy, "
        + "expiry_checked_utc AS ExpiryCheckedUtc, expiry_check_note AS ExpiryCheckNote";

    private sealed class Row
    {
        public long Id { get; set; }
        public string Code { get; set; } = "";
        public string Status { get; set; } = "";
        public DateTime? ExpiresUtc { get; set; }
        public DateTime FirstSeenUtc { get; set; }
        public DateTime? PublishedUtc { get; set; }
        public DateTime? EndedUtc { get; set; }
        public string Origin { get; set; } = "";
        public string? FoundBy { get; set; }
        public DateTime? ExpiryCheckedUtc { get; set; }
        public string? ExpiryCheckNote { get; set; }

        /// <summary>'owner', 'source' or null: who set <see cref="ExpiresUtc"/>. Read only where a source may change it.</summary>
        public string? ExpiryOrigin { get; set; }

        public GiftCode ToCode() =>
            new(
                Id,
                Code,
                Enum.Parse<GiftCodeStatus>(Status, ignoreCase: true),
                Utc(ExpiresUtc),
                DateTime.SpecifyKind(FirstSeenUtc, DateTimeKind.Utc),
                Utc(PublishedUtc),
                Utc(EndedUtc),
                Origin,
                FoundBy,
                Utc(ExpiryCheckedUtc),
                ExpiryCheckNote
            );
    }

    private static DateTime? Utc(DateTime? d) => d is { } v ? DateTime.SpecifyKind(v, DateTimeKind.Utc) : null;

    /// <summary>Codes on the public list (not past their expiry), newest first.</summary>
    public async Task<IReadOnlyList<GiftCode>> ActiveAsync(CancellationToken ct = default) =>
        (
            await db.QueryAsync<Row>(
                $"SELECT {Columns} FROM gift_codes WHERE status = 'active' AND (expires_utc IS NULL OR expires_utc > @now) "
                    + "ORDER BY published_utc DESC, id DESC",
                new { now = Now },
                ct: ct
            )
        )
            .Select(r => r.ToCode())
            .ToList();

    /// <summary>
    /// The size of the public list and its newest codes (Home). <paramref name="limit"/> is clamped to 0..100; the count is
    /// not limited.
    /// </summary>
    public async Task<(long Total, IReadOnlyList<GiftCode> Newest)> ActiveHeadAsync(int limit, CancellationToken ct = default)
    {
        var now = Now;
        var total = await db.QuerySingleOrDefaultAsync<long>(
            "SELECT COUNT(*) FROM gift_codes WHERE status = 'active' AND (expires_utc IS NULL OR expires_utc > @now)",
            new { now },
            ct: ct
        );
        var rows = await db.QueryAsync<Row>(
            $"SELECT {Columns} FROM gift_codes WHERE status = 'active' AND (expires_utc IS NULL OR expires_utc > @now) "
                + "ORDER BY first_seen_utc DESC, id DESC LIMIT @limit",
            new { now, limit = Math.Clamp(limit, 0, MaxBoundedLimit) },
            ct: ct
        );
        return (total, rows.Select(r => r.ToCode()).ToList());
    }

    /// <summary>How many codes on the public list were published within the last <paramref name="hours"/> hours (the Codes tab badge).</summary>
    public async Task<int> FreshCountAsync(int hours, CancellationToken ct = default) =>
        (int)
            await db.QuerySingleOrDefaultAsync<long>(
                "SELECT COUNT(*) FROM gift_codes WHERE status = 'active' AND (expires_utc IS NULL OR expires_utc > @now) AND published_utc >= @since",
                new { now = Now, since = Now.AddHours(-Math.Clamp(hours, 1, 24 * 400)) },
                ct: ct
            );

    /// <summary>When the newest publish time among the public list's codes was; null when no listed code has one. One small query (the mood line asks on every refresh).</summary>
    public async Task<DateTime?> LastPublishedUtcAsync(CancellationToken ct = default) =>
        Utc(
            await db.QuerySingleOrDefaultAsync<DateTime?>(
                "SELECT MAX(published_utc) FROM gift_codes WHERE status = 'active' AND (expires_utc IS NULL OR expires_utc > @now)",
                new { now = Now },
                ct: ct
            )
        );

    /// <summary>
    /// Listed codes that <paramref name="governorId"/> has not settled yet, oldest first. A code is settled for the player
    /// once the redeem service has a final answer for that player (success, already, rejected, manual or failed); a queued
    /// row is still open, so the code stays claimable. Settled codes are left out, so they cannot fill the limit.
    /// <paramref name="limit"/> is clamped to 1..100.
    /// </summary>
    public async Task<IReadOnlyList<GiftCode>> ActiveUnredeemedAsync(string governorId, int limit, CancellationToken ct = default) => (
            await db.QueryAsync<Row>(
                $"SELECT {Columns} FROM gift_codes WHERE status = 'active' AND (expires_utc IS NULL OR expires_utc > @now) "
                    + "AND NOT EXISTS (SELECT 1 FROM gift_code_redemptions r WHERE r.code_id = gift_codes.id "
                    + "AND r.governor_id = @governorId AND r.status IN ('success','already','rejected','manual','failed')) "
                    + "ORDER BY first_seen_utc, id LIMIT @limit",
                new
                {
                    now = Now,
                    governorId,
                    limit = Math.Clamp(limit, 1, MaxBoundedLimit),
                },
                ct: ct
            )
        ).Select(r => r.ToCode()).ToList();
    private const string ActiveWhere = "status = 'active' AND (expires_utc IS NULL OR expires_utc > @now)";
    private const string PastWhere = "status IN ('ended','expired')";

    /// <summary>One page of the public list (same rows and order as <see cref="ActiveAsync"/>).</summary>
    public Task<Paged<GiftCode>> ActivePagedAsync(PageRequest page, CancellationToken ct = default) =>
        PagedAsync(ActiveWhere, "published_utc DESC, id DESC", page, ct);

    /// <summary>One page of ended and expired codes, most recent first.</summary>
    public Task<Paged<GiftCode>> PastPagedAsync(PageRequest page, CancellationToken ct = default) =>
        PagedAsync(PastWhere, "COALESCE(ended_utc, expires_utc, first_seen_utc) DESC, id DESC", page, ct);

    private sealed class SummaryRow
    {
        public long Total { get; set; }
        public DateTime? SoonestExpiry { get; set; }
    }

    /// <summary>How many codes are on the public list, and when the first of them expires.</summary>
    public async Task<ActiveSummary> ActiveSummaryAsync(CancellationToken ct = default)
    {
        var row = await db.QuerySingleOrDefaultAsync<SummaryRow>(
            $"SELECT COUNT(*) AS Total, MIN(expires_utc) AS SoonestExpiry FROM gift_codes WHERE {ActiveWhere}",
            new { now = Now },
            ct: ct
        );
        return new ActiveSummary(row?.Total ?? 0, Utc(row?.SoonestExpiry));
    }

    private sealed class ClaimCountRow
    {
        public long CodeId { get; set; }
        public long N { get; set; }
    }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<long, (long Count, DateTime AtUtc)> claimCounts = new();
    private const int ClaimCountCacheSeconds = 60;

    /// <summary>
    /// How many players claimed each code (<c>success</c> or <c>already</c>), for the codes asked about; a code nobody claimed is 0.
    /// An aggregate only: no names. Remembered for 60 seconds, so a busy page does not count the same rows on every view.
    /// </summary>
    public async Task<IReadOnlyDictionary<long, long>> ClaimCountsAsync(IReadOnlyCollection<long> codeIds, CancellationToken ct = default)
    {
        var now = Now;
        var result = new Dictionary<long, long>();
        var missing = new List<long>();
        foreach (var id in codeIds.Distinct())
        {
            if (claimCounts.TryGetValue(id, out var hit) && (now - hit.AtUtc).TotalSeconds < ClaimCountCacheSeconds)
                result[id] = hit.Count;
            else
                missing.Add(id);
        }
        if (missing.Count > 0)
        {
            var rows = await db.QueryAsync<ClaimCountRow>(
                "SELECT code_id AS CodeId, COUNT(*) AS N FROM gift_code_redemptions WHERE code_id IN @ids AND status IN ('success','already') GROUP BY code_id",
                new { ids = missing.ToArray() },
                ct: ct
            );
            var found = rows.ToDictionary(r => r.CodeId, r => r.N);
            foreach (var id in missing)
            {
                var n = found.GetValueOrDefault(id);
                claimCounts[id] = (n, now);
                result[id] = n;
            }
        }
        return result;
    }

    /// <summary>
    /// Counts the matching rows, pulls a page number past the end back to the last page, then reads that page.
    /// <paramref name="where"/> and <paramref name="order"/> are fixed SQL fragments from this class, never input.
    /// </summary>
    private async Task<Paged<GiftCode>> PagedAsync(string where, string order, PageRequest page, CancellationToken ct)
    {
        var now = Now;
        var total = await db.ExecuteScalarAsync<long>($"SELECT COUNT(*) FROM gift_codes WHERE {where}", new { now }, ct);
        var request = page.ClampTo(total);
        var rows = await db.QueryAsync<Row>(
            $"SELECT {Columns} FROM gift_codes WHERE {where} ORDER BY {order} LIMIT @Size OFFSET @Offset",
            new
            {
                now,
                Size = request.Size,
                Offset = request.Offset,
            },
            ct: ct
        );
        return Paged<GiftCode>.Of(rows.Select(r => r.ToCode()).ToList(), total, request);
    }

    /// <summary>The review queue, oldest first.</summary>
    public async Task<IReadOnlyList<GiftCode>> PendingAsync(CancellationToken ct = default) =>
        (await db.QueryAsync<Row>($"SELECT {Columns} FROM gift_codes WHERE status = 'pending' ORDER BY first_seen_utc, id", ct: ct))
            .Select(r => r.ToCode())
            .ToList();

    /// <summary>Ended, expired and rejected codes, most recent first.</summary>
    public async Task<IReadOnlyList<GiftCode>> RecentInactiveAsync(int limit, CancellationToken ct = default) =>
        (
            await db.QueryAsync<Row>(
                $"SELECT {Columns} FROM gift_codes WHERE status IN ('ended','expired','rejected') "
                    + "ORDER BY COALESCE(ended_utc, first_seen_utc) DESC, id DESC LIMIT @limit",
                new { limit },
                ct: ct
            )
        )
            .Select(r => r.ToCode())
            .ToList();

    public async Task<GiftCode?> FindAsync(string code, CancellationToken ct = default) =>
        (await db.QuerySingleOrDefaultAsync<Row>($"SELECT {Columns} FROM gift_codes WHERE code = @code", new { code }, ct: ct))?.ToCode();

    public async Task<GiftCode?> GetAsync(long id, CancellationToken ct = default) =>
        (await db.QuerySingleOrDefaultAsync<Row>($"SELECT {Columns} FROM gift_codes WHERE id = @id", new { id }, ct: ct))?.ToCode();

    /// <summary>
    /// The owner adds a code: it publishes at once. A code the site already knows but does not show (queued, ended,
    /// rejected, expired) is put back on the list; one already on it is a duplicate.
    /// </summary>
    public async Task<AddResult> AddByOwnerAsync(string? code, DateTime? expiresUtc, CancellationToken ct = default)
    {
        code = code?.Trim();
        if (!IsValidCode(code))
            return AddResult.Invalid;
        var now = Now;
        if (expiresUtc is { } e && e <= now)
            return AddResult.Invalid;

        GiftCode? published = null;
        var result = AddResult.Added;
        await db.InTransactionAsync(
            async (conn, tx) =>
            {
                published = null;
                result = AddResult.Added;
                var existing = await conn.QuerySingleOrDefaultAsync<Row>(
                    new CommandDefinition(
                        $"SELECT {Columns} FROM gift_codes WHERE code = @code FOR UPDATE",
                        new { code },
                        tx,
                        cancellationToken: ct
                    )
                );
                if (existing is null)
                {
                    var id = await conn.ExecuteScalarAsync<long>(
                        new CommandDefinition(
                            """
                            INSERT INTO gift_codes (code, status, expires_utc, expiry_origin, first_seen_utc, published_utc, origin)
                            VALUES (@code, 'active', @expiresUtc, IF(@expiresUtc IS NULL, NULL, 'owner'), @now, @now, 'owner');
                            SELECT LAST_INSERT_ID();
                            """,
                            new
                            {
                                code,
                                expiresUtc,
                                now,
                            },
                            tx,
                            cancellationToken: ct
                        )
                    );
                    published = new GiftCode(id, code!, GiftCodeStatus.Active, expiresUtc, now, now, null, "owner", null);
                    return;
                }

                if (existing.ToCode() is { Status: GiftCodeStatus.Active } active && (active.ExpiresUtc is null || active.ExpiresUtc > now))
                {
                    result = AddResult.Duplicate;
                    return;
                }

                await conn.ExecuteAsync(
                    new CommandDefinition(
                        "UPDATE gift_codes SET status = 'active', published_utc = @now, ended_utc = NULL, "
                            + "expires_utc = @expiresUtc, expiry_origin = IF(@expiresUtc IS NULL, NULL, 'owner') WHERE id = @id",
                        new
                        {
                            now,
                            expiresUtc,
                            id = existing.Id,
                        },
                        tx,
                        cancellationToken: ct
                    )
                );
                published = existing.ToCode() with { Status = GiftCodeStatus.Active, PublishedUtc = now, ExpiresUtc = expiresUtc };
            },
            ct
        );
        if (published is { } p)
            await events.PublishAsync(new GiftCodePublished(p.Id, p.Code, p.ExpiresUtc, now), ct);
        return result;
    }

    /// <summary>
    /// A source listed <paramref name="code"/>. A new code is stored as active (when <paramref name="publish"/>) or
    /// pending; a known one learns the source's name, the source's expiry (see <see cref="SourceExpiry"/>), and, when
    /// <paramref name="publish"/>, leaves the queue. Ended, rejected and expired codes stay down and keep their expiry.
    /// Invalid listings are ignored, and so is an already expired listing of a code the site does not know.
    /// </summary>
    public async Task<SourceSighting> RecordFoundAsync(
        string code,
        DateTime? expiresUtc,
        string sourceName,
        long? sourceId,
        bool publish,
        CancellationToken ct = default
    )
    {
        code = code.Trim();
        var now = Now;
        if (!IsValidCode(code))
            return SourceSighting.Ignored;
        var over = expiresUtc is { } e && e <= now;

        GiftCode? published = null;
        var sighting = SourceSighting.New;
        await db.InTransactionAsync(
            async (conn, tx) =>
            {
                published = null;
                sighting = SourceSighting.New;
                var existing = await conn.QuerySingleOrDefaultAsync<Row>(
                    new CommandDefinition(
                        $"SELECT {Columns}, expiry_origin AS ExpiryOrigin FROM gift_codes WHERE code = @code FOR UPDATE",
                        new { code },
                        tx,
                        cancellationToken: ct
                    )
                );
                if (existing is null)
                {
                    // Never seen and already over: nothing to store.
                    if (over)
                    {
                        sighting = SourceSighting.Ignored;
                        return;
                    }

                    var status = publish ? "active" : "pending";
                    var id = await conn.ExecuteScalarAsync<long>(
                        new CommandDefinition(
                            """
                            INSERT INTO gift_codes (code, status, expires_utc, expiry_origin, first_seen_utc, published_utc, origin, source_id, found_by)
                            VALUES (@code, @status, @expiresUtc, IF(@expiresUtc IS NULL, NULL, 'source'), @now, @publishedUtc, 'source', @sourceId, @sourceName);
                            SELECT LAST_INSERT_ID();
                            """,
                            new
                            {
                                code,
                                status,
                                expiresUtc,
                                now,
                                publishedUtc = publish ? now : (DateTime?)null,
                                sourceId,
                                sourceName = Cap(sourceName, MaxFoundBy),
                            },
                            tx,
                            cancellationToken: ct
                        )
                    );
                    if (publish)
                        published = new GiftCode(id, code, GiftCodeStatus.Active, expiresUtc, now, now, null, "source", sourceName);
                    return;
                }

                sighting = SourceSighting.Duplicate;
                var known = existing.ToCode();
                var foundBy =
                    known.FoundBy is null ? sourceName
                    : known.FoundBy.Split(", ").Contains(sourceName, StringComparer.Ordinal) ? known.FoundBy
                    : known.FoundBy + ", " + sourceName;
                var expires = SourceExpiry(known, existing.ExpiryOrigin, expiresUtc, publish);
                var changed = expires != known.ExpiresUtc;
                // A code whose expiry has passed is never published: the run's expiry step marks it expired.
                var promote = publish && known.Status == GiftCodeStatus.Pending && (expires is null || expires > now);
                await conn.ExecuteAsync(
                    new CommandDefinition(
                        "UPDATE gift_codes SET found_by = @foundBy, expires_utc = @expires, "
                            + "expiry_origin = IF(@changed, 'source', expiry_origin), status = @status, published_utc = @published "
                            + "WHERE id = @id",
                        new
                        {
                            foundBy = Cap(foundBy, MaxFoundBy),
                            expires,
                            changed,
                            status = promote ? "active" : existing.Status,
                            published = promote ? now : known.PublishedUtc,
                            id = known.Id,
                        },
                        tx,
                        cancellationToken: ct
                    )
                );
                if (promote)
                    published = known with
                    {
                        Status = GiftCodeStatus.Active,
                        PublishedUtc = now,
                        ExpiresUtc = expires,
                    };
            },
            ct
        );
        if (published is { } p)
            await events.PublishAsync(new GiftCodePublished(p.Id, p.Code, p.ExpiresUtc, now), ct);
        return sighting;
    }

    /// <summary>
    /// The expiry a known code keeps after a source reports <paramref name="reported"/> for it:
    /// <list type="bullet">
    /// <item>Only a queued or listed code changes; ended, rejected and expired codes keep theirs.</item>
    /// <item>A listed code changes only for a source allowed to publish (<paramref name="publish"/>: trusted, or the owner
    /// publishes everything), the same rule that puts a source's codes on the list. An untrusted source may change only a
    /// queued code, which is still waiting for the owner.</item>
    /// <item>A source that gives no date never clears a known one.</item>
    /// <item>A date the owner typed (<paramref name="origin"/> 'owner') is never overridden.</item>
    /// <item>Otherwise a date on another day replaces the known one. Two dates on the same day keep the earlier, so a
    /// page that names only the day and an API with the exact time settle instead of trading places every run.</item>
    /// </list>
    /// A past date is applied like any other: the run's expiry step then marks the code expired.
    /// </summary>
    internal static DateTime? SourceExpiry(GiftCode known, string? origin, DateTime? reported, bool publish)
    {
        var current = known.ExpiresUtc;
        if (reported is not { } r || known.Status is not (GiftCodeStatus.Pending or GiftCodeStatus.Active))
            return current;
        if (known.Status == GiftCodeStatus.Active && !publish)
            return current;
        if (current is not { } c)
            return r;
        if (origin == "owner")
            return c;
        return r.Date != c.Date ? r : r < c ? r : c;
    }

    /// <summary>Publishes a queued code. False when it is not in the queue.</summary>
    public async Task<bool> ApproveAsync(long id, CancellationToken ct = default)
    {
        var now = Now;
        if (
            await db.ExecuteAsync(
                "UPDATE gift_codes SET status = 'active', published_utc = @now WHERE id = @id AND status = 'pending' "
                    + "AND (expires_utc IS NULL OR expires_utc > @now)",
                new { now, id },
                ct
            ) == 0
        )
            return false;
        if (await GetAsync(id, ct) is { } code)
            await events.PublishAsync(new GiftCodePublished(code.Id, code.Code, code.ExpiresUtc, now), ct);
        return true;
    }

    /// <summary>Publishes every still-eligible queued code; each publication queues redemption for registered players.</summary>
    public async Task<int> ApproveAllAsync(CancellationToken ct = default)
    {
        await ExpireDueAsync(ct).ConfigureAwait(false);
        var pending = await PendingAsync(ct).ConfigureAwait(false);
        var approved = 0;
        foreach (var code in pending)
            if (await ApproveAsync(code.Id, ct).ConfigureAwait(false))
                approved++;
        return approved;
    }

    /// <summary>Turns down a queued code for good. False when it is not in the queue.</summary>
    public async Task<bool> RejectAsync(long id, CancellationToken ct = default) =>
        await db.ExecuteAsync(
            "UPDATE gift_codes SET status = 'rejected', ended_utc = @now WHERE id = @id AND status = 'pending'",
            new { now = Now, id },
            ct
        ) > 0;

    /// <summary>Takes a code off the list (or out of the queue). False when it is neither listed nor queued.</summary>
    public async Task<bool> EndAsync(long id, CancellationToken ct = default) =>
        await db.ExecuteAsync(
            "UPDATE gift_codes SET status = 'ended', ended_utc = @now WHERE id = @id AND status IN ('active','pending')",
            new { now = Now, id },
            ct
        ) > 0;

    /// <summary>Marks listed and queued codes past their expiry as expired. Returns how many.</summary>
    public Task<int> ExpireDueAsync(CancellationToken ct = default) =>
        db.ExecuteAsync(
            "UPDATE gift_codes SET status = 'expired', ended_utc = expires_utc "
                + "WHERE status IN ('active','pending') AND expires_utc IS NOT NULL AND expires_utc <= @now",
            new { now = Now },
            ct
        );

    private static string Cap(string value, int max) => value.Length <= max ? value : value[..max];
}
