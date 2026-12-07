using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Features;

/// <summary>DC-4: a page served from a saved copy shows one saved line; with no copy it shows the error with its next step.</summary>
public class SavedCopyPagesTests
{
    private const string ArabicCookie = ".AspNetCore.Culture=c%3Dar%7Cuic%3Dar";

    private static async Task<string> PageAsync(FakeMightPulseClient fake, string url, bool arabic = false)
    {
        using var f = new SiteFactory().ConfigureTestServices(s => s.AddSingleton<IMightPulseClient>(fake));
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        if (arabic)
            req.Headers.Add("Cookie", ArabicCookie);
        var res = await f.CreateClient().SendAsync(req);
        var body = await res.Content.ReadAsStringAsync();
        return body;
    }

    private static FakeMightPulseClient SavedCopy(string code, int ageSeconds)
    {
        var fake = new FakeMightPulseClient();
        var dto = TestFixtures.Load<KingdomDetailDto>("kingdom_boards.json");
        fake.Kingdom.Result = new MightPulseResult<KingdomDetailDto>(
            MightPulseStatus.Ok,
            dto,
            IsStale: true,
            AgeSeconds: ageSeconds,
            ErrorCode: code,
            ResourceKey: "kingdom:1241",
            DataTime: DateTimeOffset.UtcNow.AddSeconds(-ageSeconds)
        );
        return fake;
    }

    [Theory]
    [InlineData("saved:limit", "limit", "data limit is used up")]
    [InlineData("saved:paused", "paused", "paused by the site owner")]
    [InlineData("saved:busy", "busy", "game data service is busy")]
    [InlineData("saved:slow", "busy", "game data service is busy")]
    public async Task A_saved_copy_shows_one_reason_specific_line_and_no_error_notice(string code, string line, string text)
    {
        var html = await PageAsync(SavedCopy(code, 3 * 86400), "/kingdoms/1241");

        Assert.Equal(1, Count(html, "data-saved-copy=\""));
        Assert.Contains($"data-saved-copy=\"{line}\"", html);
        Assert.Contains(text, html);
        Assert.Contains("3 days old", html);
        Assert.DoesNotContain("data-problem=", html);
        Assert.DoesNotContain("Data may be outdated", html);
    }

    [Fact]
    public async Task The_saved_line_is_in_arabic()
    {
        var html = await PageAsync(SavedCopy("saved:limit", 3 * 86400), "/kingdoms/1241", arabic: true);
        Assert.Contains("نعرض نسختنا المحفوظة", html);
        Assert.Contains("3 أيام", html);
    }

    [Fact]
    public async Task A_normal_page_has_no_saved_line()
    {
        var fake = SavedCopy("saved:limit", 60);
        fake.Kingdom.Result = fake.Kingdom.Result with { IsStale = false, ErrorCode = null };
        Assert.DoesNotContain("data-saved-copy", await PageAsync(fake, "/kingdoms/1241"));
    }

    [Fact]
    public async Task With_no_copy_the_error_shows_its_next_step()
    {
        var fake = new FakeMightPulseClient();
        fake.Kingdom.Result = new MightPulseResult<KingdomDetailDto>(MightPulseStatus.QuotaExhausted, ErrorCode: "no_key");
        var html = await PageAsync(fake, "/kingdoms/1241");

        Assert.Equal(1, Count(html, "data-problem=\""));
        Assert.Contains("data-next-step", html);
        Assert.Contains("href=\"/kvk/matchups\"", html);
        Assert.Contains("href=\"/search\"", html);
        Assert.DoesNotContain("data-saved-copy", html);
    }

    [Fact]
    public async Task A_copy_past_the_age_limit_shows_the_error_not_the_data()
    {
        var fake = new FakeMightPulseClient();
        fake.Kingdom.Result = new MightPulseResult<KingdomDetailDto>(MightPulseStatus.Unavailable, ErrorCode: "saved:too-old");
        var html = await PageAsync(fake, "/kingdoms/1241");
        Assert.Contains("data-problem=\"Unavailable\"", html);
        Assert.Contains("data-next-step", html);
        Assert.DoesNotContain("data-saved-copy", html);
    }

    private static int Count(string html, string needle) => html.Split(needle).Length - 1;

    [Fact]
    public async Task The_kvk_page_built_from_several_results_shows_the_saved_line()
    {
        var fake = new FakeMightPulseClient();
        var now = DateTimeOffset.UtcNow;
        fake.Kvk.Result = new MightPulseResult<KvkDto>(
            MightPulseStatus.Ok, TestFixtures.Load<KvkDto>("kvk.json"), IsStale: true, AgeSeconds: 86400,
            ErrorCode: "saved:paused", ResourceKey: "kvk:1241", DataTime: now.AddDays(-1));
        fake.KvkScores.Result = new MightPulseResult<KvkScoresDto>(
            MightPulseStatus.Ok, TestFixtures.Load<KvkScoresDto>("kvk_scores.json"), IsStale: true, AgeSeconds: 5 * 86400,
            ErrorCode: "saved:limit", ResourceKey: "kvk-scores:1241", DataTime: now.AddDays(-5));
        fake.Kingdom.Result = new MightPulseResult<KingdomDetailDto>(MightPulseStatus.NotFound);

        var html = await PageAsync(fake, "/kvk/1241");

        Assert.Equal(1, Count(html, "data-saved-copy=\""));
        Assert.Contains("data-saved-copy=\"limit\"", html); // the oldest input (the scores) decides
        Assert.DoesNotContain("Data may be outdated", html);
    }

    [Fact]
    public void The_oldest_saved_input_decides_the_code_and_plain_inputs_are_ignored()
    {
        Assert.Equal("saved:limit", SavedCopyPolicy.OldestCode(("saved:paused", 100), ("saved:limit", 900), (null, 5000)));
        Assert.Null(SavedCopyPolicy.OldestCode((null, 1), ("saved:too-old", 2)));
    }

    [Fact]
    public void Retry_time_is_the_later_of_the_block_and_the_quota_reset_per_key_then_the_earliest_across_keys()
    {
        var now = new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero);
        var dayOut = new RateLimitSnapshot(60, 5, now.AddSeconds(30), 1000, 0, now.AddHours(9));
        // Key A: blocked for 1 minute but the day is used up until 19:00: the day reset wins.
        var a = RetryTime.ForKey(now.AddMinutes(1), dayOut, now);
        Assert.Equal(now.AddHours(9), a);
        // Key B: only a 20-minute block.
        var b = RetryTime.ForKey(now.AddMinutes(20), null, now);
        Assert.Equal(now.AddMinutes(20), b);
        Assert.Equal(b, RetryTime.Earliest([a, b]));
        // Past resets do not count.
        Assert.Null(RetryTime.ForKey(now.AddMinutes(-1), new RateLimitSnapshot(60, 0, now.AddMinutes(-2), 1000, 10, null), now));
    }
}
