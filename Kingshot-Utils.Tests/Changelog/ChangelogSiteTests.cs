using System.Net;
using Kingshot_Utils.Data;
using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Features.Changelog;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Accounts;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Changelog;

/// <summary>The changelog page, its admin page, the publish step and the "new" dots, on a real site and database.</summary>
public class ChangelogSiteTests
{
    private const string Arabic = "c%3Dar%7Cuic%3Dar";

    private sealed class Announced
    {
        public List<long> Ids { get; } = [];
    }

    private sealed class Recorder(Announced seen) : IDomainEventHandler<ChangelogEntryPublished>
    {
        public Task HandleAsync(ChangelogEntryPublished e, CancellationToken ct)
        {
            lock (seen.Ids)
                seen.Ids.Add(e.Id);
            return Task.CompletedTask;
        }
    }

    private static SiteFactory Site(Announced? announced = null) =>
        TestSignInStartupFilter
            .UseTestSignIn(new SiteFactory())
            .ConfigureTestServices(s =>
            {
                if (announced is not null)
                {
                    s.AddSingleton(announced);
                    s.AddSingleton<IDomainEventHandler<ChangelogEntryPublished>, Recorder>();
                }
            });

    private static string Between(string html, string start, string end)
    {
        var from = html.IndexOf(start, StringComparison.Ordinal);
        Assert.True(from >= 0, $"'{start}' not found");
        var to = html.IndexOf(end, from + start.Length, StringComparison.Ordinal);
        return html[from..to];
    }

    private static async Task<long> AddEntryAsync(
        SiteFactory f,
        string title,
        DateTime publishedUtc,
        bool published = true,
        string? navItem = null,
        string kind = "new",
        string? ar = null,
        bool announced = true
    )
    {
        var store = f.Services.GetRequiredService<ChangelogStore>();
        var titles = new Dictionary<string, string> { ["en"] = title };
        if (ar is not null)
            titles["ar"] = ar;
        var id = await store.InsertAsync(
            new ChangelogEntry(0, publishedUtc, published, kind, navItem, null, titles, new Dictionary<string, string>(), null, null, DateTime.UtcNow, DateTime.UtcNow)
        );
        if (announced)
            await store.ClaimAnnouncedAsync(id, DateTime.UtcNow);
        f.Services.GetRequiredService<ChangelogWindow>().Invalidate();
        return id;
    }

    // ------------------------------------------------------------------ the page --

    [Fact]
    public async Task The_seeded_entry_is_on_the_page_and_the_page_asks_to_be_indexed()
    {
        using var f = Site();
        var s = new UserSession(f);

        var res = await s.GetAsync("/changelog");
        var html = await res.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("A new menu and one search", html);
        Assert.Contains("<meta name=\"robots\" content=\"index\"", html);
        Assert.Contains("data-kind-badge=\"new\"", html);
    }

    [Fact]
    public async Task An_entry_with_only_English_shows_English_to_an_Arabic_visitor()
    {
        using var f = Site();
        await AddEntryAsync(f, "English only entry", DateTime.UtcNow.AddMinutes(-5));
        var s = new UserSession(f);
        s.SetCookie(".AspNetCore.Culture", Arabic);

        var html = await (await s.GetAsync("/changelog")).Content.ReadAsStringAsync();

        Assert.Contains("English only entry", html);
        Assert.Contains("قائمة جديدة وبحث واحد", html); // the seeded entry has Arabic text
    }

    [Fact]
    public async Task A_scheduled_entry_is_hidden_until_its_time_and_a_draft_never_shows()
    {
        using var f = Site();
        await AddEntryAsync(f, "Scheduled for later", DateTime.UtcNow.AddHours(2));
        await AddEntryAsync(f, "Still a draft", DateTime.UtcNow.AddMinutes(-5), published: false);
        await AddEntryAsync(f, "Visible now", DateTime.UtcNow.AddMinutes(-5));
        var s = new UserSession(f);

        var html = await (await s.GetAsync("/changelog")).Content.ReadAsStringAsync();

        Assert.Contains("Visible now", html);
        Assert.DoesNotContain("Scheduled for later", html);
        Assert.DoesNotContain("Still a draft", html);
    }

    [Fact]
    public async Task The_kind_filter_narrows_the_list_and_an_unknown_kind_shows_everything()
    {
        using var f = Site();
        await AddEntryAsync(f, "A fix entry", DateTime.UtcNow.AddMinutes(-5), kind: "fixed");
        var s = new UserSession(f);

        var fixedOnly = await (await s.GetAsync("/changelog?kind=fixed")).Content.ReadAsStringAsync();
        var unknown = await (await s.GetAsync("/changelog?kind=nonsense")).Content.ReadAsStringAsync();

        Assert.Contains("A fix entry", fixedOnly);
        Assert.DoesNotContain("A new menu and one search", fixedOnly);
        Assert.Contains("A fix entry", unknown);
        Assert.Contains("A new menu and one search", unknown);
    }

    [Fact]
    public async Task Keyset_paging_follows_the_page_size_setting()
    {
        using var f = Site();
        await f.Services.GetRequiredService<ISettings>().SetAsync("changelog.page_size", "5", "test");
        for (var i = 1; i <= 7; i++)
            await AddEntryAsync(f, $"Entry number {i}", DateTime.UtcNow.AddMinutes(-i));
        var s = new UserSession(f);

        var first = await (await s.GetAsync("/changelog")).Content.ReadAsStringAsync();
        Assert.Contains("data-pager-older", first);
        Assert.Contains("Entry number 1", first);
        Assert.DoesNotContain("Entry number 7", first);
    }

    [Fact]
    public async Task Turning_the_changelog_off_removes_the_page_the_links_and_the_dots()
    {
        using var f = Site();
        await f.Services.GetRequiredService<ISettings>().SetAsync("changelog.enabled", "false", "test");
        var s = new UserSession(f);

        Assert.Equal(HttpStatusCode.NotFound, (await s.GetAsync("/changelog")).StatusCode);
        var home = await (await s.GetAsync("/")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("data-nav=\"me.changelog\"", home);
        Assert.DoesNotContain("data-footer-changelog", home);
        Assert.DoesNotContain("class=\"k-dot", home);
    }

    [Fact]
    public async Task The_whats_new_link_is_in_the_Me_menu_and_the_footer()
    {
        using var f = Site();
        var s = new UserSession(f);

        var html = await (await s.GetAsync("/appearance")).Content.ReadAsStringAsync();

        Assert.Contains("data-nav=\"me.changelog\"", html);
        Assert.Contains("data-footer-changelog", html);
    }

    // ------------------------------------------------------------------ announcing --

    [Fact]
    public async Task A_due_entry_is_announced_once_however_often_the_job_runs()
    {
        var announced = new Announced();
        using var f = Site(announced);
        var id = await AddEntryAsync(f, "Due soon", DateTime.UtcNow.AddMinutes(-1), announced: false);
        var svc = f.Services.GetRequiredService<ChangelogService>();

        var first = await svc.AnnounceDueAsync(CancellationToken.None);
        var second = await svc.AnnounceDueAsync(CancellationToken.None);

        Assert.Equal(1, first);
        Assert.Equal(0, second);
        Assert.Equal([id], announced.Ids);
    }

    [Fact]
    public async Task A_scheduled_entry_is_not_announced_before_its_time()
    {
        var announced = new Announced();
        using var f = Site(announced);
        await AddEntryAsync(f, "Next week", DateTime.UtcNow.AddDays(7), announced: false);

        Assert.Equal(0, await f.Services.GetRequiredService<ChangelogService>().AnnounceDueAsync(CancellationToken.None));
        Assert.Empty(announced.Ids);
    }

    [Fact]
    public async Task Two_claims_on_one_entry_let_only_one_raise_the_event()
    {
        using var f = Site();
        var id = await AddEntryAsync(f, "Claimed", DateTime.UtcNow.AddMinutes(-1), announced: false);
        var store = f.Services.GetRequiredService<ChangelogStore>();

        var results = await Task.WhenAll(store.ClaimAnnouncedAsync(id, DateTime.UtcNow), store.ClaimAnnouncedAsync(id, DateTime.UtcNow));

        Assert.Single(results, r => r);
    }

    // ------------------------------------------------------------------ admin --

    private static Dictionary<string, string> Fields(string title, string action = "publish", string body = "", string link = "")
    {
        var fields = new Dictionary<string, string>
        {
            ["Kind"] = "improved",
            ["PublishNow"] = "true",
            ["NavItem"] = "scout.search",
            ["LinkHref"] = link,
            ["Title[en]"] = title,
            ["Body[en]"] = body,
            ["Action"] = action,
        };
        return fields;
    }

    [Fact]
    public async Task The_owner_publishes_an_entry_that_shows_encoded_and_warns_about_a_language_without_text()
    {
        var announced = new Announced();
        using var f = Site(announced);
        var admin = await AdminSession.SignedInAsync(f);

        var res = await admin.PostFormAsync("/admin/changelog/new", "/admin/changelog/new", Fields("Hello world", body: "<script>alert(1)</script>\n\n- a bullet", link: "/intel"));

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        var location = res.Headers.Location!.OriginalString;
        Assert.StartsWith("/admin/changelog?done=published&warn=", location);
        Assert.Single(announced.Ids); // saving with a past date announces at once

        var list = await (await admin.GetAsync(location)).Content.ReadAsStringAsync();
        Assert.Contains("data-changelog-warning", list);
        Assert.Contains("Hello world", list);

        var page = await (await admin.GetAsync("/changelog")).Content.ReadAsStringAsync();
        Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt;", page);
        Assert.DoesNotContain("<script>alert(1)", page);
        Assert.Contains("<li>a bullet</li>", page);
        Assert.Contains("href=\"/intel\"", page);
    }

    [Theory]
    [InlineData("//evil.example")]
    [InlineData("javascript:alert(1)")]
    [InlineData("https://evil.example/x")]
    public async Task A_link_that_leaves_the_site_is_refused_and_nothing_is_saved(string link)
    {
        using var f = Site();
        var admin = await AdminSession.SignedInAsync(f);

        var res = await admin.PostFormAsync("/admin/changelog/new", "/admin/changelog/new", Fields("Bad link", link: link));

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Contains("data-admin-errors=\"Link\"", await res.Content.ReadAsStringAsync());
        Assert.DoesNotContain("Bad link", await (await new UserSession(f).GetAsync("/changelog")).Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_draft_and_a_scheduled_entry_are_saved_but_not_public_and_filter_in_the_list()
    {
        var announced = new Announced();
        using var f = Site(announced);
        var admin = await AdminSession.SignedInAsync(f);
        var future = DateTime.UtcNow.AddDays(3).ToString("yyyy-MM-dd'T'HH:mm", System.Globalization.CultureInfo.InvariantCulture);

        var draft = Fields("A draft entry", action: "draft");
        var scheduled = Fields("A scheduled entry");
        scheduled.Remove("PublishNow");
        scheduled["PublishAt"] = future;
        await admin.PostFormAsync("/admin/changelog/new", "/admin/changelog/new", draft);
        await admin.PostFormAsync("/admin/changelog/new", "/admin/changelog/new", scheduled);

        var publicPage = await (await admin.GetAsync("/changelog")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("A draft entry", publicPage);
        Assert.DoesNotContain("A scheduled entry", publicPage);
        Assert.Empty(announced.Ids);

        var drafts = await (await admin.GetAsync("/admin/changelog?status=draft")).Content.ReadAsStringAsync();
        Assert.Contains("A draft entry", drafts);
        Assert.DoesNotContain("A scheduled entry", drafts);
        var upcoming = await (await admin.GetAsync("/admin/changelog?status=scheduled")).Content.ReadAsStringAsync();
        Assert.Contains("A scheduled entry", upcoming);
        Assert.Contains("data-status=\"scheduled\"", upcoming);
    }

    [Fact]
    public async Task A_title_is_needed_in_at_least_one_language_and_a_kind_must_be_allowed()
    {
        using var f = Site();
        var admin = await AdminSession.SignedInAsync(f);
        var fields = Fields("");
        fields["Kind"] = "bogus";

        var res = await admin.PostFormAsync("/admin/changelog/new", "/admin/changelog/new", fields);

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        var html = await res.Content.ReadAsStringAsync();
        Assert.Contains("Kind", Between(html, "data-admin-errors=\"", "\""));
        Assert.Contains("Title", Between(html, "data-admin-errors=\"", "\""));
    }

    [Fact]
    public async Task The_owner_deletes_an_entry_and_the_page_no_longer_shows_it()
    {
        using var f = Site();
        var id = await AddEntryAsync(f, "Going away", DateTime.UtcNow.AddMinutes(-5));
        var admin = await AdminSession.SignedInAsync(f);

        var res = await admin.PostFormAsync("/admin/changelog", $"/admin/changelog/{id}/remove", []);

        Assert.Equal("/admin/changelog?done=removed", res.Headers.Location!.OriginalString);
        Assert.DoesNotContain("Going away", await (await admin.GetAsync("/changelog")).Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Only_staff_open_the_admin_page_and_visitors_cannot_post()
    {
        using var f = Site();
        var anonymous = new UserSession(f);

        Assert.NotEqual(HttpStatusCode.OK, (await anonymous.GetAsync("/admin/changelog")).StatusCode);
        Assert.NotEqual(HttpStatusCode.OK, (await anonymous.PostAsync("/admin/changelog/new", Fields("Sneaky"))).StatusCode);
        Assert.DoesNotContain("Sneaky", await (await anonymous.GetAsync("/changelog")).Content.ReadAsStringAsync());
    }

    // ------------------------------------------------------------------ dots --

    private static string ScoutTab(string html) => Between(html, "data-tab=\"scout\"", "</button>");

    [Fact]
    public async Task A_new_visitor_sees_the_dot_on_the_scout_tab_and_the_link_then_it_goes_after_the_page_is_visited()
    {
        using var f = Site();
        var s = new UserSession(f);

        var first = await (await s.GetAsync("/")).Content.ReadAsStringAsync();
        Assert.Contains("k-dot", ScoutTab(first));
        Assert.Contains("data-footer-changelog", first);
        Assert.Contains("k-dot", Between(first, "data-footer-changelog", "</a>"));
        Assert.False(s.HasCookie(SeenCookie.Name), "a page that is not the dotted item writes nothing");

        // The page of the dotted item still draws the dot on this response, and sets the cookie.
        var visit = await (await s.GetAsync("/intel")).Content.ReadAsStringAsync();
        Assert.Contains("k-dot", ScoutTab(visit));
        Assert.True(s.HasCookie(SeenCookie.Name));

        var after = await (await s.GetAsync("/")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("k-dot", ScoutTab(after));
        Assert.Contains("k-dot", Between(after, "data-footer-changelog", "</a>")); // the link has its own mark

        await s.GetAsync("/changelog");
        var done = await (await s.GetAsync("/")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("class=\"k-dot", done);
    }

    [Fact]
    public async Task A_page_without_a_dot_writes_nothing_and_a_prefetch_never_clears()
    {
        using var f = Site();
        var s = new UserSession(f);
        using var prefetch = new HttpRequestMessage(HttpMethod.Get, "/intel");
        prefetch.Headers.TryAddWithoutValidation("Sec-Purpose", "prefetch");
        using var fetched = new HttpRequestMessage(HttpMethod.Get, "/intel");
        fetched.Headers.TryAddWithoutValidation("X-Requested-With", "fetch");

        using var a = await s.Client.SendAsync(prefetch);
        using var b = await s.Client.SendAsync(fetched);

        // No seen-dots cookie (the page's own forms may still set the antiforgery cookie: /intel has POST forms since S3-c).
        static bool WritesSeen(HttpResponseMessage r) => r.Headers.TryGetValues("Set-Cookie", out var v) && v.Any(c => c.StartsWith(SeenCookie.Name + "=", StringComparison.Ordinal));
        Assert.False(WritesSeen(a));
        Assert.False(WritesSeen(b));
        Assert.Contains("k-dot", ScoutTab(await (await s.GetAsync("/")).Content.ReadAsStringAsync()));
    }

    [Fact]
    public async Task A_signed_in_member_gets_the_same_result_from_the_database()
    {
        using var f = Site();
        var member = await UserSession.SignedInAsync(f, SignInFlowTests.Id("Google", "dots-user", name: "Dots User"));
        var db = f.Services.GetRequiredService<IMySqlDb>();

        Assert.Contains("k-dot", ScoutTab(await (await member.GetAsync("/")).Content.ReadAsStringAsync()));
        Assert.Equal(0, await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM user_nav_seen WHERE user_id = @id", new { id = member.UserId }));

        await member.GetAsync("/intel");
        Assert.Equal(1, await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM user_nav_seen WHERE user_id = @id AND nav_key = 'scout.search'", new { id = member.UserId }));
        Assert.False(member.HasCookie(SeenCookie.Name));

        Assert.DoesNotContain("k-dot", ScoutTab(await (await member.GetAsync("/")).Content.ReadAsStringAsync()));
        await member.GetAsync("/");
        Assert.Equal(1, await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM user_nav_seen WHERE user_id = @id", new { id = member.UserId }));
    }

    [Fact]
    public async Task Deleting_the_account_removes_the_seen_rows()
    {
        using var f = Site();
        var member = await UserSession.SignedInAsync(f, SignInFlowTests.Id("Google", "dots-gone", name: "Gone User"));
        await member.GetAsync("/intel");
        var db = f.Services.GetRequiredService<IMySqlDb>();
        Assert.Equal(1, await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM user_nav_seen WHERE user_id = @id", new { id = member.UserId }));

        await db.ExecuteAsync("DELETE FROM users WHERE id = @id", new { id = member.UserId });

        Assert.Equal(0, await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM user_nav_seen WHERE user_id = @id", new { id = member.UserId }));
    }

    [Fact]
    public async Task A_visitor_who_blocks_cookies_still_gets_pages_and_the_dot_stays()
    {
        using var f = Site();
        var client = f.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = false });

        for (var i = 0; i < 2; i++)
        {
            var res = await client.GetAsync("/intel"); // no cookie jar: every request is a first visit
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
            Assert.Contains("k-dot", ScoutTab(await res.Content.ReadAsStringAsync()));
        }
    }

    [Fact]
    public async Task A_broken_cookie_is_ignored()
    {
        using var f = Site();
        var s = new UserSession(f);
        s.SetCookie(SeenCookie.Name, "%%%;;::garbage:::");

        var res = await s.GetAsync("/");

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("k-dot", ScoutTab(await res.Content.ReadAsStringAsync()));
    }

    [Fact]
    public async Task An_entry_older_than_dot_days_gives_no_dot_and_zero_turns_dots_off()
    {
        using var f = Site();
        var settings = f.Services.GetRequiredService<ISettings>();
        var s = new UserSession(f);
        await f.Services.GetRequiredService<IMySqlDb>().ExecuteAsync("UPDATE changelog_entries SET published_utc = @old", new { old = DateTime.UtcNow.AddDays(-20) });
        f.Services.GetRequiredService<ChangelogWindow>().Invalidate();

        Assert.DoesNotContain("class=\"k-dot", await (await s.GetAsync("/")).Content.ReadAsStringAsync());

        await settings.SetAsync("changelog.dot_days", "30", "test");
        Assert.Contains("class=\"k-dot", await (await s.GetAsync("/")).Content.ReadAsStringAsync());

        await settings.SetAsync("changelog.dot_days", "0", "test");
        Assert.DoesNotContain("class=\"k-dot", await (await s.GetAsync("/")).Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_changelog_failure_costs_only_the_dots()
    {
        using var f = Site();
        var s = new UserSession(f);
        await f.Services.GetRequiredService<IMySqlDb>().ExecuteAsync("RENAME TABLE changelog_entries TO changelog_entries_gone");
        f.Services.GetRequiredService<ChangelogWindow>().Invalidate();
        try
        {
            var res = await s.GetAsync("/");
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
            Assert.DoesNotContain("class=\"k-dot", await res.Content.ReadAsStringAsync());
        }
        finally
        {
            await f.Services.GetRequiredService<IMySqlDb>().ExecuteAsync("RENAME TABLE changelog_entries_gone TO changelog_entries");
        }
    }

    [Fact]
    public async Task An_entry_naming_another_item_dots_that_tab_not_scout()
    {
        using var f = Site();
        await f.Services.GetRequiredService<IMySqlDb>().ExecuteAsync("DELETE FROM changelog_entries");
        await AddEntryAsync(f, "Pairings news", DateTime.UtcNow.AddMinutes(-5), navItem: "kvk.pairings");
        var s = new UserSession(f);

        var html = await (await s.GetAsync("/")).Content.ReadAsStringAsync();

        Assert.DoesNotContain("k-dot", ScoutTab(html));
        Assert.Contains("k-dot", Between(html, "data-tab=\"kvk\"", "</a>"));
    }
}
