using Kingshot_Utils.Features.GiftCodes.Sources;
using Kingshot_Utils.Tests.Infrastructure;

namespace Kingshot_Utils.Tests.GiftCodes;

public class ParserTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 15, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void KingshotNet_reads_active_codes_and_expiry()
    {
        var found = new KingshotNetParser().Parse(RoutingHttpHandler.Fixture("giftcodes_kingshotnet.html"), new(null, null), Now);

        Assert.Equal(["VIP777", "FORTHEKINGDOM"], found.Select(f => f.Code));
        Assert.Equal(new DateTime(2026, 12, 31, 23, 59, 59, DateTimeKind.Utc), found[0].ExpiresUtc);
        Assert.Equal(DateTimeKind.Utc, found[0].ExpiresUtc!.Value.Kind);
        Assert.Null(found[1].ExpiresUtc);
    }

    [Fact]
    public void KingshotNet_reads_codes_with_a_badge_and_today_or_tomorrow_expiry()
    {
        // The page's layout as of 2026-11-25: a "New"/"Hot" badge sits on the code's line, and the last day reads
        // "Expires today" (and "Expires tomorrow" the day before).
        var found = new KingshotNetParser().Parse(RoutingHttpHandler.Fixture("giftcodes_kingshotnet_badges.html"), new(null, null), Now);

        Assert.Equal(["VIP777", "THANKS4WORK", "SAYHIHI", "KS27TGS", "NEWYEAR27"], found.Select(f => f.Code));
        var endOfToday = Now.UtcDateTime.Date.AddDays(1).AddSeconds(-1);
        Assert.Equal(endOfToday, found[2].ExpiresUtc);
        Assert.Equal(endOfToday.AddDays(1), found[4].ExpiresUtc);
        Assert.Equal(endOfToday.AddDays(1), found[1].ExpiresUtc); // "Expires in 1 day"
        Assert.Null(found[3].ExpiresUtc);
        Assert.DoesNotContain(found, f => f.Code == "1T1G2D2");
    }

    [Theory]
    [InlineData("SAYHI New")]
    [InlineData("SAYHI new")]
    [InlineData("SAYHI Hot")]
    public void KingshotNet_badge_word_after_a_code_is_dropped(string line)
    {
        var page = $"<h2>Active Gift Codes</h2><div>{line}</div><div>No expiry announced</div><h2>How to Redeem</h2>";
        Assert.Equal(["SAYHI"], new KingshotNetParser().Parse(page, new(null, null), Now).Select(f => f.Code));
    }

    [Fact]
    public void KingshotNet_two_words_that_are_not_a_badge_are_not_a_code()
    {
        var page = "<h2>Active Gift Codes</h2><div>Remove ads</div><div>No expiry announced</div><h2>How to Redeem</h2>";
        Assert.Empty(new KingshotNetParser().Parse(page, new(null, null), Now));
    }

    [Fact]
    public void PocketGamer_reads_active_section()
    {
        var found = new SectionListParser().Parse(
            RoutingHttpHandler.Fixture("giftcodes_pocketgamer.html"),
            new("Active Kingshot codes", "Expired codes"),
            Now
        );

        Assert.Equal(["FORTHEKINGDOM", "OFFICIALSTORE1023", "KS1025", "Hangul2026", "EIDALADHA0527", "VIP888"], found.Select(f => f.Code));
        Assert.Equal(new DateTime(2026, 12, 31, 23, 59, 59, DateTimeKind.Utc), found[^1].ExpiresUtc);
        Assert.DoesNotContain(found, f => f.Code == "MIDAUTUMN26");
    }

    [Fact]
    public void Beebom_reads_active_section()
    {
        var found = new SectionListParser().Parse(
            RoutingHttpHandler.Fixture("giftcodes_beebom.html"),
            new("All New Kingshot Codes", "Expired Kingshot Codes"),
            Now
        );

        Assert.Equal(["AKeYD8gK8", "EXPLORETHEWORLD", "Kingshot888", "VIP777"], found.Select(f => f.Code));
        Assert.All(found, f => Assert.Null(f.ExpiresUtc));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("A heading the page does not have")]
    public void Section_parser_without_start_marker_finds_nothing(string? start)
    {
        Assert.Empty(new SectionListParser().Parse(RoutingHttpHandler.Fixture("giftcodes_beebom.html"), new(start, null), Now));
    }

    [Fact]
    public void KingshotOptimizer_reads_active_codes_and_never_the_expired_list()
    {
        var found = new KingshotOptimizerParser().Parse(
            RoutingHttpHandler.Fixture("giftcodes_kingshotoptimizer.html"),
            new(null, null),
            Now
        );

        // Rewards ("Gold Key", "1 Gems") and the Copy buttons around each code are not codes; the page gives no dates.
        Assert.Equal(["11OFFICIALSTORE08", "FORTHEKINGDOM", "VIP777"], found.Select(f => f.Code));
        Assert.All(found, f => Assert.Null(f.ExpiresUtc));
        Assert.DoesNotContain(found, f => f.Code is "KS1104" or "Kingshot888" or "NOTACODE99");
    }

    [Theory]
    [InlineData("<html><body><h1>Maintenance</h1><code>VIP777</code></body></html>")]
    [InlineData("<html><body><h2>Expired codes</h2><code>KS1104</code></body></html>")]
    public void KingshotOptimizer_page_without_the_active_section_finds_nothing(string body) =>
        Assert.Empty(new KingshotOptimizerParser().Parse(body, new(null, null), Now));

    [Fact]
    public void KingshotOptimizer_active_section_runs_to_the_end_when_no_heading_follows() =>
        Assert.Equal(
            ["NEWCODE1", "OTHER22"],
            new KingshotOptimizerParser()
                .Parse(
                    "<h3 class=\"x\"> Active Codes </h3><div><code>NEWCODE1</code> <code> OTHER22 </code><code>NEWCODE1</code><code>no</code></div>",
                    new(null, null),
                    Now
                )
                .Select(f => f.Code)
        );

    [Fact]
    public void KingshotNet_page_without_the_section_finds_nothing() =>
        Assert.Empty(new KingshotNetParser().Parse("<html><body><h1>Maintenance</h1></body></html>", new(null, null), Now));

    [Theory]
    [InlineData("December 31, 2026")]
    [InlineData("31st December 2026")]
    [InlineData("Dec 31 2026")]
    [InlineData("12/31/2026")]
    public void Written_dates_end_that_day(string text) =>
        Assert.Equal(new DateTime(2026, 12, 31, 23, 59, 59, DateTimeKind.Utc), CodeText.EndOfDay(text));

    [Fact]
    public void Html_text_drops_scripts_and_decodes_entities()
    {
        var lines = HtmlText.Lines("<p>A&amp;B</p><script>var x='<p>no</p>';</script><div>C&nbsp;D</div>");
        Assert.Equal(["A&B", "C D"], lines);
    }

    [Fact]
    public void KingshotNetApi_reads_every_code_with_its_utc_expiry_past_ones_included()
    {
        var found = new KingshotNetApiParser().Parse(RoutingHttpHandler.Fixture("giftcodes_kingshotnet_api.json"), new(null, null), Now);

        Assert.Equal(["KS27TGS", "VIP777", "KINGSHOTXMAS"], found.Select(f => f.Code));
        Assert.Null(found[0].ExpiresUtc); // expiresAt: null means no expiry is announced
        Assert.Equal(new DateTime(2026, 12, 31, 0, 0, 0, DateTimeKind.Utc), found[1].ExpiresUtc);
        Assert.Equal(DateTimeKind.Utc, found[1].ExpiresUtc!.Value.Kind);
        // Already past: still returned, so the store can keep or mark the code expired.
        Assert.Equal(new DateTime(2025, 12, 31, 0, 0, 0, DateTimeKind.Utc), found[2].ExpiresUtc);
    }

    [Fact]
    public void KingshotNetApi_keeps_the_first_listing_of_a_code_and_skips_entries_that_are_not_codes()
    {
        const string body =
            """{"status":"success","data":{"giftCodes":[{"code":"VIP777","expiresAt":null},{"code":"vip777","expiresAt":"2026-12-31T00:00:00Z"},{"code":"no spaces!","expiresAt":null},{"code":42},{"expiresAt":null},{"code":"GOOD01","expiresAt":"not a date"}]}}""";

        var found = new KingshotNetApiParser().Parse(body, new(null, null), Now);

        Assert.Equal(["VIP777", "GOOD01"], found.Select(f => f.Code));
        Assert.Null(found[1].ExpiresUtc); // an unreadable date is no announced expiry, never a guess
    }

    [Theory]
    [InlineData("<html><body>Not JSON</body></html>")]
    [InlineData("""{"status":"error","message":"rate limited"}""")]
    [InlineData("""{"status":"success","data":{"codes":[]}}""")]
    [InlineData("""{"status":"success","data":{"giftCodes":{"code":"VIP777"}}}""")]
    [InlineData("""[1,2,3]""")]
    public void KingshotNetApi_wrong_shape_is_a_parse_failure(string body) =>
        Assert.Throws<GiftCodeParseException>(() => new KingshotNetApiParser().Parse(body, new(null, null), Now));

    [Fact]
    public void KingshotNetApi_an_empty_list_is_not_a_parse_failure() =>
        Assert.Empty(
            new KingshotNetApiParser().Parse("""{"status":"success","data":{"giftCodes":[]}}""", new(null, null), Now)
        );
}
