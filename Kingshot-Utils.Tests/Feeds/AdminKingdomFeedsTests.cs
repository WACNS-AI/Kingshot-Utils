using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Kingshot_Utils.Data;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.Transfers;
using Kingshot_Utils.Jobs;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Feeds;

/// <summary>Admin &gt; Data sources &gt; Kingdom feeds (kingdom feeds spec §3, §8; needs MySQL).</summary>
public sealed class AdminKingdomFeedsTests : IDisposable
{
    private const string Page = "/admin/kingdom-feeds";
    private const string Test = "/admin/kingdom-feeds/transfers/test";
    private static readonly DateTime Now = FeedTestSite.T0.UtcDateTime;

    private readonly FeedTestSite _e = new();

    public AdminKingdomFeedsTests() => TestSignInStartupFilter.UseTestSignIn(_e.Site.WithConfig("Jobs:Enabled", "false"));

    public void Dispose() => _e.Dispose();

    private Task<AdminSession> OwnerAsync() => AdminSession.SignedInAsync(_e.Site);

    private static async Task<string> Html(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    }

    private static string Fact(string html, string key)
    {
        var m = Regex.Match(html, $"data-feed-fact=\"{Regex.Escape(key)}\"[^>]*><bdi>(.*?)</bdi></dd>", RegexOptions.Singleline);
        Assert.True(m.Success, key);
        return m.Groups[1].Value.Trim();
    }

    /// <summary>The markup of one step of a test read.</summary>
    private static string Step(string html, string call)
    {
        var start = html.IndexOf($"data-probe-step=\"{call}\"", StringComparison.Ordinal);
        Assert.True(start >= 0, call);
        return html[start..html.IndexOf("data-probe-end", start, StringComparison.Ordinal)];
    }

    private Task<long> CountAsync(string sql) => _e.Get<IMySqlDb>().ExecuteScalarAsync<long>(sql);

    private static Dictionary<string, JsonElement> Extra(params string[] names) =>
        names.ToDictionary(n => n, _ => JsonDocument.Parse("1").RootElement);

    private static double Unix(int days) => FeedTestSite.T0.AddDays(days).ToUnixTimeSeconds();

    private void Answers()
    {
        _e.Fake.TransferIndex.Returns(new TransferIndexDto
        {
            Ok = true,
            Extra = Extra("<script>x</script>"),
            Transfers =
            [
                new()
                {
                    Month = "2026-09",
                    StartsAt = Unix(-60),
                    EndsAt = Unix(-56),
                    Groups = [new() { Group = 6, FirstKingdom = 1200, LastKingdom = 1300 }],
                },
                new() { Month = "2026-07", EndsAt = Unix(-120) },
                new() { Month = "2026-05", EndsAt = Unix(-180), Groups = [] },
                new()
                {
                    Month = "2026-03",
                    EndsAt = Unix(-240),
                    Groups = [new() { Group = 1, FirstKingdom = 1, LastKingdom = 100 }, new() { Group = 2, FirstKingdom = 101, LastKingdom = 200 }],
                },
            ],
        });
        _e.Fake.TransferGroup.Returns(new TransferGroupDto
        {
            Ok = true,
            Transfers =
            [
                new() { Uid = 11, GovernorId = 1011, NickName = "Private Mover", FromKingdom = 1241, ToKingdom = 1250, Extra = Extra("new_field") },
            ],
        });
    }

    private static UsageDto Used(int used) =>
        new() { Daily = new() { Used = used, Limit = 20_000 }, Minute = new() { Used = 0, Limit = 100 } };

    private void UsageReads(params int[] used)
    {
        foreach (var u in used)
            _e.Fake.Usage.Enqueue(new(MightPulseStatus.Ok, Used(u)));
    }

    [Fact]
    public async Task The_page_shows_the_feed_its_settings_and_its_state()
    {
        var owner = await OwnerAsync();

        var html = await Html(await owner.GetAsync(Page));

        Assert.Contains("data-feed=\"transfers\"", html);
        Assert.Contains("data-settings-group=\"transfers\"", html);
        Assert.Equal("Off", Fact(html, "Admin.Feeds.Fact.State"));
        Assert.Equal("Never", Fact(html, "Admin.Feeds.Fact.LastRead"));
        Assert.Equal("Not while the feed is off", Fact(html, "Admin.Feeds.Fact.NextRead"));
        Assert.Equal("No error", Fact(html, "Admin.Feeds.Fact.LastError"));
        Assert.Equal("0", Fact(html, "Admin.Feeds.Transfers.Months"));
        Assert.Equal("0", Fact(html, "Admin.Feeds.Transfers.Groups"));
        Assert.Equal("0", Fact(html, "Admin.Feeds.Transfers.Moves"));
        Assert.Equal("0", Fact(html, "Admin.Feeds.Fact.JobToday"));
        Assert.Equal("0 of at most 100", Fact(html, "Admin.Feeds.Fact.PageToday"));
        // Opening the page asks the source nothing.
        Assert.Equal(0, _e.Fake.TotalCalls);

        await _e.TransfersOnAsync();
        Assert.Equal("At the next check", Fact(await Html(await owner.GetAsync(Page)), "Admin.Feeds.Fact.NextRead"));
        var store = _e.Get<TransferStore>();
        var group = new TransferGroupRow(6, 1200, 1300, null);
        await store.SaveIndexAsync([new("2026-09", "x", Now.AddDays(-60), Now.AddDays(-56), false, [group])], Now, default);
        await store.SaveGroupAsync("2026-09", group, [new(11, 1011, "n", null, 5, 30, 1241, 1250, null)], null, Now, default);
        var status = _e.Get<JobStatus>();
        await status.FailedAsync(JobNames.Transfers, "2026-09 group 6: timeout", FeedTestSite.T0.AddMinutes(1), default);
        var log = _e.Get<ApiCallLog>();
        log.Record(new ApiCall(Now, ApiCallSource.Transfers, "transfers", "Ok", null, 1, null, null));
        log.Record(new ApiCall(Now, ApiCallSource.TransfersPage, "kingdomtransfers:1:2026-09", "Ok", null, 1, null, null));
        log.Record(new ApiCall(Now, ApiCallSource.TransfersPage, "kingdomtransfers:2:2026-09", "Ok", null, 1, null, null));

        html = await Html(await owner.GetAsync(Page));

        Assert.Equal("On", Fact(html, "Admin.Feeds.Fact.State"));
        Assert.Equal("2026-11-12 10:00 UTC", Fact(html, "Admin.Feeds.Fact.LastRead"));
        // The stored group is final, so the list of transfers, 6 hours on, is what comes next.
        Assert.Equal("2026-11-12 16:00 UTC", Fact(html, "Admin.Feeds.Fact.NextRead"));
        Assert.Equal("2026-11-12 10:00 UTC: 2026-09 group 6: timeout", Fact(html, "Admin.Feeds.Fact.LastError"));
        Assert.Equal("1", Fact(html, "Admin.Feeds.Transfers.Months"));
        Assert.Equal("1", Fact(html, "Admin.Feeds.Transfers.Groups"));
        Assert.Equal("1", Fact(html, "Admin.Feeds.Transfers.Moves"));
        Assert.Equal("1", Fact(html, "Admin.Feeds.Fact.JobToday"));
        Assert.Equal("2 of at most 100", Fact(html, "Admin.Feeds.Fact.PageToday"));
        Assert.Equal(0, _e.Fake.TotalCalls);
    }

    [Fact]
    public async Task Staff_see_it_and_only_the_owner_gets_the_test_button()
    {
        var owner = await OwnerAsync();
        var identity = new ExternalIdentity("Google", "mgr-feeds", "Manager Mona", null, false, null);
        var accounts = _e.Get<AccountService>();
        var created = (SignInOutcome.Created)await accounts.SignInExternalAsync(identity);
        await accounts.SetManagerAsync(created.User.Id, true);
        var manager = await UserSession.SignedInAsync(_e.Site, identity);

        Assert.Contains($"action=\"{Test}#transfers\"", await Html(await owner.GetAsync(Page)));

        foreach (var canChange in new[] { false, true })
        {
            await _e.Get<Kingshot_Utils.Admin.ManagerAccess>().SetSwitchesAsync(true, canChange);
            var html = await Html(await manager.GetAsync(Page));
            Assert.Contains("data-feed=\"transfers\"", html);
            Assert.DoesNotContain(Test, html);

            var refused = await manager.PostFormAsync("/", Test);
            Assert.NotEqual(HttpStatusCode.OK, refused.StatusCode);
        }

        Assert.Equal(0, _e.Fake.TotalCalls);
        Assert.Equal(0, await CountAsync("SELECT COUNT(*) FROM audit_log WHERE action = 'admin.kingdom-feeds.test'"));
    }

    [Fact]
    public async Task The_post_needs_the_owner_and_the_token()
    {
        var owner = await OwnerAsync();

        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PostWithoutTokenAsync(Test)).StatusCode);
        Assert.NotEqual(HttpStatusCode.OK, (await new AdminSession(_e.Site).PostWithoutTokenAsync(Test)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.PostFormAsync(Page, "/admin/kingdom-feeds/nope/test", [])).StatusCode);
        Assert.Equal(0, _e.Fake.TotalCalls);
    }

    [Fact]
    public async Task The_test_forms_own_token_is_accepted()
    {
        var owner = await OwnerAsync();
        Answers();
        var page = await Html(await owner.GetAsync(Page));

        // Only the test form's markup: the settings form on the same page has a token of its own.
        var form = Regex.Match(page, $"<form[^>]*action=\"{Test}#transfers\".*?</form>", RegexOptions.Singleline).Value;
        var token = Regex.Match(form, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"");
        Assert.True(token.Success, form);

        var response = await owner.PostWithoutTokenAsync(Test, new() { ["__RequestVerificationToken"] = token.Groups[1].Value });

        Assert.Contains("data-probe-step=\"transfers\"", await Html(response));
    }

    [Fact]
    public async Task An_answer_the_job_would_refuse_is_shown_as_unusable()
    {
        var owner = await OwnerAsync();
        Answers();
        _e.Fake.TransferGroup.Returns(new TransferGroupDto { Ok = true, Count = 3 });

        var html = await Html(await owner.PostFormAsync(Page, Test, []));

        var group = Step(html, "transfergroup:2026-09:6");
        Assert.Matches("k-notice--error\" role=\"alert\"", group);
        Assert.Contains("No usable answer: \u2066no_moves_list\u2069", group);
        Assert.DoesNotContain("The answer was understood.", group);
        Assert.Contains("Fields not sent", group);
        Assert.Contains("Billed: not known", group);
        Assert.Contains("Test read done: 1 of 2 answers were usable.", html);
    }

    [Fact]
    public async Task The_test_read_works_while_off_and_saves_nothing()
    {
        var owner = await OwnerAsync();
        Answers();

        var html = await Html(await owner.PostFormAsync(Page, Test, []));

        Assert.Equal(1, _e.Fake.TransferIndex.Calls);
        Assert.Equal(1, _e.Fake.TransferGroup.Calls);
        Assert.Contains("data-probe-status=\"Ok\"", Step(html, "transfers"));
        var list = Step(html, "transfers");
        Assert.Contains(">2026-09: 1 group<", list);
        Assert.Contains(">2026-03: 2 groups<", list);
        Assert.Contains(">2026-07: no groups field sent<", list);
        Assert.Contains(">2026-05: empty list of groups<", list);
        Assert.DoesNotContain("Month:", list);
        Assert.Contains("<h3 class=\"k-adm-row-title\">Test read result</h3>", html);
        Assert.Contains("<div class=\"k-ad-step\" data-probe-step=\"transfers\"", html);
        Assert.DoesNotMatch(@"<(td|th|dd|dt)\b[^>]*\sdir=", html[html.IndexOf("data-feed=\"transfers\"", StringComparison.Ordinal)..html.IndexOf("</dl>", StringComparison.Ordinal)]);
        Assert.Matches("role=\"status\"[^>]*>\\s*Test read done: 2 of 2 answers were usable\\.", html);
        Assert.Contains("data-probe-status=\"Ok\"", Step(html, "transfergroup:2026-09:6"));
        Assert.DoesNotContain("Private Mover", html);
        Assert.Equal("Off", Fact(html, "Admin.Feeds.Fact.State"));
        foreach (var table in new[] { "transfer_windows", "transfer_groups", "transfer_moves", "transfer_loads" })
            Assert.Equal(0, await CountAsync($"SELECT COUNT(*) FROM {table}"));

        // One audit entry, saying who and which feed.
        Assert.Equal(
            1,
            await CountAsync(
                "SELECT COUNT(*) FROM audit_log WHERE action = 'admin.kingdom-feeds.test' AND target = 'feed=transfers' AND actor_name IS NOT NULL"
            )
        );
        await _e.Get<ApiCallLog>().FlushAsync();
        Assert.Equal(2, await CountAsync("SELECT COUNT(*) FROM api_calls WHERE source = 'admin'"));
    }

    [Fact]
    public async Task It_names_unknown_and_missing_fields()
    {
        var owner = await OwnerAsync();
        Answers();

        var response = await owner.PostFormAsync(Page, Test, []);
        var raw = await response.Content.ReadAsStringAsync();
        var html = await Html(response);

        Assert.DoesNotContain("<script>x</script>", raw);
        Assert.Contains("<script>x</script>", Step(html, "transfers"));
        var group = Step(html, "transfergroup:2026-09:6");
        Assert.Contains("transfers[].new_field", group);
        Assert.Contains("transfers[].avatar_url", group);
        Assert.Contains("Fields not sent", group);
    }

    [Fact]
    public async Task It_shows_what_was_billed()
    {
        var owner = await OwnerAsync();
        Answers();
        UsageReads(100, 101, 101, 104);

        var html = await Html(await owner.PostFormAsync(Page, Test, []));

        Assert.Contains("Billed: about 1", Step(html, "transfers"));
        Assert.Contains("Billed: about 3", Step(html, "transfergroup:2026-09:6"));

        // The usage endpoint no longer answers.
        html = await Html(await owner.PostFormAsync(Page, Test, []));
        Assert.Contains("Billed: not known", Step(html, "transfers"));
    }

    [Fact]
    public async Task A_refused_call_is_shown_with_its_code()
    {
        var owner = await OwnerAsync();
        _e.Fake.TransferIndex.Result = new(MightPulseStatus.InvalidRequest, ErrorCode: "bad_thing");

        var step = Step(await Html(await owner.PostFormAsync(Page, Test, [])), "transfers");

        Assert.Contains("data-probe-status=\"InvalidRequest\"", step);
        Assert.Contains("No usable answer: \u2066InvalidRequest (bad_thing)\u2069", step);
        Assert.Equal(0, _e.Fake.TransferGroup.Calls);
    }

    [Fact]
    public async Task Switching_on_shows_the_added_requests_first()
    {
        _e.Fake.Usage.Result = new(MightPulseStatus.Ok, Used(0));
        var owner = await OwnerAsync();
        await UsageCheckTestSupport.CheckedAsync(_e.Site);
        var form = new Dictionary<string, string> { ["setting:transfers.enabled"] = "true", ["returnUrl"] = Page };

        var html = await Html(await owner.PostFormAsync(Page, "/admin/settings/group/transfers", form));

        Assert.Contains("data-quota-gate-item=\"transfers.feed\"", html);
        Assert.Contains("data-quota-gate-item=\"transfers.page\"", html);
        Assert.Contains("Adds about 244 calls on a KvK prep day and 244 on other days.", html);
        Assert.Contains("Adds about 100 calls on a KvK prep day and 100 on other days.", html);
        Assert.False(_e.Get<Kingshot_Utils.Settings.ISettings>().Current(TransferSettings.Enabled));
    }
}
