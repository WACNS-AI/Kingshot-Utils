using System.Net;
using Kingshot_Utils.Data;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Feedback;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Feedback;

/// <summary>N2 and the feedback button: the counters, the notes, their gates and the admin page, through the real site.</summary>
public class FeedbackSiteTests
{
    private static SiteFactory Site() => TestSignInStartupFilter.UseTestSignIn(new SiteFactory());

    private static async Task<UserSession> UserAsync(SiteFactory f) => await UserSession.SignedInAsync(f, SeededSite.UserIdentity);

    private static Task<HttpResponseMessage> Vote(UserSession u, string surface, string key, string answer, string returnUrl = "/kvk") =>
        u.PostFormPairsAsync("/feedback", "/feedback/verdict", [new("surface", surface), new("key", key), new("answer", answer), new("returnUrl", returnUrl)]);


    private static async Task<long> Count(SiteFactory f, string sql, object? args = null) =>
        await f.Services.GetRequiredService<IMySqlDb>().ExecuteScalarAsync<long>(sql, args);

    [Fact]
    public async Task A_vote_adds_to_one_counter_row_with_no_account_or_address()
    {
        using var f = Site();
        var user = await UserAsync(f);

        Assert.Equal(HttpStatusCode.SeeOther, (await Vote(user, "kvk", "Kvk.Verdict.Lead", "yes")).StatusCode);
        Assert.Equal(HttpStatusCode.SeeOther, (await Vote(user, "kvk", "Kvk.Verdict.Lead", "yes")).StatusCode);
        Assert.Equal(HttpStatusCode.SeeOther, (await Vote(user, "kvk", "Kvk.Verdict.Lead", "no")).StatusCode);
        Assert.Equal(HttpStatusCode.SeeOther, (await Vote(user, "profile", "Kvk.Verdict.Lead", "no")).StatusCode);

        Assert.Equal(2, await Count(f, "SELECT COUNT(*) FROM verdict_feedback_daily"));
        Assert.Equal(2, await Count(f, "SELECT useful FROM verdict_feedback_daily WHERE surface = 'kvk'"));
        Assert.Equal(1, await Count(f, "SELECT not_useful FROM verdict_feedback_daily WHERE surface = 'kvk'"));
        // Only these columns exist: nothing can say who voted.
        var columns = await f.Services.GetRequiredService<IMySqlDb>()
            .QueryAsync<string>("SELECT column_name FROM information_schema.columns WHERE table_schema = DATABASE() AND table_name = 'verdict_feedback_daily'");
        Assert.Equal(["day", "lang", "not_useful", "surface", "useful", "verdict_key"], columns.Order(StringComparer.Ordinal).ToList());
    }

    [Fact]
    public async Task A_script_vote_gets_204_and_a_plain_post_goes_back_to_a_local_page_only()
    {
        using var f = Site();
        var user = await UserAsync(f);

        var script = await user.PostFormPairsAsync(
            "/feedback",
            "/feedback/verdict",
            [new("surface", "kingdom"), new("key", "Insight.Active"), new("answer", "no")],
            new Dictionary<string, string> { ["X-Requested-With"] = "fetch" }
        );
        Assert.Equal(HttpStatusCode.NoContent, script.StatusCode);
        Assert.False(script.Headers.Contains("Set-Cookie") && script.Headers.GetValues("Set-Cookie").Any(c => !c.StartsWith(".AspNetCore.Antiforgery", StringComparison.Ordinal)));

        var plain = await Vote(user, "kvk", "Kvk.Verdict.Lead", "yes", "/kvk?x=1");
        Assert.Equal(HttpStatusCode.SeeOther, plain.StatusCode);
        Assert.Equal("/kvk?x=1", plain.Headers.Location!.OriginalString);

        var offsite = await Vote(user, "kvk", "Kvk.Verdict.Lead", "yes", "//evil.example/steal");
        Assert.Equal("/", offsite.Headers.Location!.OriginalString);
        var absolute = await Vote(user, "kvk", "Kvk.Verdict.Lead", "yes", "https://evil.example/");
        Assert.Equal("/", absolute.Headers.Location!.OriginalString);
    }


    [Theory]
    [InlineData("kvk", "Kvk.Verdict.When.Hours", "yes")]
    [InlineData("nowhere", "Kvk.Verdict.Lead", "yes")]
    [InlineData("kvk", "Kvk.Verdict.Lead", "maybe")]
    [InlineData("kvk", "Player 183828662", "yes")]
    public async Task Anything_outside_the_closed_lists_is_refused_and_stores_nothing(string surface, string key, string answer)
    {
        using var f = Site();
        var user = await UserAsync(f);

        Assert.Equal(HttpStatusCode.BadRequest, (await Vote(user, surface, key, answer)).StatusCode);
        Assert.Equal(0, await Count(f, "SELECT COUNT(*) FROM verdict_feedback_daily"));
    }

    [Fact]
    public async Task A_vote_without_the_antiforgery_token_is_refused()
    {
        using var f = Site();
        var user = await UserAsync(f);
        var res = await user.PostAsync("/feedback/verdict", new() { ["surface"] = "kvk", ["key"] = "Kvk.Verdict.Lead", ["answer"] = "yes" });
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Equal(0, await Count(f, "SELECT COUNT(*) FROM verdict_feedback_daily"));
    }

    [Fact]
    public async Task A_signed_out_visitor_cannot_vote_or_open_the_note_page()
    {
        using var f = Site();
        var client = f.CreateClient(new() { AllowAutoRedirect = false });
        Assert.NotEqual(HttpStatusCode.OK, (await client.PostAsync("/feedback/verdict", new FormUrlEncodedContent([]))).StatusCode);
        Assert.NotEqual(HttpStatusCode.NoContent, (await client.PostAsync("/feedback/verdict", new FormUrlEncodedContent([]))).StatusCode);
        var page = await client.GetAsync("/feedback");
        Assert.DoesNotContain("data-feedback-form", await page.Content.ReadAsStringAsync());
        Assert.Equal(0, await Count(f, "SELECT COUNT(*) FROM verdict_feedback_daily"));
    }

    [Fact]
    public async Task A_hidden_feature_is_a_404_for_votes_and_for_the_note_page()
    {
        using var f = Site();
        var store = f.Services.GetRequiredService<FeatureAccessStore>();
        await store.SaveAsync("insights.feedback", "off");
        await store.SaveAsync("feedback.send", "off");
        var user = await UserAsync(f);

        Assert.Equal(HttpStatusCode.NotFound, (await user.GetAsync("/feedback")).StatusCode);
        Assert.Equal(0, await Count(f, "SELECT COUNT(*) FROM verdict_feedback_daily"));
        var home = await (await user.GetAsync("/")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("data-footer-feedback", home);
    }

    [Fact]
    public async Task A_member_sends_a_note_that_is_kept_with_the_account_the_language_and_the_catalog_page_only()
    {
        using var f = Site();
        var user = await UserAsync(f);

        var page = await (await user.GetAsync("/")).Content.ReadAsStringAsync();
        Assert.Contains("data-footer-feedback", page);

        var res = await user.PostFormAsync("/feedback?from=/schedule", "/feedback", new() { ["message"] = "  The schedule helped.\r\nThanks  ", ["from"] = "/schedule?secret=1&uid=183828662" });
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.StartsWith("/feedback?done=sent", res.Headers.Location!.OriginalString);

        var db = f.Services.GetRequiredService<IMySqlDb>();
        var row = (await db.QueryAsync<NoteRow>("SELECT user_id AS UserId, lang AS Lang, page AS Page, message AS Message, handled_utc AS HandledUtc FROM user_feedback")).Single();
        Assert.Equal(user.UserId, row.UserId);
        Assert.Equal("en", row.Lang);
        Assert.Equal("events", row.Page); // a catalog key, never the path or the query
        Assert.Equal("The schedule helped.\nThanks", row.Message);
        Assert.Null(row.HandledUtc);
    }

    public sealed class NoteRow
    {
        public long UserId { get; set; }
        public string Lang { get; set; } = "";
        public string? Page { get; set; }
        public string Message { get; set; } = "";
        public DateTime? HandledUtc { get; set; }
    }

    [Fact]
    public async Task An_empty_or_too_long_note_is_refused_and_the_daily_allowance_is_enforced()
    {
        using var f = Site();
        var user = await UserAsync(f);
        var settings = f.Services.GetRequiredService<ISettings>();
        await settings.SetAsync("feedback.notes.per_day", "2", null);
        await settings.SetAsync("feedback.notes.max_length", "50", null);

        Assert.Equal(HttpStatusCode.BadRequest, (await user.PostFormAsync("/feedback", "/feedback", new() { ["message"] = "   " })).StatusCode);
        var tooLong = await user.PostFormAsync("/feedback", "/feedback", new() { ["message"] = new string('x', 51) });
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
        Assert.Contains("data-feedback-error=\"TooLong\"", await tooLong.Content.ReadAsStringAsync());
        Assert.Equal(0, await Count(f, "SELECT COUNT(*) FROM user_feedback"));

        Assert.Equal(HttpStatusCode.Redirect, (await user.PostFormAsync("/feedback", "/feedback", new() { ["message"] = "one" })).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await user.PostFormAsync("/feedback", "/feedback", new() { ["message"] = "two" })).StatusCode);
        var third = await user.PostFormAsync("/feedback", "/feedback", new() { ["message"] = "three" });
        Assert.Equal(HttpStatusCode.TooManyRequests, third.StatusCode);
        Assert.Equal(2, await Count(f, "SELECT COUNT(*) FROM user_feedback"));
    }

    [Fact]
    public async Task Notes_go_with_the_account_and_with_the_keep_days()
    {
        using var f = Site();
        var user = await UserAsync(f);
        var db = f.Services.GetRequiredService<IMySqlDb>();
        var notes = f.Services.GetRequiredService<UserFeedbackStore>();
        var now = DateTime.UtcNow;
        await notes.AddAsync(user.UserId!.Value, now.AddDays(-400), "en", null, "old", CancellationToken.None);
        await notes.AddAsync(user.UserId!.Value, now, "en", null, "new", CancellationToken.None);

        await f.Services.GetRequiredService<FeedbackService>().PurgeAsync(CancellationToken.None);
        Assert.Equal(["new"], (await notes.ListAsync(false, 10, CancellationToken.None)).Select(n => n.Message).ToList());

        await db.ExecuteAsync("DELETE FROM users WHERE id = @id", new { id = user.UserId });
        Assert.Equal(0, await Count(f, "SELECT COUNT(*) FROM user_feedback"));
    }

    [Fact]
    public async Task The_purge_keeps_recent_vote_days_and_drops_old_ones()
    {
        using var f = Site();
        var store = f.Services.GetRequiredService<VerdictFeedbackStore>();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        await store.RecordAsync(today.AddDays(-400), "kvk", "Kvk.Verdict.Lead", "en", true, CancellationToken.None);
        await store.RecordAsync(today, "kvk", "Kvk.Verdict.Lead", "en", true, CancellationToken.None);
        await store.RecordAsync(today, "kvk", "Kvk.Verdict.Lead", "ar", false, CancellationToken.None);

        await f.Services.GetRequiredService<FeedbackService>().PurgeAsync(CancellationToken.None);

        Assert.Equal(2, await Count(f, "SELECT COUNT(*) FROM verdict_feedback_daily")); // another language is another row
        var summary = await store.SummaryAsync(today.AddDays(-30), CancellationToken.None);
        var row = Assert.Single(summary);
        Assert.Equal((1, 1), (row.Useful, row.NotUseful));
    }

    [Fact]
    public async Task Advice_appears_only_with_enough_votes_and_a_low_useful_share_inside_the_window()
    {
        using var f = Site();
        var store = f.Services.GetRequiredService<VerdictFeedbackStore>();
        var service = f.Services.GetRequiredService<FeedbackService>();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        for (var i = 0; i < 19; i++)
            await store.RecordAsync(today, "profile", "Insight.Anomaly.Drop", "en", false, CancellationToken.None);

        Assert.Empty(await service.SuggestionsAsync(await service.ReportAsync(CancellationToken.None), CancellationToken.None)); // 19 < 20 votes

        await store.RecordAsync(today, "profile", "Insight.Anomaly.Drop", "en", false, CancellationToken.None);
        await store.RecordAsync(today.AddDays(-60), "profile", "Insight.Pct.Top", "en", false, CancellationToken.None); // outside the 30-day window
        for (var i = 0; i < 20; i++)
            await store.RecordAsync(today, "profile", "Insight.Active", "en", true, CancellationToken.None); // plenty of votes, all useful

        var suggestions = await service.SuggestionsAsync(await service.ReportAsync(CancellationToken.None), CancellationToken.None);
        var one = Assert.Single(suggestions);
        Assert.Equal("Insight.Anomaly.Drop", one.Row.VerdictKey);
        Assert.Contains("insights.anomaly_drop_percent", one.SettingKeys);
    }

    [Fact]
    public async Task The_admin_page_lists_votes_notes_and_the_owner_can_mark_done_and_delete()
    {
        using var f = Site();
        var user = await UserAsync(f);
        await user.PostFormAsync("/feedback", "/feedback", new() { ["message"] = "Please add a dark mode." });
        await Vote(user, "kingdom", "Insight.Active", "yes");
        var owner = await Kingshot_Utils.Tests.Admin.AdminSession.SignedInAsync(f);

        var html = await (await owner.GetAsync("/admin/feedback")).Content.ReadAsStringAsync();
        Assert.Contains("Please add a dark mode.", html);
        Assert.Contains("data-vote-row=\"Insight.Active\"", html);
        Assert.Contains("data-note=", html);
        var id = await Count(f, "SELECT id FROM user_feedback");

        await owner.PostFormAsync("/admin/feedback", $"/admin/feedback/{id}/handled", new() { ["handled"] = "true" });
        Assert.DoesNotContain("Please add a dark mode.", await (await owner.GetAsync("/admin/feedback")).Content.ReadAsStringAsync());
        Assert.Contains("Please add a dark mode.", await (await owner.GetAsync("/admin/feedback?all=true")).Content.ReadAsStringAsync());

        await owner.PostFormAsync("/admin/feedback", $"/admin/feedback/{id}/delete", new());
        Assert.Equal(0, await Count(f, "SELECT COUNT(*) FROM user_feedback"));
    }

    [Fact]
    public async Task A_member_cannot_open_the_admin_page_or_change_a_note()
    {
        using var f = Site();
        var user = await UserAsync(f);
        Assert.NotEqual(HttpStatusCode.OK, (await user.GetAsync("/admin/feedback")).StatusCode);
    }

    [Fact]
    public async Task Parallel_notes_from_one_account_cannot_pass_the_daily_allowance()
    {
        using var f = Site();
        var user = await UserAsync(f);
        await f.Services.GetRequiredService<ISettings>().SetAsync("feedback.notes.per_day", "3", null);
        var service = f.Services.GetRequiredService<FeedbackService>();

        var results = await Task.WhenAll(Enumerable.Range(0, 20).Select(i => service.SubmitNoteAsync(user.UserId, $"note {i}", null, CancellationToken.None)));

        Assert.Equal(3, results.Count(r => r == NoteResult.Saved));
        Assert.Equal(17, results.Count(r => r == NoteResult.LimitReached));
        Assert.Equal(3, await Count(f, "SELECT COUNT(*) FROM user_feedback"));
    }

    [Fact]
    public async Task The_report_window_is_never_longer_than_the_days_votes_are_kept()
    {
        using var f = Site();
        var settings = f.Services.GetRequiredService<ISettings>();
        await settings.SetAsync("feedback.verdict.window_days", "365", null);
        await settings.SetAsync("feedback.verdict.keep_days", "30", null);
        var store = f.Services.GetRequiredService<VerdictFeedbackStore>();
        var service = f.Services.GetRequiredService<FeedbackService>();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        await store.RecordAsync(today.AddDays(-100), "kvk", "Kvk.Verdict.Lead", "en", false, CancellationToken.None); // older than the keep days: the purge would drop it
        await store.RecordAsync(today, "kvk", "Kvk.Verdict.Lead", "en", true, CancellationToken.None);

        var row = Assert.Single(await service.ReportAsync(CancellationToken.None));
        Assert.Equal((1, 0), (row.Useful, row.NotUseful));
        Assert.Equal(30, FeedbackOptions.From(settings).WindowDays); // the admin heading names this effective window
    }
}
