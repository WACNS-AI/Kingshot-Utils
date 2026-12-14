using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Kingshot_Utils.Tests.Features;

/// <summary>N6: the site-wide line that says live updates are paused. It never names where the data comes from.</summary>
public class SourceStatusStripTests
{
    private const string ArabicCookie = ".AspNetCore.Culture=c%3Dar%7Cuic%3Dar";

    private sealed class ThrowingSettings : ISiteSettingsService
    {
        public Task<SiteSettings> GetAsync(CancellationToken ct = default) => throw new InvalidOperationException("settings store down");

        public Task SaveAsync(SiteSettings settings, CancellationToken ct = default) => throw new InvalidOperationException("settings store down");
    }

    private static async Task<string> PageAsync(string url, bool cachedOnly, bool arabic = false, bool stripOff = false, FakeMightPulseClient? fake = null)
    {
        using var f = new SiteFactory().ConfigureTestServices(s => s.AddSingleton<IMightPulseClient>(fake ?? new FakeMightPulseClient()));
        await f.Services.GetRequiredService<ISiteSettingsService>().SaveAsync(new SiteSettings { CachedOnlyMode = cachedOnly, HomeKingdomId = 1241 });
        if (stripOff)
            Assert.True((await f.Services.GetRequiredService<ISettings>().SetAsync("status.strip_enabled", "false", null)).Ok);
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        if (arabic)
            req.Headers.Add("Cookie", ArabicCookie);
        var res = await f.CreateClient().SendAsync(req);
        return await res.Content.ReadAsStringAsync();
    }

    [Fact]
    public async Task Live_pages_have_no_status_line() =>
        Assert.DoesNotContain("data-source-status", await PageAsync("/", cachedOnly: false));

    [Theory]
    [InlineData("/")]
    [InlineData("/kvk")]
    [InlineData("/events")]
    public async Task Paused_shows_the_line_on_every_page(string url)
    {
        var html = await PageAsync(url, cachedOnly: true);
        Assert.Contains("data-source-status=\"paused\"", html);
        Assert.Contains("Live updates are paused.", html);
        Assert.DoesNotContain("MightPulse", html, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task The_setting_hides_the_line() =>
        Assert.DoesNotContain("data-source-status", await PageAsync("/", cachedOnly: true, stripOff: true));

    [Fact]
    public async Task The_line_is_in_arabic()
    {
        var html = await PageAsync("/", cachedOnly: true, arabic: true);
        Assert.Contains("data-source-status=\"paused\"", html);
        Assert.Contains("التحديثات المباشرة متوقفة", html);
        Assert.Contains("dir=\"auto\"", html);
        Assert.DoesNotContain("MightPulse", html, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_data_page_shows_both_the_line_and_its_own_saved_copy_line()
    {
        var fake = new FakeMightPulseClient();
        fake.Kingdom.Result = new MightPulseResult<KingdomDetailDto>(
            MightPulseStatus.Ok,
            TestFixtures.Load<KingdomDetailDto>("kingdom_boards.json"),
            IsStale: true,
            AgeSeconds: 86400,
            ErrorCode: "saved:paused",
            ResourceKey: "kingdom:1241",
            DataTime: DateTimeOffset.UtcNow.AddDays(-1)
        );
        var html = await PageAsync("/kingdoms/1241", cachedOnly: true, fake: fake);
        Assert.Contains("data-source-status=\"paused\"", html);
        Assert.Contains("data-saved-copy=\"paused\"", html);
        Assert.Contains("<time", html);
    }

    [Fact]
    public async Task A_settings_store_that_throws_still_renders_with_no_line()
    {
        using var f = new SiteFactory()
            .WithEnvironment("Production")
            .ConfigureTestServices(s =>
            {
                s.RemoveAll<ISiteSettingsService>();
                s.AddSingleton<ISiteSettingsService, ThrowingSettings>();
            });
        var html = await (await f.CreateClient().GetAsync("/Home/Error")).Content.ReadAsStringAsync();
        Assert.Contains("Kingdom Command", html);
        Assert.DoesNotContain("data-source-status", html);
    }
}
