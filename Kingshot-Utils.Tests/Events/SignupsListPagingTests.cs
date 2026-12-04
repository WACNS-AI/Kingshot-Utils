using System.Net;
using System.Text.RegularExpressions;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;

namespace Kingshot_Utils.Tests.Events;

public class SignupsListPagingTests
{
    private static async Task<string> GetAsync(EventsEnv env, string path)
    {
        var response = await new UserSession(env.Site).GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsStringAsync();
    }

    private static int Count(string html, string needle) => Regex.Matches(html, Regex.Escape(needle)).Count;

    private static string DetailsTag(string html) =>
        Regex.Match(html, "<details[^>]*data-past-fold[^>]*>", RegexOptions.Singleline).Value;

    private static async Task SetPageSizeAsync(EventsEnv env) =>
        await env.Configure(s => s with { ListPageSize = 5 });

    [Fact]
    public async Task Upcoming_list_is_paged()
    {
        using var env = new EventsEnv();
        await env.Home();
        await SetPageSizeAsync(env);
        for (var i = 0; i < 7; i++)
            await env.EventAsync(inHours: 24 + i * 12);

        var page1 = await GetAsync(env, "/sign-ups");
        var page2 = await GetAsync(env, "/sign-ups?page=2");

        Assert.Equal(5, Count(page1, "data-signup-event="));
        Assert.Contains("href=\"/sign-ups?page=2\"", page1);
        Assert.Equal(2, Count(page2, "data-signup-event="));
    }

    [Fact]
    public async Task Past_fold_is_closed_and_does_not_load_rows()
    {
        using var env = new EventsEnv();
        await env.Home();
        for (var i = 0; i < 3; i++)
            await env.EventAsync(inHours: -30 - i * 24);

        var html = await GetAsync(env, "/sign-ups");

        Assert.Contains("data-past-fold", html);
        Assert.Contains("data-past-load", html);
        Assert.DoesNotContain("data-past-row", html);
        Assert.NotEmpty(DetailsTag(html));
        Assert.DoesNotContain(" open", DetailsTag(html));
    }

    [Fact]
    public async Task Past_fold_opens_and_pages()
    {
        using var env = new EventsEnv();
        await env.Home();
        await SetPageSizeAsync(env);
        for (var i = 0; i < 7; i++)
            await env.EventAsync(inHours: -30 - i * 24);

        var open1 = await GetAsync(env, "/sign-ups?open=past");
        var open2 = await GetAsync(env, "/sign-ups?open=past&past=2");

        Assert.Contains(" open", DetailsTag(open1));
        Assert.Equal(5, Count(open1, "data-past-row="));
        Assert.Contains("href=\"/sign-ups?open=past&amp;past=2\"", open1);
        Assert.Equal(2, Count(open2, "data-past-row="));
    }

    [Fact]
    public async Task Past_row_links_the_lineup_only_when_published()
    {
        using var env = new EventsEnv();
        await env.Home();
        var ev = await env.EventAsync(inHours: -30);
        var lineupLink = $"/sign-ups/{ev.Code}/lineup";

        var before = await GetAsync(env, "/sign-ups?open=past");
        Assert.Contains($"data-past-row=\"{ev.Code}\"", before);
        Assert.DoesNotContain(lineupLink, before);

        await env.Get<LineupService>().SetPublishedAsync(ev, true);

        var after = await GetAsync(env, "/sign-ups?open=past");
        Assert.Contains(lineupLink, after);
    }

    [Fact]
    public async Task Next_links_and_notice_survive()
    {
        using var env = new EventsEnv();
        await env.Home();
        await env.EventAsync(inHours: 48);

        var html = await GetAsync(env, "/sign-ups");
        Assert.Contains("data-signup-next=\"swordland-showdown\"", html);

        var notice = await GetAsync(env, "/sign-ups?done=no-next");
        Assert.Contains("data-signups-notice=\"no-next\"", notice);
    }

    [Fact]
    public async Task Upcoming_rows_are_in_start_order_and_open_chip_is_win()
    {
        using var env = new EventsEnv();
        await env.Home();
        var later = await env.EventAsync(inHours: 48);
        var sooner = await env.EventAsync(inHours: 24);

        var html = await GetAsync(env, "/sign-ups");

        Assert.True(html.IndexOf($"data-signup-event=\"{sooner.Code}\"", StringComparison.Ordinal)
            < html.IndexOf($"data-signup-event=\"{later.Code}\"", StringComparison.Ordinal));
        Assert.Contains("kc-chip--win", html);
    }
}
