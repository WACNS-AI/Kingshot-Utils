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
    [InlineData("saved:limit", "limit", "today's data limit is used up")]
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
}
