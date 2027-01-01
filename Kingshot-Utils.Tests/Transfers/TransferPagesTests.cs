using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.SitePages;
using Kingshot_Utils.Features.Transfers;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Tests.Feeds;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Kingshot_Utils.Tests.Transfers;

/// <summary>The transfers pages and the section on the kingdom page, as a visitor gets them (needs MySQL).</summary>
public sealed class TransferPagesTests : IDisposable
{
    private const string Month = "2026-11";
    private const string Older = "2026-09";
    private const string Future = "2027-01";
    private const int Kid = 1241;
    private const string KingdomPage = "/kingdoms/1241";
    private const string TransfersPage = "/kingdoms/1241/transfers";
    private const string BotAgent = "Mozilla/5.0 (compatible; Googlebot/2.1; +http://www.google.com/bot.html)";
    private static readonly DateTime Now = FeedTestSite.T0.UtcDateTime;
    private static readonly TransferGroupRow Six = new(6, 1200, 1300, null);
    private static readonly TransferGroupRow Seven = new(7, 1301, 1400, null);

    private readonly FeedTestSite _e = new();
    private readonly TransferStore _store;
    private readonly HttpClient _client;

    public TransferPagesTests()
    {
        _e.Site.WithConfig("Jobs:Enabled", "false");
        _e.Fake.Kingdom.Returns(TestFixtures.Load<KingdomDetailDto>("kingdom_boards.json"));
        _e.Fake.Kingdoms.Returns(TestFixtures.Load<KingdomPage>("kingdoms_page.json"));
        _e.Fake.KingdomTransfers.Returns(Answer());
        _client = _e.Site.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        _store = _e.Get<TransferStore>();
    }

    public void Dispose()
    {
        _client.Dispose();
        _e.Dispose();
    }

    private static KingdomTransfersDto Answer() => new() { Ok = true, In = [Player(11, 1505, Kid, 512)], Out = [Player(12, Kid, 1600, 100)] };

    private static TransferMoveDto Player(long uid, int from, int to, long? power) =>
        new()
        {
            Uid = uid,
            GovernorId = uid + 1000,
            NickName = "Mover " + uid.ToString(CultureInfo.InvariantCulture),
            AllianceAbbr = "PHX",
            Power = power,
            TownCenterLevel = 30,
            FromKingdom = from,
            ToKingdom = to,
        };

    private static TransferWindow Window(string month, DateTime starts, DateTime ends, params TransferGroupRow[] groups) =>
        new(month, "Source name", starts, ends, false, groups);

    private static TransferWindow Live(params TransferGroupRow[] groups) => Window(Month, Now.AddDays(-1), Now.AddDays(3), groups);

    private static TransferWindow Ended(params TransferGroupRow[] groups) => Window(Older, Now.AddDays(-60), Now.AddDays(-56), groups);

    private async Task SeedAsync(params TransferWindow[] windows)
    {
        await _e.TransfersOnAsync();
        await _e.SetSiteAsync(s => s with { HomeKingdomId = Kid });
        await _store.SaveIndexAsync(windows, Now, default);
    }

    private Task SaveGroupAsync(TransferGroupRow group, string month, params TransferMoveDto[] moves) =>
        _store.SaveGroupAsync(month, group, TransferRows.From(moves), null, Now, default);

    private async Task<(HttpStatusCode Status, string Html, string? Location)> Get(string url, string culture = "en", string? userAgent = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Add("Cookie", $".AspNetCore.Culture=c%3D{culture}%7Cuic%3D{culture}");
        if (userAgent is not null)
            request.Headers.TryAddWithoutValidation("User-Agent", userAgent);
        using var response = await _client.SendAsync(request);
        return (response.StatusCode, WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync()), response.Headers.Location?.OriginalString);
    }

    private async Task<string> Html(string url, string culture = "en")
    {
        var (status, html, _) = await Get(url, culture);
        Assert.True(status == HttpStatusCode.OK, $"{url}: {(int)status}");
        return html;
    }

    /// <summary>The page waits on the site's still clock for the read it caused, so the clock is moved until it gives up.</summary>
    private async Task<string> HtmlWhileLoading(string url, string culture = "en")
    {
        var page = Html(url, culture);
        Assert.True(await Eventually.UntilAsync(() =>
        {
            _e.Clock.Advance(TimeSpan.FromSeconds(1));
            return page.IsCompleted;
        }));
        return await page;
    }

    /// <summary>The kingdom page's transfers section; empty when the page has none.</summary>
    private static string Section(string html)
    {
        var start = html.IndexOf("data-block=\"transfers\"", StringComparison.Ordinal);
        return start < 0 ? "" : html[start..html.IndexOf("</section>", start, StringComparison.Ordinal)];
    }

    /// <summary>A transfers page's own markup: no cell carries a direction, the value inside it does.</summary>
    private static void NoCellSetsDirection(string html) => Assert.DoesNotMatch(@"<(td|th|dd|dt)\b[^>]*\sdir=", html);

    private static int[] RankedKids(string html) =>
        [.. Regex.Matches(html, "data-transfer-kid=\"(\\d+)\"").Select(m => int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture))];

    [Fact]
    public async Task With_the_feed_off_there_is_no_page_and_no_section()
    {
        await _store.SaveIndexAsync([Live()], Now, default);

        Assert.Equal(HttpStatusCode.NotFound, (await Get(TransfersPage)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await Get("/transfers")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await Get("/transfers/" + Month)).Status);
        Assert.DoesNotContain("data-block=\"transfers\"", await Html(KingdomPage));
        Assert.DoesNotContain("href=\"/transfers\"", await Html("/kingdoms"));
        Assert.DoesNotContain("href=\"/transfers\"", await Html("/intel/suggest?q=transfer"));
        Assert.Equal(0, _e.Fake.KingdomTransfers.Calls);
    }

    [Fact]
    public async Task With_the_feed_on_the_kingdoms_list_and_the_search_link_the_ranking()
    {
        await SeedAsync(Live());

        Assert.Contains("href=\"/transfers\"", await Html("/kingdoms"));
        Assert.Contains("href=\"/transfers\"", await Html("/intel/suggest?q=transfer"));

        await _e.Get<FeatureAccessStore>().SaveAsync("kingdom.transfers", "signed-in");

        Assert.DoesNotContain("href=\"/transfers\"", await Html("/kingdoms"));
        Assert.Equal("", Section(await Html(KingdomPage)));
        // The spotlight keeps the row of a locked page, which says how to get in; only a hidden feature loses it.
        Assert.Contains("href=\"/transfers\"", await Html("/intel/suggest?q=transfer"));
        await _e.Get<FeatureAccessStore>().SaveAsync("kingdom.transfers", "off");
        Assert.DoesNotContain("href=\"/transfers\"", await Html("/intel/suggest?q=transfer"));
        Assert.Equal(0, _e.Fake.KingdomTransfers.Calls);
    }

    [Fact]
    public async Task The_kingdom_page_lists_who_came_and_who_left()
    {
        await SeedAsync(Live(Six));
        await SaveGroupAsync(Six, Month, Player(11, 1505, Kid, 30_000_000), Player(12, Kid, 1600, 10_000_000));

        var came = await Html(TransfersPage);

        Assert.Contains("November 2026", came);
        Assert.Contains("Mover 11", came);
        Assert.DoesNotContain("Mover 12", came);
        Assert.Contains("[PHX]", came);
        Assert.Contains("href=\"/players/1011\"", came);
        Assert.Contains("href=\"/kingdoms/1505/transfers?month=2026-11\"", came);
        Assert.Matches(@"Came in</span>\s*<span class=""k-tab-count"">1</span>", came);
        Assert.Matches(@"Left</span>\s*<span class=""k-tab-count"">1</span>", came);
        Assert.Contains("+20M", came);
        Assert.Contains("data-transfer-asof", came);

        NoCellSetsDirection(came);
        Assert.Contains("<bdi dir=\"ltr\"><data", came);

        var left = await Html(TransfersPage + "?show=out");
        Assert.Contains("Mover 12", left);
        Assert.DoesNotContain("Mover 11", left);
        Assert.Contains("href=\"/kingdoms/1600/transfers?month=2026-11\"", left);
        Assert.Contains("Mover 11", await Html(TransfersPage + "?show=nonsense"));

        await _e.Get<FeatureAccessStore>().SaveAsync("player.lookup", "signed-in");
        var closed = await Html(TransfersPage);
        Assert.Contains("Mover 11", closed);
        Assert.DoesNotContain("href=\"/players/1011\"", closed);
    }

    [Theory]
    [InlineData("en", "in", "out", "See who left")]
    [InlineData("ar", "out", "in", "عرض القادمين")]
    public async Task An_empty_list_points_at_the_other_one(string culture, string show, string other, string label)
    {
        await SeedAsync(Live(Six));
        await SaveGroupAsync(Six, Month, show == "in" ? Player(11, Kid, 1600, 5) : Player(11, 1505, Kid, 5));

        var html = await Html($"{TransfersPage}?show={show}", culture);

        Assert.Contains($"<a class=\"k-empty__action\" href=\"{TransfersPage}?month={Month}&show={other}\">{label}</a>", html);
    }

    [Fact]
    public async Task The_ranking_puts_the_highest_net_power_first()
    {
        var seven = new TransferGroupRow(7, 1500, 1700, null);
        await SeedAsync(Live(Six, seven));
        await SaveGroupAsync(Six, Month, Player(11, 1210, 1220, 500), Player(12, 1230, 1220, 100));

        var (status, _, location) = await Get("/transfers");
        Assert.Equal((HttpStatusCode.Found, "/transfers/2026-11"), (status, location));

        var all = await Html("/transfers/" + Month);
        Assert.Equal([1220, 1230, 1210], RankedKids(all));
        Assert.Contains("href=\"/kingdoms/1220/transfers?month=2026-11\"", all);
        Assert.Contains("data-transfer-asof", all);
        Assert.Contains("data-transfer-incomplete", all);
        NoCellSetsDirection(all);
        Assert.Contains("<bdi dir=\"ltr\">+<data", all);
        Assert.Contains("k-tabs k-tabs--wrap\" aria-label=\"Transfer group\"", all);
        Assert.DoesNotContain("aria-label=\"Transfer month\"", all); // one month: nothing to choose
        var six = await Html("/transfers/2026-11?group=6");
        Assert.Equal([1220, 1230, 1210], RankedKids(six));
        Assert.Contains("data-transfer-text=\"not-loaded\"", await Html("/transfers/2026-11?group=7"));
        Assert.Equal(HttpStatusCode.NotFound, (await Get("/transfers/2026-11?group=9")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await Get("/transfers/2026-11?group=x")).Status);
        Assert.Equal(0, _e.Fake.KingdomTransfers.Calls);
    }

    [Theory]
    [InlineData("en", "There is no ranking for this transfer. Open a kingdom to see its moves.")]
    [InlineData("ar", "لا يوجد ترتيب لهذا الانتقال. افتح أي مملكة لترى المنتقلين منها وإليها.")]
    public async Task A_month_without_groups_has_no_ranking(string culture, string text)
    {
        await SeedAsync(Ended());

        var html = await Html("/transfers/" + Older, culture);

        Assert.Contains(text, html);
        Assert.Contains("class=\"k-empty__action\" href=\"/kingdoms\"", html);
        Assert.Contains("data-transfer-text=\"no-ranking\"", html);
        Assert.DoesNotContain("<table", html);
        Assert.Contains("2026", html[html.IndexOf("<header class=\"k-page-header", StringComparison.Ordinal)..html.IndexOf("</header>", html.IndexOf("<header class=\"k-page-header", StringComparison.Ordinal), StringComparison.Ordinal)]);
    }

    [Fact]
    public async Task A_ranking_month_says_whether_it_was_read()
    {
        await SeedAsync(Live(Six));
        var unread = await Html("/transfers/" + Month);
        Assert.Contains("data-transfer-text=\"not-loaded\"", unread);
        Assert.DoesNotContain("data-transfer-asof", unread);

        await SaveGroupAsync(Six, Month);
        var empty = await Html("/transfers/" + Month);
        Assert.Contains("data-transfer-text=\"nobody\"", empty);
        Assert.Contains("data-transfer-asof", empty);
    }

    [Theory]
    [InlineData("en", "Only 1 of 2 groups are loaded. Kingdoms in the other groups are not listed.")]
    [InlineData("ar", "لم يُحمَّل من المجموعتين سوى 1. ممالك المجموعة الأخرى غير مدرجة.")]
    public async Task A_ranking_with_unread_groups_says_how_many_are_loaded(string culture, string text)
    {
        await SeedAsync(Live(Six, Seven));
        await SaveGroupAsync(Six, Month, Player(11, 1505, Kid, 512));

        var all = await Html("/transfers/" + Month, culture);

        Assert.Contains("data-transfer-text=\"some-groups\"", all);
        Assert.Contains(text, all);
        Assert.Contains("data-transfer-incomplete", all); // the group that was read may still grow
        Assert.DoesNotContain("some-groups", await Html("/transfers/2026-11?group=6", culture));

        await SaveGroupAsync(Seven, Month);
        Assert.DoesNotContain("some-groups", await Html("/transfers/" + Month, culture));
    }

    [Theory]
    [InlineData("en", "Only 1 of 3 groups are loaded.", "Nobody moved.")]
    [InlineData("ar", "حُمِّلت 1 فقط من أصل 3 مجموعات.", "لم ينتقل أي لاعب.")]
    public async Task Nobody_moved_is_not_said_while_a_group_is_unread(string culture, string some, string nobody)
    {
        var eight = new TransferGroupRow(8, 1801, 1900, null);
        await SeedAsync(Live(Six, Seven, eight));
        await SaveGroupAsync(Six, Month);

        var all = await Html("/transfers/" + Month, culture);

        Assert.Contains(some, all);
        Assert.Contains("data-transfer-asof", all);
        Assert.DoesNotContain(nobody, all);
        Assert.DoesNotContain("data-transfer-text=\"nobody\"", all);
        Assert.Contains(nobody, await Html("/transfers/2026-11?group=6", culture));

        await SaveGroupAsync(Seven, Month);
        await SaveGroupAsync(eight, Month);
        Assert.Contains(nobody, await Html("/transfers/" + Month, culture));
    }

    [Fact]
    public async Task A_settled_ranking_with_unread_groups_does_not_say_it_may_grow()
    {
        await SeedAsync(Ended(Six, Seven));
        await _store.SaveGroupAsync(Older, Six, TransferRows.From([Player(11, 1505, Kid, 512)]), null, Now, default);
        await _e.SetAsync(TransferSettings.SettleDays.Key, "0");

        var html = await Html("/transfers/" + Older);

        Assert.Contains("some-groups", html);
        Assert.DoesNotContain("data-transfer-incomplete", html);
    }

    [Fact]
    public async Task The_section_shows_the_strongest_arrivals()
    {
        await SeedAsync(Live(Six));
        await SaveGroupAsync(Six, Month, Player(11, 1505, Kid, 100), Player(12, 1505, Kid, 900), Player(13, 1505, Kid, 500));
        await _e.SetAsync(TransferSettings.TopShown.Key, "2");

        var section = Section(await Html(KingdomPage));

        Assert.True(section.IndexOf("Mover 12", StringComparison.Ordinal) < section.IndexOf("Mover 13", StringComparison.Ordinal));
        Assert.Contains("Mover 13", section);
        Assert.DoesNotContain("Mover 11", section);
        Assert.Contains("Net power", section);
        Assert.Contains($"href=\"{TransfersPage}?month={Month}\"", section);

        await _e.SetAsync(TransferSettings.TopShown.Key, "0");
        var numbers = Section(await Html(KingdomPage));
        Assert.DoesNotContain("Mover", numbers);
        Assert.Contains("Net power", numbers);
    }

    private static readonly Dictionary<string, (string Marker, string En, string Ar)> States = new()
    {
        ["loading"] = ("data-problem=\"Pending\"", "Fetching the latest data…", "جارٍ جلب أحدث البيانات…"),
        ["nobody"] = ("data-transfer-text=\"nobody\"", "Nobody moved into or out of this kingdom.", "لم ينتقل أي لاعب إلى هذه المملكة أو منها."),
        ["not-recorded"] = ("data-transfer-text=\"not-recorded\"", "No transfer is recorded for this kingdom.", "لا يوجد انتقال مسجّل لهذه المملكة."),
        ["failed"] = ("data-transfer-text=\"failed\"", "The transfer could not be loaded. Try again later.", "تعذّر تحميل الانتقال. حاول مرة أخرى لاحقًا."),
        ["not-loaded"] = ("data-transfer-text=\"not-loaded\"", "This transfer is not loaded yet.", "لم تُحمَّل بيانات هذا الانتقال بعد."),
    };

    [Theory]
    [InlineData("loading", "en")]
    [InlineData("loading", "ar")]
    [InlineData("nobody", "en")]
    [InlineData("nobody", "ar")]
    [InlineData("not-recorded", "en")]
    [InlineData("not-recorded", "ar")]
    [InlineData("failed", "en")]
    [InlineData("failed", "ar")]
    [InlineData("not-loaded", "en")]
    [InlineData("not-loaded", "ar")]
    public async Task Each_state_has_its_own_text(string state, string culture)
    {
        await SeedAsync(Ended());
        var held = FeedTestSite.Gate();
        switch (state)
        {
            case "loading":
                _e.Fake.KingdomTransfers.Gate = held.Task;
                break;
            case "nobody":
                _e.Fake.KingdomTransfers.Returns(new KingdomTransfersDto { Ok = true, In = [], Out = [] });
                break;
            case "not-recorded":
                _e.Fake.KingdomTransfers.Returns(MightPulseStatus.NotFound);
                break;
            case "failed":
                _e.Fake.KingdomTransfers.Returns(MightPulseStatus.Unavailable);
                break;
            default:
                await _e.SetAsync(TransferSettings.PageLoad.Key, "false");
                break;
        }

        var page = state == "loading" ? await HtmlWhileLoading(TransfersPage, culture) : await Html(TransfersPage, culture);
        var section = Section(await Html(KingdomPage, culture));
        held.TrySetResult();

        // Could not be loaded is a warning; the others are empty states on the page and one line in the section.
        if (state == "failed")
        {
            foreach (var shown in new[] { page, section })
                Assert.Matches(@"data-transfer-text=""failed"">\s*<div class=""k-notice k-notice--warn""", shown);
        }
        else if (state != "loading")
        {
            Assert.Matches($@"data-transfer-text=""{state}"">\s*<div class=""k-empty"">", page);
            Assert.Contains($"class=\"k-empty__action\" href=\"/transfers/{Older}\"", page);
            Assert.DoesNotContain($"<a href=\"/transfers/{Older}\">", page); // one link to the ranking, not two
            Assert.Matches($@"<p class=""k-transfer-text"" data-transfer-text=""{state}"">", section);
            Assert.DoesNotContain("k-empty", section);
        }

        foreach (var (name, (marker, en, ar)) in States)
        {
            var text = culture == "en" ? en : ar;
            foreach (var shown in new[] { page, section })
            {
                Assert.True(shown.Contains(marker, StringComparison.Ordinal) == (name == state), $"{state}/{culture}: {marker}");
                Assert.True(shown.Contains(text, StringComparison.Ordinal) == (name == state), $"{state}/{culture}: {text}");
            }
        }

        Assert.DoesNotContain("MightPulse", page, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("MightPulse", section, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task An_old_copy_stays_under_the_notice_while_it_reloads_and_after_the_reload_fails()
    {
        await SeedAsync(Live());
        await Html(TransfersPage);
        _e.Clock.Advance(TimeSpan.FromHours(2));
        var held = FeedTestSite.Gate();
        _e.Fake.KingdomTransfers.Gate = held.Task;

        var loading = await HtmlWhileLoading(TransfersPage);

        Assert.Contains("data-problem=\"Pending\"", loading);
        Assert.Contains("name=\"retry-after\"", loading);
        Assert.Contains("Mover 11", loading);
        Assert.Contains("data-transfer-asof", loading);

        held.SetResult();
        Assert.True(await Eventually.UntilAsync(() => _e.Lane.PendingCount == 0));
        _e.Fake.KingdomTransfers.Gate = null;
        _e.Fake.KingdomTransfers.Returns(MightPulseStatus.Unavailable);
        _e.Clock.Advance(TimeSpan.FromHours(2));
        var failed = await Html(TransfersPage);

        Assert.Contains("Mover 11", failed);
        Assert.DoesNotContain("data-transfer-text", failed);
    }

    [Theory]
    [InlineData("en", "This list may be incomplete: moves are noticed up to 3 days after the transfer.")]
    [InlineData("ar", "قد لا تكون هذه القائمة مكتملة: يستمر رصد المنتقلين حتى 3 أيام بعد انتهاء الانتقال.")]
    public async Task A_list_that_is_not_final_says_it_may_be_incomplete(string culture, string text)
    {
        await SeedAsync(Live(), Ended());

        Assert.Contains(text, await Html(TransfersPage, culture));
        Assert.Contains(text, Section(await Html(KingdomPage, culture)));
        Assert.DoesNotContain(text, await Html(TransfersPage + "?month=" + Older, culture)); // read long after it settled
    }

    [Theory]
    [InlineData("en", 1, "Net power leaves out 1 player whose power is not known.", "Players whose power is not known are left out of net power.")]
    [InlineData("en", 3, "Net power leaves out 3 players whose power is not known.", "Players whose power is not known are left out of net power.")]
    [InlineData("ar", 2, "صافي القوة لا يشمل لاعبين اثنين قوتهما غير معروفة.", "صافي القوة لا يشمل اللاعبين الذين قوتهم غير معروفة.")]
    [InlineData("ar", 3, "صافي القوة لا يشمل 3 لاعبين قوتهم غير معروفة.", "صافي القوة لا يشمل اللاعبين الذين قوتهم غير معروفة.")]
    public async Task Players_without_a_known_power_are_said_to_be_left_out(string culture, int unknown, string kingdom, string ranking)
    {
        await SeedAsync(Live(Six));
        await SaveGroupAsync(Six, Month, [.. Enumerable.Range(1, unknown).Select(i => Player(i, 1505, Kid, null)), Player(20, Kid, 1600, 5)]);

        Assert.Contains(kingdom, await Html(TransfersPage, culture));
        Assert.Contains(kingdom, Section(await Html(KingdomPage, culture)));
        Assert.Contains(ranking, await Html("/transfers/" + Month, culture));
        Assert.Contains(ranking, await Html("/transfers/2026-11?group=6", culture));

        await SaveGroupAsync(Six, Month, Player(20, Kid, 1600, 5));
        foreach (var html in new[] { await Html(TransfersPage, culture), await Html("/transfers/" + Month, culture) })
            Assert.DoesNotContain("data-transfer-unknown-power", html);
    }

    [Theory]
    [InlineData("en", "Net power", "Came in", "Left", "As of ")]
    [InlineData("ar", "صافي القوة", "القادمون", "المغادرون", "بيانات بتاريخ ")]
    public async Task The_numbers_lead_with_net_power_and_name_the_lists(string culture, string net, string came, string left, string asOf)
    {
        await SeedAsync(Live(Six));
        await SaveGroupAsync(Six, Month, Player(11, 1505, Kid, 512));

        var page = await Html(TransfersPage, culture);

        var labels = Regex.Matches(page, "k-stat__label\">([^<]*)<").Select(m => m.Groups[1].Value).ToArray();
        Assert.Equal([net, came, left], labels);
        Assert.Contains("class=\"k-transfer-stats__net\"", page);
        Assert.Matches($@"data-transfer-asof>{asOf}<time data-local=""both""", page);
        Assert.Matches($@"<th[^>]*>{came}</th>\s*<th[^>]*>{left}</th>", await Html("/transfers/" + Month, culture));
    }

    [Fact]
    public async Task The_way_back_is_in_the_header_and_one_month_has_no_picker()
    {
        await SeedAsync(Live(Six));

        var html = await Html(TransfersPage);

        var start = html.IndexOf("<header class=\"k-page-header", StringComparison.Ordinal);
        var header = html[start..html.IndexOf("</header>", start, StringComparison.Ordinal)];
        Assert.Matches($@"<a[^>]*href=""{KingdomPage}""[^>]*>\s*Back to kingdom 1241\s*</a>", header);
        Assert.Single(Regex.Matches(header, $"href=\"{KingdomPage}\""));
        Assert.DoesNotContain("aria-label=\"Transfer month\"", html);

        await SeedAsync(Live(Six), Ended(Six));
        Assert.Contains("aria-label=\"Transfer month\"", await Html(TransfersPage));
    }

    [Fact]
    public async Task Nobody_moved_has_its_time_and_no_incomplete_note()
    {
        await SeedAsync(Live(Six));
        await SaveGroupAsync(Six, Month);

        var page = await Html(TransfersPage);
        var section = Section(await Html(KingdomPage));
        var ranking = await Html("/transfers/" + Month);

        foreach (var html in new[] { page, section, ranking })
        {
            Assert.Contains("data-transfer-text=\"nobody\"", html);
            Assert.Contains("data-transfer-asof", html);
            Assert.DoesNotContain("data-transfer-incomplete", html);
        }
    }

    [Theory]
    [InlineData("en", "This list may still grow until the transfer ends.")]
    [InlineData("ar", "قد تزيد هذه القائمة حتى انتهاء الانتقال.")]
    public async Task Without_settle_days_the_note_counts_no_days(string culture, string text)
    {
        await SeedAsync(Live(Six));
        await SaveGroupAsync(Six, Month, Player(11, 1505, Kid, 512));
        await _e.SetAsync(TransferSettings.SettleDays.Key, "0");

        Assert.Contains(text, await Html(TransfersPage, culture));
        Assert.Contains(text, Section(await Html(KingdomPage, culture)));
        Assert.Contains(text, await Html("/transfers/" + Month, culture));
    }

    [Fact]
    public async Task A_reload_over_an_empty_copy_shows_the_notice_beside_nobody_moved()
    {
        await SeedAsync(Live());
        _e.Fake.KingdomTransfers.Returns(new KingdomTransfersDto { Ok = true, In = [], Out = [] });
        await Html(TransfersPage);
        _e.Clock.Advance(TimeSpan.FromHours(2));
        var held = FeedTestSite.Gate();
        _e.Fake.KingdomTransfers.Gate = held.Task;

        var html = await HtmlWhileLoading(TransfersPage);
        held.SetResult();

        Assert.Contains("data-problem=\"Pending\"", html);
        Assert.Contains("data-transfer-text=\"nobody\"", html);
    }

    private static string[] PagerLinks(string html) => [.. Regex.Matches(html, "href=\"([^\"]*[?&]page=\\d+[^\"]*)\"").Select(m => m.Groups[1].Value)];

    [Fact]
    public async Task The_kingdom_lists_keep_month_and_list_across_pages()
    {
        await SeedAsync(Live(Six));
        await SaveGroupAsync(Six, Month, [.. Enumerable.Range(1, 7).Select(i => Player(i, Kid, 1600, i))]);
        await _e.SetSiteAsync(s => s with { ListPageSize = 5 });
        const string Query = "?month=2026-11&show=out";

        var links = PagerLinks(await Html(TransfersPage + Query));
        Assert.NotEmpty(links);
        Assert.All(links, link => Assert.StartsWith(TransfersPage + Query + "&page=", link));

        var (status, _, location) = await Get(TransfersPage + Query + "&page=9");
        Assert.Equal((HttpStatusCode.Found, TransfersPage + Query + "&page=2"), (status, location));
    }

    [Theory]
    [InlineData("?group=6")]
    [InlineData("")]
    public async Task The_ranking_keeps_its_group_across_pages(string query)
    {
        await SeedAsync(Live(Six));
        await SaveGroupAsync(Six, Month, [.. Enumerable.Range(1, 7).Select(i => Player(i, 1200 + i, Kid, i))]);
        await _e.SetSiteAsync(s => s with { ListPageSize = 5 });
        var url = "/transfers/" + Month + query;
        var joined = url + (query.Length == 0 ? "?" : "&") + "page=";

        var links = PagerLinks(await Html(url));
        Assert.NotEmpty(links);
        Assert.All(links, link => Assert.StartsWith(joined, link));

        var (status, _, location) = await Get(joined + "9");
        Assert.Equal((HttpStatusCode.Found, joined + "2"), (status, location));
    }

    [Fact]
    public async Task A_month_link_drops_the_group()
    {
        await SeedAsync(Live(Six), Ended(Six));

        var html = await Html("/transfers/" + Month + "?group=6");

        Assert.Contains("href=\"/transfers/" + Older + "\"", html);
        Assert.Contains("aria-label=\"Transfer month\"", html);
        Assert.DoesNotContain("k-tabs--wrap\" aria-label=\"Transfer month\"", html);
        Assert.DoesNotContain("aria-label=\"Transfer group\"", html); // one group: nothing to choose
        Assert.DoesNotContain("/transfers/" + Older + "?", html);
    }

    [Fact]
    public async Task A_kingdom_that_lost_power_shows_the_minus()
    {
        await SeedAsync(Live(Six));
        await SaveGroupAsync(Six, Month, Player(11, Kid, 1210, 30_000_000));

        Assert.Contains(">-30M<", Section(await Html(KingdomPage)));
        Assert.Matches(@"data-transfer-kid=""1241"">(?:\s*<td[^>]*>.*?</td>){4}\s*<td[^>]*><bdi dir=""ltr""><data[^>]*>-30M<", await Html("/transfers/" + Month));
    }

    [Fact]
    public async Task A_transfer_that_has_not_started_is_neither_offered_nor_opened()
    {
        await SeedAsync(Window(Future, Now.AddDays(30), Now.AddDays(35), Six), Live(Six));

        foreach (var url in new[] { TransfersPage, "/transfers/" + Month })
            Assert.DoesNotContain("month=" + Future, (await Html(url)).Replace("/transfers/" + Future, "month=" + Future));
        Assert.Equal(HttpStatusCode.NotFound, (await Get(TransfersPage + "?month=" + Future)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await Get("/transfers/" + Future)).Status);
    }

    [Theory]
    [InlineData("en", "No transfer has started yet.")]
    [InlineData("ar", "لم يبدأ أي انتقال بعد.")]
    public async Task Without_a_started_transfer_the_ranking_is_empty_and_there_is_no_section(string culture, string text)
    {
        await SeedAsync(Window(Future, Now.AddDays(30), Now.AddDays(35)));

        var ranking = await Html("/transfers", culture);
        Assert.Contains(text, ranking);
        Assert.Contains("class=\"k-empty__action\" href=\"/kingdoms\"", ranking);
        Assert.Equal("", Section(await Html(KingdomPage, culture)));
        Assert.Equal(HttpStatusCode.NotFound, (await Get(TransfersPage)).Status);
    }

    [Theory]
    [InlineData("2026-13")]
    [InlineData("x")]
    [InlineData("1999-01")]
    public async Task An_unknown_month_is_404(string month)
    {
        await SeedAsync(Live());

        Assert.Equal(HttpStatusCode.NotFound, (await Get(TransfersPage + "?month=" + month)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await Get("/transfers/" + month)).Status);
        Assert.Equal(0, _e.Fake.KingdomTransfers.Calls);
    }

    [Fact]
    public async Task A_removed_player_is_on_none_of_the_three()
    {
        await SeedAsync(Live(Six));
        await SaveGroupAsync(Six, Month, Player(11, 1505, Kid, 900), Player(12, 1505, Kid, 100));
        var removals = _e.Get<PlayerRemovals>();
        Assert.True(await removals.AcceptAsync((await removals.RequestAsync("1011", null, "please", null)).RequestId, null));
        // Put the row back, as a save that raced the removal would.
        await SaveGroupAsync(Six, Month, Player(11, 1505, Kid, 900), Player(12, 1505, Kid, 100));

        var page = await Html(TransfersPage);
        var section = Section(await Html(KingdomPage));
        var ranking = await Html("/transfers/" + Month);

        Assert.Contains("Mover 12", page);
        Assert.Contains("Mover 12", section);
        // The ranking prints no names: the removed player must not be counted either.
        Assert.Matches(@"data-transfer-kid=""1241"">(?:\s*<td[^>]*>.*?</td>){2}\s*<td[^>]*><bdi dir=""ltr""><data[^>]*value=""1""", ranking);
        foreach (var html in new[] { page, section, ranking })
        {
            Assert.DoesNotContain("Mover 11", html);
            Assert.DoesNotContain("1011", html);
        }
    }

    [Fact]
    public async Task Another_kingdom_follows_the_browse_rule()
    {
        await SeedAsync(Live());
        await _e.SetSiteAsync(s => s with { HomeKingdomId = 100 });
        await _e.Get<FeatureAccessStore>().SaveAsync("kingdom.browse-other", "signed-in");

        var html = await Html(TransfersPage);

        Assert.DoesNotContain("Mover 11", html);
        Assert.DoesNotContain("data-transfer-", html);
        Assert.Equal(0, _e.Fake.KingdomTransfers.Calls);
    }

    [Fact]
    public async Task A_bot_causes_no_call()
    {
        await SeedAsync(Live());

        Assert.Equal(HttpStatusCode.OK, (await Get(TransfersPage, userAgent: BotAgent)).Status);
        Assert.Equal(HttpStatusCode.OK, (await Get(KingdomPage, userAgent: BotAgent)).Status);

        Assert.Equal(0, _e.Fake.KingdomTransfers.Calls);
    }

    [Fact]
    public async Task The_kingdom_page_never_waits_for_the_section()
    {
        await SeedAsync(Live());
        var held = FeedTestSite.Gate();
        _e.Fake.KingdomTransfers.Gate = held.Task;

        var html = await Html(KingdomPage); // the clock stands still: a page that waited would never answer
        held.SetResult();

        Assert.Contains("data-problem=\"Pending\"", Section(html));
    }

    [Fact]
    public async Task A_broken_transfer_store_does_not_break_the_kingdom_page()
    {
        await SeedAsync(Live(Six));
        await _e.Get<Kingshot_Utils.Data.IMySqlDb>().ExecuteAsync("DROP TABLE transfer_moves");

        var html = await Html(KingdomPage);

        Assert.DoesNotContain("data-block=\"transfers\"", html);
        Assert.Contains("k-kingdom-hero", html);
    }
}
