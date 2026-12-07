using System.Text.Encodings.Web;
using System.Text.Json;
using Dapper;
using Kingshot_Utils.Data;
using Kingshot_Utils.Paging;

namespace Kingshot_Utils.Features.Changelog;

/// <summary>The changelog's SQL: entries (<c>changelog_entries</c>) and the dots' window query.</summary>
public sealed class ChangelogStore(IMySqlDb db)
{
    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private const string Columns =
        "id, published_utc AS PublishedUtc, is_published AS IsPublished, kind, nav_item AS NavItem, link_href AS LinkHref, titles, bodies, "
        + "announced_utc AS AnnouncedUtc, created_by AS CreatedBy, created_utc AS CreatedUtc, updated_utc AS UpdatedUtc";

    private sealed class Row
    {
        public long Id { get; set; }
        public DateTime PublishedUtc { get; set; }
        public bool IsPublished { get; set; }
        public string Kind { get; set; } = "";
        public string? NavItem { get; set; }
        public string? LinkHref { get; set; }
        public string Titles { get; set; } = "{}";
        public string Bodies { get; set; } = "{}";
        public DateTime? AnnouncedUtc { get; set; }
        public long? CreatedBy { get; set; }
        public DateTime CreatedUtc { get; set; }
        public DateTime UpdatedUtc { get; set; }

        public ChangelogEntry ToEntry() =>
            new(
                Id,
                Utc(PublishedUtc),
                IsPublished,
                Kind,
                NavItem,
                LinkHref,
                Texts(Titles),
                Texts(Bodies),
                AnnouncedUtc is { } a ? Utc(a) : null,
                CreatedBy,
                Utc(CreatedUtc),
                Utc(UpdatedUtc)
            );
    }

    private static DateTime Utc(DateTime d) => DateTime.SpecifyKind(d, DateTimeKind.Utc);

    private static IReadOnlyDictionary<string, string> Texts(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return new Dictionary<string, string>();
        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, string>>(json, Json) ?? new Dictionary<string, string>();
        }
        catch (JsonException)
        {
            return new Dictionary<string, string>();
        }
    }

    private static string ToJson(IReadOnlyDictionary<string, string> texts) => JsonSerializer.Serialize(texts, Json);

    /// <summary>The published entries visible at <paramref name="nowUtc"/>, newest first, one keyset page; <paramref name="kind"/> narrows the list.</summary>
    public async Task<KeysetPage<ChangelogEntry>> ListPublishedAsync(string? kind, KeysetRequest request, DateTime nowUtc, CancellationToken ct = default)
    {
        var where = new List<string> { "is_published = 1", "published_utc <= @now" };
        var args = new DynamicParameters();
        args.Add("now", nowUtc);
        if (kind is not null)
        {
            where.Add("kind = @kind");
            args.Add("kind", kind);
        }

        return await PageAsync(where, args, request, ct).ConfigureAwait(false);
    }

    /// <summary>The admin list: <paramref name="status"/> is <c>draft</c>, <c>scheduled</c>, <c>published</c> or null for every entry.</summary>
    public async Task<KeysetPage<ChangelogEntry>> ListAdminAsync(ChangelogStatus? status, KeysetRequest request, DateTime nowUtc, CancellationToken ct = default)
    {
        var where = new List<string>();
        var args = new DynamicParameters();
        args.Add("now", nowUtc);
        switch (status)
        {
            case ChangelogStatus.Draft:
                where.Add("is_published = 0");
                break;
            case ChangelogStatus.Scheduled:
                where.Add("is_published = 1 AND published_utc > @now");
                break;
            case ChangelogStatus.Published:
                where.Add("is_published = 1 AND published_utc <= @now");
                break;
        }

        return await PageAsync(where, args, request, ct).ConfigureAwait(false);
    }

    private async Task<KeysetPage<ChangelogEntry>> PageAsync(List<string> where, DynamicParameters args, KeysetRequest request, CancellationToken ct)
    {
        var (seek, order) = request.Seek("published_utc", "id", args);
        args.Add("limit", request.Take);
        var rows = await db.QueryAsync<Row>(
                $"SELECT {Columns} FROM changelog_entries{KeysetRequest.WhereClause(where, seek)} ORDER BY {order} LIMIT @limit",
                args,
                ct: ct
            )
            .ConfigureAwait(false);
        return request.Finish(rows.Select(r => r.ToEntry()).ToList(), e => KeysetCursor.Format(e.PublishedUtc, e.Id));
    }

    public async Task<ChangelogEntry?> GetAsync(long id, CancellationToken ct = default) =>
        (await db.QuerySingleOrDefaultAsync<Row>($"SELECT {Columns} FROM changelog_entries WHERE id = @id", new { id }, ct: ct).ConfigureAwait(false))?.ToEntry();

    /// <summary>
    /// The published entries dated between <paramref name="from"/> and <paramref name="to"/> (text left out): what the dots read. Entries dated after
    /// now are included up to <paramref name="to"/>, so the caller can cache the list and still see an entry become visible.
    /// </summary>
    public async Task<IReadOnlyList<DotEntry>> WindowAsync(DateTime from, DateTime to, CancellationToken ct = default) =>
        (
            await db.QueryAsync<DotRow>(
                    "SELECT id, nav_item AS NavItem, published_utc AS PublishedUtc FROM changelog_entries "
                        + "WHERE is_published = 1 AND published_utc >= @from AND published_utc <= @to ORDER BY published_utc DESC, id DESC",
                    new { from, to },
                    ct: ct
                )
                .ConfigureAwait(false)
        )
            .Select(r => new DotEntry(r.Id, r.NavItem, Utc(r.PublishedUtc)))
            .ToList();

    private sealed class DotRow
    {
        public long Id { get; set; }
        public string? NavItem { get; set; }
        public DateTime PublishedUtc { get; set; }
    }

    public async Task<long> InsertAsync(ChangelogEntry e, CancellationToken ct = default) =>
        await db.ExecuteScalarAsync<long>(
                """
                INSERT INTO changelog_entries (published_utc, is_published, kind, nav_item, link_href, titles, bodies, created_by, created_utc, updated_utc)
                VALUES (@PublishedUtc, @IsPublished, @Kind, @NavItem, @LinkHref, @titles, @bodies, @CreatedBy, @now, @now);
                SELECT LAST_INSERT_ID();
                """,
                new
                {
                    e.PublishedUtc,
                    e.IsPublished,
                    e.Kind,
                    e.NavItem,
                    e.LinkHref,
                    titles = ToJson(e.Titles),
                    bodies = ToJson(e.Bodies),
                    e.CreatedBy,
                    now = e.UpdatedUtc,
                },
                ct
            )
            .ConfigureAwait(false);

    public async Task<bool> UpdateAsync(ChangelogEntry e, CancellationToken ct = default) =>
        await db.ExecuteAsync(
                """
                UPDATE changelog_entries SET published_utc = @PublishedUtc, is_published = @IsPublished, kind = @Kind, nav_item = @NavItem,
                    link_href = @LinkHref, titles = @titles, bodies = @bodies, updated_utc = @now
                WHERE id = @Id
                """,
                new
                {
                    e.Id,
                    e.PublishedUtc,
                    e.IsPublished,
                    e.Kind,
                    e.NavItem,
                    e.LinkHref,
                    titles = ToJson(e.Titles),
                    bodies = ToJson(e.Bodies),
                    now = e.UpdatedUtc,
                },
                ct
            )
            .ConfigureAwait(false) > 0;

    public async Task<bool> DeleteAsync(long id, CancellationToken ct = default) =>
        await db.ExecuteAsync("DELETE FROM changelog_entries WHERE id = @id", new { id }, ct).ConfigureAwait(false) > 0;

    /// <summary>Published, visible entries that have not been announced yet (id, kind, nav item).</summary>
    public async Task<IReadOnlyList<(long Id, string Kind, string? NavItem)>> DueForAnnounceAsync(DateTime nowUtc, CancellationToken ct = default) =>
        (
            await db.QueryAsync<DueRow>(
                    "SELECT id, kind, nav_item AS NavItem FROM changelog_entries WHERE is_published = 1 AND announced_utc IS NULL AND published_utc <= @nowUtc ORDER BY published_utc, id",
                    new { nowUtc },
                    ct: ct
                )
                .ConfigureAwait(false)
        )
            .Select(r => (r.Id, r.Kind, r.NavItem))
            .ToList();

    private sealed class DueRow
    {
        public long Id { get; set; }
        public string Kind { get; set; } = "";
        public string? NavItem { get; set; }
    }

    /// <summary>
    /// Marks the entry announced. True for exactly one caller (this one changed the row), so two nodes never both raise the event.
    /// </summary>
    public async Task<bool> ClaimAnnouncedAsync(long id, DateTime nowUtc, CancellationToken ct = default) =>
        await db.ExecuteAsync(
                "UPDATE changelog_entries SET announced_utc = @nowUtc WHERE id = @id AND announced_utc IS NULL",
                new { id, nowUtc },
                ct
            )
            .ConfigureAwait(false) == 1;
}
