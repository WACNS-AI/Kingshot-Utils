using System.Net;
using System.Text.RegularExpressions;
using Dapper;
using Kingshot_Utils.Admin;
using Kingshot_Utils.Data;
using Kingshot_Utils.Paging;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Paging;

public class KeysetTests
{
    private static IQueryCollection Query(string raw) => new QueryCollection(QueryHelpers.ParseQuery(raw));

    [Theory]
    [InlineData("638000000000000000-1234", true)]
    [InlineData("0-0", true)]
    [InlineData("638000000000000000-9223372036854775807", true)]
    [InlineData("", false)]
    [InlineData(null, false)]
    [InlineData("garbage", false)]
    [InlineData("-", false)]
    [InlineData("638-", false)]
    [InlineData("-5", false)]
    [InlineData("1-x", false)]
    [InlineData("x-1", false)]
    [InlineData("1--1", false)]
    [InlineData("1-2-3", false)]
    [InlineData("+1-2", false)]
    [InlineData("1-+2", false)]
    [InlineData("-1-2", false)]
    [InlineData("99999999999999999999-1", false)] // ticks past long
    [InlineData("3155378975999999999-1", true)] // DateTime.MaxValue.Ticks
    [InlineData("3155378976000000000-1", false)] // one past it
    [InlineData("1-9223372036854775808", false)] // id past long
    [InlineData("1-١٢٣", false)] // non-ASCII digits
    public void A_cursor_is_read_only_when_it_is_ticks_dash_id(string? raw, bool valid)
    {
        Assert.Equal(valid, KeysetCursor.Parse(raw) is not null);
    }

    [Fact]
    public void A_cursor_round_trips_and_text_ids_stay_text()
    {
        var utc = new DateTime(2026, 12, 4, 10, 30, 0, 123, DateTimeKind.Utc).AddTicks(4560);
        var text = KeysetCursor.Format(utc, 1234L);
        var cursor = KeysetCursor.Parse(text)!;
        Assert.Equal(utc, cursor.Utc);
        Assert.Equal(1234, cursor.IdNumber);
        Assert.Equal(text, cursor.ToString());

        // Governor IDs are digit strings too, but a long one is not a number.
        Assert.NotNull(KeysetCursor.Parse("1-99999999999999999999", numericId: false));
        Assert.Null(KeysetCursor.Parse("1-99999999999999999999", numericId: true));
        Assert.Null(KeysetCursor.Parse("1-" + new string('9', 21), numericId: false));
    }

    [Fact]
    public void A_request_prefers_before_then_after_and_falls_back_to_the_first_page()
    {
        var both = KeysetRequest.From("5-1", "6-2", 10);
        Assert.Equal(KeysetDirection.Older, both.Direction);
        Assert.Equal("5-1", both.Cursor!.ToString());

        Assert.Equal(KeysetDirection.Newer, KeysetRequest.From("junk", "6-2", 10).Direction);
        Assert.Equal(KeysetDirection.First, KeysetRequest.From("junk", "junk", 10).Direction);
        Assert.Null(KeysetRequest.From(null, null, 10).Cursor);
        Assert.Equal(1, KeysetRequest.From(null, null, 0).Size);
        Assert.Equal(PageRequest.MaxSize, KeysetRequest.From(null, null, 5000).Size);
        Assert.Equal(11, KeysetRequest.From(null, null, 10).Take);
    }

    [Fact]
    public void The_seek_condition_follows_the_direction()
    {
        var args = new DynamicParameters();
        var (first, firstOrder) = KeysetRequest.From(null, null, 5).Seek("utc", "id", args);
        Assert.Null(first);
        Assert.Equal("utc DESC, id DESC", firstOrder);

        var (older, olderOrder) = KeysetRequest.From("5-1", null, 5).Seek("utc", "id", args);
        Assert.Equal("(utc < @kUtc OR (utc = @kUtc AND id < @kId))", older);
        Assert.Equal("utc DESC, id DESC", olderOrder);

        var (newer, newerOrder) = KeysetRequest.From(null, "5-1", 5).Seek("utc", "id", args);
        Assert.Equal("(utc > @kUtc OR (utc = @kUtc AND id > @kId))", newer);
        Assert.Equal("utc ASC, id ASC", newerOrder);
    }

    [Fact]
    public void Finish_drops_the_extra_row_and_points_both_ways()
    {
        static string C(int n) => $"{n}-{n}";
        int[] rows = [9, 8, 7, 6];

        var first = KeysetRequest.FirstPage(3).Finish(rows, n => C(n));
        Assert.Equal([9, 8, 7], first.Items);
        Assert.Null(first.NewerCursor);
        Assert.Equal("7-7", first.OlderCursor);

        var older = KeysetRequest.From("10-10", null, 3).Finish(rows, n => C(n));
        Assert.Equal("9-9", older.NewerCursor);
        Assert.Equal("7-7", older.OlderCursor);

        var last = KeysetRequest.From("10-10", null, 3).Finish(new[] { 5, 4 }, n => C(n));
        Assert.Equal("5-5", last.NewerCursor);
        Assert.Null(last.OlderCursor);

        // Newer rows arrive nearest first (ascending) and leave newest first.
        var newer = KeysetRequest.From(null, "1-1", 3).Finish(new[] { 2, 3, 4, 5 }, n => C(n));
        Assert.Equal([4, 3, 2], newer.Items);
        Assert.Equal("4-4", newer.NewerCursor);
        Assert.Equal("2-2", newer.OlderCursor);

        var top = KeysetRequest.From(null, "1-1", 3).Finish(new[] { 2, 3 }, n => C(n));
        Assert.Null(top.NewerCursor);
        Assert.Equal("2-2", top.OlderCursor);
    }

    [Fact]
    public void An_empty_page_still_leads_back()
    {
        var pastOldest = KeysetRequest.From("7-7", null, 3).Finish(Array.Empty<int>(), n => $"{n}-{n}");
        Assert.Equal("7-7", pastOldest.NewerCursor);
        Assert.Null(pastOldest.OlderCursor);

        var pastNewest = KeysetRequest.From(null, "7-7", 3).Finish(Array.Empty<int>(), n => $"{n}-{n}");
        Assert.True(pastNewest.Restart);
        Assert.Null(pastNewest.NewerCursor);

        var none = KeysetRequest.FirstPage(3).Finish(Array.Empty<int>(), n => $"{n}-{n}");
        Assert.False(PagerVm.ForKeyset(none).Visible);
    }

    [Fact]
    public void Keyset_links_do_not_carry_one_shot_flash_keys()
    {
        var query = Query("?done=saved&saved=1&error=bad&n=3&k=1&x=2&path=%2Fa&before=5-1");
        Assert.Equal("/admin/gift-redeem?path=%2Fa&before=9-9#players", PagerVm.KeysetHref("/admin/gift-redeem", query, "before", "9-9", "players"));
        Assert.Equal("/admin/gift-redeem?path=%2Fa#players", PagerVm.KeysetHref("/admin/gift-redeem", query, null, null, "players"));
    }

    [Fact]
    public void Keyset_links_keep_filters_swap_the_cursor_and_drop_the_old_page_number()
    {
        var query = Query("?path=%2Fa%20b&status=200&before=5-1&after=6-2&page=3");
        Assert.Equal("/admin/traffic?path=%2Fa%20b&status=200&before=9-9", PagerVm.KeysetHref("/admin/traffic", query, "before", "9-9"));
        Assert.Equal("/admin/traffic?path=%2Fa%20b&status=200&after=9-9", PagerVm.KeysetHref("/admin/traffic", query, "after", "9-9"));
        Assert.Equal("/admin/traffic?path=%2Fa%20b&status=200", PagerVm.KeysetHref("/admin/traffic", query, null, null));
        Assert.Equal("/x#players", PagerVm.KeysetHref("/x", Query(""), null, null, "players"));
        Assert.Equal("/x?before=1-2#players", PagerVm.KeysetHref("/x", Query("?before=9-9"), "before", "1-2", "players"));
    }

    [Fact]
    public void A_keyset_pager_is_visible_only_when_it_has_somewhere_to_go()
    {
        Assert.False(new PagerVm(1, 1, 0) { Keyset = new KeysetNav(null, null) }.Visible);
        Assert.True(new PagerVm(1, 1, 0) { Keyset = new KeysetNav("1-1", null) }.Visible);
        Assert.True(new PagerVm(1, 1, 0) { Keyset = new KeysetNav(null, "1-1") }.Visible);
        Assert.False(new PagerVm(1, 1, 5).Visible);
    }

    // ------------------------------------------------------------------ the pager as rendered on a page

    private static async Task SeedErrorsAsync(SiteFactory f, int count)
    {
        var db = f.Services.GetRequiredService<IMySqlDb>();
        for (var i = 0; i < count; i++)
            await db.ExecuteAsync(
                "INSERT INTO error_log (utc, trace_id, source, exception_type, message, detail) VALUES (@utc, @trace, 'test', 'X', @message, 'd')",
                new
                {
                    utc = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(i / 2), // pairs share a time
                    trace = i.ToString("x32", System.Globalization.CultureInfo.InvariantCulture),
                    message = $"keyset-{(i % 2 == 0 ? "even" : "odd")}-{i:00}",
                }
            );
    }

    private static string Link(string html, string marker)
    {
        var m = Regex.Match(html, $"href=\"([^\"]+)\"[^>]*{marker}");
        return m.Success ? WebUtility.HtmlDecode(m.Groups[1].Value) : "";
    }

    [Fact]
    public async Task The_pager_shows_newer_and_older_links_and_hides_them_at_the_ends()
    {
        using var f = new SiteFactory();
        var settings = f.Services.GetRequiredService<ISiteSettingsService>();
        await settings.SaveAsync((await settings.GetAsync()) with { AdminListPageSize = SiteSettings.MinListPageSize });
        await SeedErrorsAsync(f, 12);
        var owner = await AdminSession.SignedInAsync(f);

        async Task<string> Get(string url) => await (await owner.GetAsync(url)).Content.ReadAsStringAsync();

        var first = await Get("/admin/errors?q=keyset");
        Assert.Equal(5, Regex.Matches(first, "data-error-id=").Count);
        Assert.Contains("data-pager=\"keyset\"", first);
        Assert.Contains("data-errors-total=\"12\"", first);
        Assert.DoesNotContain("data-pager-newer", first);
        Assert.DoesNotContain("data-pager-newest", first);
        var older = Link(first, "data-pager-older");
        Assert.Contains("q=keyset", older);
        Assert.Matches("before=[0-9]+-[0-9]+", older);

        var second = await Get(older);
        Assert.Equal(5, Regex.Matches(second, "data-error-id=").Count);
        Assert.Contains("data-pager-newer", second);
        Assert.Contains("data-pager-older", second);
        var newer = Link(second, "data-pager-newer");
        Assert.Contains("q=keyset", newer);
        Assert.Matches("after=[0-9]+-[0-9]+", newer);
        Assert.DoesNotContain("before=", newer);
        Assert.DoesNotContain("before=", Link(second, "data-pager-newest"));

        var third = await Get(Link(second, "data-pager-older"));
        Assert.Equal(2, Regex.Matches(third, "data-error-id=").Count);
        Assert.Contains("data-pager-newer", third);
        Assert.DoesNotContain("data-pager-older", third);

        // Back up from the last page reaches the same rows as the second page.
        var back = await Get(Link(third, "data-pager-newer"));
        Assert.Equal(
            Regex.Matches(second, "data-error-id=\"(\\d+)\"").Select(m => m.Groups[1].Value),
            Regex.Matches(back, "data-error-id=\"(\\d+)\"").Select(m => m.Groups[1].Value)
        );

        // The text filter travels with the cursor: even rows only, three pages of 5, 1.
        var evens = await Get("/admin/errors?q=keyset-even");
        Assert.Equal(5, Regex.Matches(evens, "data-error-id=").Count);
        Assert.Contains("data-errors-total=\"6\"", evens);
        Assert.Equal(1, Regex.Matches(await Get(Link(evens, "data-pager-older")), "data-error-id=").Count);
    }

    [Theory]
    [InlineData("?before=garbage")]
    [InlineData("?after=999999999999999999999999-1")]
    [InlineData("?before=zzz&after=zzz")]
    [InlineData("?page=3")]
    [InlineData("?before=%00&after=%FF")]
    public async Task A_bad_cursor_or_an_old_page_link_shows_the_first_page(string query)
    {
        using var f = new SiteFactory();
        await SeedErrorsAsync(f, 3);
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.GetAsync("/admin/errors" + query);
        var html = await res.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal(3, Regex.Matches(html, "data-error-id=").Count);
        Assert.DoesNotContain("data-pager-newer", html);
    }
}
