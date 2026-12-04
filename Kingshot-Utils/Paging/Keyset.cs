using System.Globalization;
using Dapper;

namespace Kingshot_Utils.Paging;

/// <summary>Which way a keyset request reads from its cursor.</summary>
public enum KeysetDirection
{
    /// <summary>No usable cursor: the newest rows.</summary>
    First,

    /// <summary>Rows older than the cursor (<c>?before=</c>).</summary>
    Older,

    /// <summary>Rows newer than the cursor (<c>?after=</c>).</summary>
    Newer,
}

/// <summary>
/// A position in a newest-first list: the row's time (UTC ticks) and its id, written <c>ticks-id</c> in the URL.
/// The id breaks ties between rows that share a time, so no row is shown twice or skipped across pages.
/// </summary>
public sealed record KeysetCursor(long UtcTicks, string Id)
{
    public const string BeforeParam = "before";
    public const string AfterParam = "after";
    private const int MaxIdLength = 20;

    public DateTime Utc => new(UtcTicks, DateTimeKind.Utc);

    /// <summary>The id as a number, for lists keyed by a numeric id.</summary>
    public long IdNumber => long.Parse(Id, CultureInfo.InvariantCulture);

    public override string ToString() => $"{UtcTicks.ToString(CultureInfo.InvariantCulture)}-{Id}";

    public static string Format(DateTime utc, long id) => new KeysetCursor(utc.Ticks, id.ToString(CultureInfo.InvariantCulture)).ToString();

    public static string Format(DateTime utc, string id) => new KeysetCursor(utc.Ticks, id).ToString();

    /// <summary>
    /// Reads <c>ticks-id</c>. Anything else (empty, not digits, ticks outside DateTime, id too long or, when
    /// <paramref name="numericId"/>, too big for a long) gives null, and the caller shows the first page.
    /// </summary>
    public static KeysetCursor? Parse(string? raw, bool numericId = true)
    {
        if (string.IsNullOrEmpty(raw) || raw.Length > 40)
            return null;
        var dash = raw.IndexOf('-');
        if (dash <= 0 || dash == raw.Length - 1)
            return null;
        var ticksText = raw[..dash];
        var id = raw[(dash + 1)..];
        if (!ticksText.All(char.IsAsciiDigit) || !id.All(char.IsAsciiDigit) || id.Length > MaxIdLength)
            return null;
        if (!long.TryParse(ticksText, NumberStyles.None, CultureInfo.InvariantCulture, out var ticks) || ticks < 0 || ticks > DateTime.MaxValue.Ticks)
            return null;
        if (numericId && !long.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out _))
            return null;
        return new KeysetCursor(ticks, id);
    }
}

/// <summary>A read of one page of a newest-first list: where to start and how many rows.</summary>
public sealed record KeysetRequest(int Size, KeysetCursor? Cursor, KeysetDirection Direction, bool NumericId = true)
{
    /// <summary>Rows to fetch: one more than the page, to learn whether there is another page that way.</summary>
    public int Take => Size + 1;

    /// <summary>
    /// <paramref name="before"/> wins over <paramref name="after"/> when both are valid; a garbage value counts as absent.
    /// Size clamps to 1…<see cref="PageRequest.MaxSize"/>.
    /// </summary>
    public static KeysetRequest From(string? before, string? after, int size, bool numericId = true)
    {
        size = Math.Clamp(size, 1, PageRequest.MaxSize);
        if (KeysetCursor.Parse(before, numericId) is { } older)
            return new KeysetRequest(size, older, KeysetDirection.Older, numericId);
        if (KeysetCursor.Parse(after, numericId) is { } newer)
            return new KeysetRequest(size, newer, KeysetDirection.Newer, numericId);
        return new KeysetRequest(size, null, KeysetDirection.First, numericId);
    }

    public static KeysetRequest FirstPage(int size, bool numericId = true) =>
        new(Math.Clamp(size, 1, PageRequest.MaxSize), null, KeysetDirection.First, numericId);

    /// <summary>
    /// The seek condition for the list's newest-first order <c>(utc, id)</c> (rows before or after the cursor), and the ORDER BY to read it with. Newer reads
    /// the other way round (oldest of the newer rows first) so the page nearest the cursor is the one fetched; <see cref="Finish{T}"/>
    /// turns it back. Parameters <c>@kUtc</c> and <c>@kId</c> are added to <paramref name="args"/>.
    /// </summary>
    public (string? Condition, string OrderBy) Seek(string utcColumn, string idColumn, DynamicParameters args)
    {
        if (Cursor is null || Direction == KeysetDirection.First)
            return (null, $"{utcColumn} DESC, {idColumn} DESC");
        args.Add("kUtc", Cursor.Utc);
        if (NumericId)
            args.Add("kId", Cursor.IdNumber);
        else
            args.Add("kId", Cursor.Id);
        // Written out, not as the row comparison (utc, id) < (@kUtc, @kId): MySQL 8 does not turn that into an index range, it
        // scans the key from its end and filters, which costs as much as OFFSET for a deep cursor. This form is the same
        // rows and does range.
        return Direction == KeysetDirection.Older
            ? ($"({utcColumn} < @kUtc OR ({utcColumn} = @kUtc AND {idColumn} < @kId))", $"{utcColumn} DESC, {idColumn} DESC")
            : ($"({utcColumn} > @kUtc OR ({utcColumn} = @kUtc AND {idColumn} > @kId))", $"{utcColumn} ASC, {idColumn} ASC");
    }

    /// <summary>Joins the list's own filters with the seek condition into a WHERE clause (or nothing).</summary>
    public static string WhereClause(IEnumerable<string> filters, string? seek)
    {
        var all = seek is null ? filters.ToList() : filters.Append(seek).ToList();
        return all.Count == 0 ? "" : " WHERE " + string.Join(" AND ", all);
    }

    /// <summary>
    /// Turns the fetched rows (at most <see cref="Take"/>, in the order <see cref="Seek"/> gave) into a page: drops the
    /// extra row, puts newest first, and works out the newer and older cursors. <paramref name="cursorOf"/> makes a cursor
    /// string from a row.
    /// </summary>
    public KeysetPage<T> Finish<T>(IReadOnlyList<T> fetched, Func<T, string> cursorOf)
    {
        var more = fetched.Count > Size;
        var items = more ? fetched.Take(Size).ToList() : fetched.ToList();
        if (Direction == KeysetDirection.Newer)
            items.Reverse();

        var hasNewer = Direction switch
        {
            KeysetDirection.First => false,
            KeysetDirection.Older => true,
            _ => more,
        };
        var hasOlder = Direction switch
        {
            KeysetDirection.Newer => true,
            _ => more,
        };

        // A stale or hand-made cursor can leave no rows. Past the oldest row the way back is the same cursor read newer.
        // Past the newest row there is nothing to step to, so the page offers a way to the newest rows instead.
        if (items.Count == 0)
            return new KeysetPage<T>(items, Size, Direction == KeysetDirection.Older ? Cursor?.ToString() : null, null) { Restart = Direction == KeysetDirection.Newer };

        return new KeysetPage<T>(items, Size, hasNewer ? cursorOf(items[0]) : null, hasOlder ? cursorOf(items[^1]) : null);
    }
}

/// <summary>
/// One keyset page, newest first. <see cref="NewerCursor"/> is the <c>after=</c> value that reads the rows above this
/// page and <see cref="OlderCursor"/> the <c>before=</c> value that reads the rows below it; each is null at that end.
/// </summary>
public sealed record KeysetPage<T>(IReadOnlyList<T> Items, int Size, string? NewerCursor, string? OlderCursor, long Total = 0)
{
    public bool HasNewer => NewerCursor is not null;

    public bool HasOlder => OlderCursor is not null;

    public bool IsEmpty => Items.Count == 0;

    /// <summary>True when an <c>after</c> cursor lay past the newest row: no rows, and the pager offers the newest page.</summary>
    public bool Restart { get; init; }

    /// <summary>The same page and cursors over different items (for example full rows fetched by the page's ids).</summary>
    public KeysetPage<TOut> With<TOut>(IReadOnlyList<TOut> items) => new(items, Size, NewerCursor, OlderCursor, Total) { Restart = Restart };

    /// <summary>The same page with the count of every row the filters match (shown by the list, not used for paging).</summary>
    public KeysetPage<T> WithTotal(long total) => this with { Total = total };

    /// <summary>The page items under the name the older paged reads used.</summary>
    public IReadOnlyList<T> Rows => Items;

    public void Deconstruct(out IReadOnlyList<T> rows, out long total)
    {
        rows = Items;
        total = Total;
    }

    public static KeysetPage<T> Empty(int size) => new([], size, null, null);
}
