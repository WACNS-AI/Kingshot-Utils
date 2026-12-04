using System.Globalization;
using Kingshot_Utils.Audit;
using Kingshot_Utils.Data;
using Kingshot_Utils.Diagnostics;
using Kingshot_Utils.Features.GiftCodes.Redeem;
using Kingshot_Utils.MightPulse.Site;
using Kingshot_Utils.Paging;
using Kingshot_Utils.Tests.Infrastructure;
using Kingshot_Utils.Traffic;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Paging;

/// <summary>
/// Every log list reads by keyset: first page, older, newer, a cursor at either edge, a garbage cursor, ties on the same
/// time, and filters together with cursors. Rows are written straight into the tables so the times can tie.
/// </summary>
public sealed class KeysetListsTests
{
    private const int Size = 3;

    /// <summary>Eight rows; the times tie in runs of three, two, one and two so a page boundary lands inside a tie.</summary>
    private static readonly int[] Seconds = [0, 0, 0, 1, 1, 2, 3, 3];

    private static readonly DateTime Base = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    private sealed record Seeded(string Id, DateTime Utc, bool Even);

    private sealed class IdUtc
    {
        public string Id { get; set; } = "";
        public DateTime Utc { get; set; }
    }

    private static DateTime At(int i) => Base.AddSeconds(Seconds[i]);

    /// <summary>Reads back what the inserts produced, in insertion order, and tags the even ones (the filtered group).</summary>
    private static async Task<List<Seeded>> ReadBackAsync(IMySqlDb db, string sql)
    {
        var rows = await db.QueryAsync<IdUtc>(sql);
        return rows.Select((r, i) => new Seeded(r.Id, DateTime.SpecifyKind(r.Utc, DateTimeKind.Utc), i % 2 == 0)).ToList();
    }

    private static List<string> Newest(IEnumerable<Seeded> rows, bool numeric = true) =>
        (
            numeric
                ? rows.OrderByDescending(r => r.Utc).ThenByDescending(r => long.Parse(r.Id, CultureInfo.InvariantCulture))
                : rows.OrderByDescending(r => r.Utc).ThenByDescending(r => r.Id, StringComparer.Ordinal)
        )
            .Select(r => r.Id)
            .ToList();

    /// <summary>The whole checklist for one list, with the rows (<paramref name="expected"/>) newest first.</summary>
    private static async Task CheckAsync<T>(
        Func<string?, string?, Task<KeysetPage<T>>> read,
        Func<T, (DateTime Utc, string Id)> key,
        IReadOnlyList<string> expected
    )
    {
        List<string> Ids(KeysetPage<T> p) => p.Items.Select(i => key(i).Id).ToList();
        // First page: the newest rows, nothing newer.
        var first = await read(null, null);
        Assert.Equal(expected.Take(Size), Ids(first));
        Assert.False(first.HasNewer);
        Assert.True(first.HasOlder);

        // Older all the way down: every row once, in order, across ties.
        var page = first;
        var seen = Ids(first);
        while (page.HasOlder)
        {
            page = await read(page.OlderCursor, null);
            Assert.True(page.HasNewer);
            seen.AddRange(Ids(page));
        }

        Assert.Equal(expected, seen);
        Assert.False(page.HasOlder);

        // Newer all the way back up.
        var back = Ids(page);
        while (page.HasNewer)
        {
            page = await read(null, page.NewerCursor);
            back.InsertRange(0, Ids(page));
        }

        Assert.Equal(expected, back);
        Assert.False(page.HasNewer);

        // A cursor at the oldest edge reads no rows but still leads back; at the newest edge the same the other way.
        var oldest = key(await RowAsync(read, expected, expected.Count - 1, key));
        var past = await read(KeysetCursor.Format(oldest.Utc, oldest.Id), null);
        Assert.Empty(past.Items);
        Assert.True(past.HasNewer);
        Assert.False(past.HasOlder);
        var upFromEdge = await read(null, past.NewerCursor);
        Assert.Equal(expected.Skip(expected.Count - 1 - Size).Take(Size), Ids(upFromEdge));

        var newest = key(first.Items[0]);
        var above = await read(null, KeysetCursor.Format(newest.Utc, newest.Id));
        Assert.Empty(above.Items);
        Assert.True(above.Restart);
        Assert.False(above.HasNewer);
        Assert.False(above.HasOlder);

        // Garbage never fails; it is the first page.
        foreach (
            var junk in new[]
            {
                "garbage",
                "-",
                "5-",
                "-5",
                "1-x",
                "x-1",
                "99999999999999999999-1",
                "1-99999999999999999999999",
                "1--1",
                " ",
                "1-1-1",
            }
        )
        {
            Assert.Equal(expected.Take(Size), Ids(await read(junk, null)));
            Assert.Equal(expected.Take(Size), Ids(await read(null, junk)));
        }
    }

    /// <summary>The row at <paramref name="index"/> of the expected order, found by walking pages (no store call is special-cased).</summary>
    private static async Task<T> RowAsync<T>(
        Func<string?, string?, Task<KeysetPage<T>>> read,
        IReadOnlyList<string> expected,
        int index,
        Func<T, (DateTime Utc, string Id)> key
    )
    {
        var page = await read(null, null);
        var all = page.Items.ToList();
        while (page.HasOlder)
        {
            page = await read(page.OlderCursor, null);
            all.AddRange(page.Items);
        }

        return all.Single(r => key(r).Id == expected[index]);
    }

    private static KeysetRequest Req(string? before, string? after, bool numeric = true) =>
        KeysetRequest.From(before, after, Size, numeric);

    // ------------------------------------------------------------------ request log (traffic)

    [Fact]
    public async Task Traffic_pages_by_keyset_and_keeps_filters()
    {
        using var f = new SiteFactory();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        for (var i = 0; i < Seconds.Length; i++)
            await db.ExecuteAsync(
                "INSERT INTO request_log (utc, method, path, status, duration_ms, device) VALUES (@utc, 'GET', @path, 200, 5, 'desktop')",
                new { utc = At(i), path = i % 2 == 0 ? "/keyset/even" : "/keyset/odd" }
            );
        var seeded = await ReadBackAsync(
            db,
            "SELECT CAST(id AS CHAR) AS Id, utc AS Utc FROM request_log WHERE path LIKE '/keyset/%' ORDER BY id"
        );
        var stats = f.Services.GetRequiredService<TrafficStats>();
        var window = new TrafficQuery(Base.AddDays(-1), Base.AddDays(1), Path: "/keyset/", IncludeStatic: true) { Size = Size };

        await CheckAsync(
            (b, a) => stats.RowsAsync(window with { Before = b, After = a }),
            r => (r.Utc, r.Id.ToString(CultureInfo.InvariantCulture)),
            Newest(seeded)
        );
        await CheckAsync(
            (b, a) => stats.RowsAsync(window with { Path = "/keyset/even", Before = b, After = a }),
            r => (r.Utc, r.Id.ToString(CultureInfo.InvariantCulture)),
            Newest(seeded.Where(s => s.Even))
        );
        Assert.Equal(8, (await stats.RowsAsync(window)).Total);
    }

    // ------------------------------------------------------------------ errors

    [Fact]
    public async Task Errors_page_by_keyset_and_keep_filters()
    {
        using var f = new SiteFactory();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        for (var i = 0; i < Seconds.Length; i++)
            await db.ExecuteAsync(
                "INSERT INTO error_log (utc, trace_id, source, exception_type, message, detail) VALUES (@utc, @trace, 'test', 'X', @message, 'd')",
                new
                {
                    utc = At(i),
                    trace = i.ToString("x32", CultureInfo.InvariantCulture),
                    message = i % 2 == 0 ? "keyset even" : "keyset odd",
                }
            );
        var seeded = await ReadBackAsync(
            db,
            "SELECT CAST(id AS CHAR) AS Id, utc AS Utc FROM error_log WHERE message LIKE 'keyset%' ORDER BY id"
        );
        var log = f.Services.GetRequiredService<ErrorLog>();

        await CheckAsync(
            (b, a) => log.SearchAsync(null, "keyset", Req(b, a), default),
            e => (e.Utc, e.Id.ToString(CultureInfo.InvariantCulture)),
            Newest(seeded)
        );
        await CheckAsync(
            (b, a) => log.SearchAsync(null, "keyset even", Req(b, a), default),
            e => (e.Utc, e.Id.ToString(CultureInfo.InvariantCulture)),
            Newest(seeded.Where(s => s.Even))
        );
        Assert.Equal(8, (await log.SearchAsync(null, "keyset", Req(null, null), default)).Total);
    }

    // ------------------------------------------------------------------ app log

    [Fact]
    public async Task App_log_pages_by_keyset_and_keeps_filters()
    {
        using var f = new SiteFactory();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        for (var i = 0; i < Seconds.Length; i++)
            await db.ExecuteAsync(
                "INSERT INTO app_log (utc, level, category, message) VALUES (@utc, @level, 'keyset.sample', 'm')",
                new { utc = At(i), level = i % 2 == 0 ? "Error" : "Warning" }
            );
        var seeded = await ReadBackAsync(
            db,
            "SELECT CAST(id AS CHAR) AS Id, utc AS Utc FROM app_log WHERE category = 'keyset.sample' ORDER BY id"
        );
        var store = f.Services.GetRequiredService<AppLogStore>();

        await CheckAsync(
            (b, a) => store.SearchAsync(null, "keyset", null, null, Req(b, a), default),
            e => (e.Utc, e.Id.ToString(CultureInfo.InvariantCulture)),
            Newest(seeded)
        );
        await CheckAsync(
            (b, a) => store.SearchAsync("Error", "keyset", null, null, Req(b, a), default),
            e => (e.Utc, e.Id.ToString(CultureInfo.InvariantCulture)),
            Newest(seeded.Where(s => s.Even))
        );
    }

    // ------------------------------------------------------------------ site requests

    [Fact]
    public async Task Site_requests_page_by_keyset_and_keep_filters()
    {
        using var f = new SiteFactory();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        for (var i = 0; i < Seconds.Length; i++)
            await db.ExecuteAsync(
                "INSERT INTO site_requests (utc, source, resource_key, step, method, url, user_agent, outcome, wait_ms, duration_ms) "
                    + "VALUES (@utc, 'keyset', @key, 'read', 'GET', 'https://example.test/x', 'ua', @outcome, 0, 1)",
                new
                {
                    utc = At(i),
                    key = $"k{i}",
                    outcome = i % 2 == 0 ? "ok" : "http-error",
                }
            );
        var seeded = await ReadBackAsync(
            db,
            "SELECT CAST(id AS CHAR) AS Id, utc AS Utc FROM site_requests WHERE source = 'keyset' ORDER BY id"
        );
        var log = f.Services.GetRequiredService<SiteRequestLog>();

        await CheckAsync(
            (b, a) => log.SearchAsync(new SiteRequestFilter(Source: "keyset"), Req(b, a), default),
            r => (r.Utc, r.Id.ToString(CultureInfo.InvariantCulture)),
            Newest(seeded)
        );
        await CheckAsync(
            (b, a) => log.SearchAsync(new SiteRequestFilter(Outcome: "ok", Source: "keyset"), Req(b, a), default),
            r => (r.Utc, r.Id.ToString(CultureInfo.InvariantCulture)),
            Newest(seeded.Where(s => s.Even))
        );
    }

    // ------------------------------------------------------------------ audit

    [Fact]
    public async Task Audit_pages_by_keyset_and_keeps_filters()
    {
        using var f = new SiteFactory();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        for (var i = 0; i < Seconds.Length; i++)
            await db.ExecuteAsync(
                "INSERT INTO audit_log (utc, action, outcome) VALUES (@utc, @action, 'ok')",
                new { utc = At(i), action = i % 2 == 0 ? "keyset.even" : "keyset.odd" }
            );
        var seeded = await ReadBackAsync(
            db,
            "SELECT CAST(id AS CHAR) AS Id, utc AS Utc FROM audit_log WHERE action LIKE 'keyset.%' ORDER BY id"
        );
        var audit = f.Services.GetRequiredService<AuditLog>();

        await CheckAsync(
            (b, a) => audit.SearchAsync(new AuditQuery(Action: "keyset."), Req(b, a)),
            e => (e.Utc, e.Id.ToString(CultureInfo.InvariantCulture)),
            Newest(seeded)
        );
        await CheckAsync(
            (b, a) => audit.SearchAsync(new AuditQuery(Action: "keyset.even"), Req(b, a)),
            e => (e.Utc, e.Id.ToString(CultureInfo.InvariantCulture)),
            Newest(seeded.Where(s => s.Even))
        );
        // A date range narrows the rows and the cursor still walks inside it.
        var range = new AuditQuery(Action: "keyset.", FromUtc: Base.AddSeconds(1), ToUtc: Base.AddSeconds(3));
        Assert.Equal(3, (await audit.SearchAsync(range, Req(null, null))).Total);
    }

    // ------------------------------------------------------------------ registered players

    [Fact]
    public async Task Registered_players_page_by_keyset_with_governor_id_as_the_tie_break()
    {
        using var f = new SiteFactory();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        for (var i = 0; i < Seconds.Length; i++)
            await db.ExecuteAsync(
                "INSERT INTO gift_code_players (governor_id, nickname, source, paused, created_utc, updated_utc) VALUES (@id, @name, 'owner', FALSE, @utc, @utc)",
                new
                {
                    id = (100000000 + i).ToString(CultureInfo.InvariantCulture),
                    name = i % 2 == 0 ? "keyset even" : "keyset odd",
                    utc = At(i),
                }
            );
        var seeded = await ReadBackAsync(
            db,
            "SELECT governor_id AS Id, created_utc AS Utc FROM gift_code_players WHERE nickname LIKE 'keyset%' ORDER BY governor_id"
        );
        var players = f.Services.GetRequiredService<GiftCodePlayers>();

        await CheckAsync(
            (b, a) => players.SearchAsync("keyset", null, null, Req(b, a, numeric: false)),
            p => (p.CreatedUtc, p.GovernorId),
            Newest(seeded, numeric: false)
        );
        await CheckAsync(
            (b, a) => players.SearchAsync("keyset even", null, null, Req(b, a, numeric: false)),
            p => (p.CreatedUtc, p.GovernorId),
            Newest(seeded.Where(s => s.Even), numeric: false)
        );
    }

    // ------------------------------------------------------------------ claims of one code

    [Fact]
    public async Task Claims_page_by_keyset_for_one_code_and_status()
    {
        using var f = new SiteFactory();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        for (var i = 0; i < Seconds.Length; i++)
        {
            await db.ExecuteAsync(
                "INSERT INTO gift_code_redemptions (code_id, governor_id, status, next_attempt_utc, updated_utc) VALUES (7, @id, @status, @utc, @utc)",
                new
                {
                    id = (200000000 + i).ToString(CultureInfo.InvariantCulture),
                    status = i % 2 == 0 ? "success" : "already",
                    utc = At(i),
                }
            );
            // Another code's claims must never leak into this code's list.
            await db.ExecuteAsync(
                "INSERT INTO gift_code_redemptions (code_id, governor_id, status, next_attempt_utc, updated_utc) VALUES (8, @id, 'success', @utc, @utc)",
                new { id = (300000000 + i).ToString(CultureInfo.InvariantCulture), utc = At(i) }
            );
        }

        var seeded = await ReadBackAsync(
            db,
            "SELECT governor_id AS Id, updated_utc AS Utc FROM gift_code_redemptions WHERE code_id = 7 ORDER BY governor_id"
        );
        var redeem = f.Services.GetRequiredService<GiftRedeemService>();

        await CheckAsync(
            (b, a) => redeem.ClaimedPlayersAsync(7, "success", Req(b, a, numeric: false)),
            p => (p.UpdatedUtc, p.GovernorId),
            Newest(seeded.Where(s => s.Even), numeric: false)
        );
        await CheckAsync(
            (b, a) => redeem.ClaimedPlayersAsync(7, "already", Req(b, a, numeric: false)),
            p => (p.UpdatedUtc, p.GovernorId),
            Newest(seeded.Where(s => !s.Even), numeric: false)
        );
    }
}
