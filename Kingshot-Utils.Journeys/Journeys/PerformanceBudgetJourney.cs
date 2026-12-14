using Microsoft.Playwright;

namespace Kingshot_Utils.Journeys.Journeys;

/// <summary>
/// What a phone really downloads (J8) and what low-data mode (I6) takes off it. A visitor opens Home and the privacy page on a phone, in
/// English and Arabic, first normally and then from a device that sends <c>Save-Data: on</c>. Response bodies are summed by resource type.
/// The sizes are RAW bytes: the local Kestrel server does not compress (Cloudflare does in front of the live site), so these are not the
/// gzip numbers of <c>Budget/perf-budget.json</c>; they show what low-data takes off, and CI's log carries them for the baseline.
/// </summary>
public sealed class PerformanceBudgetJourney(JourneySite site, Browser browser) : IJourney
{
    private sealed record Transfer(int Requests, long Total, long Fonts, long Images, long Scripts, int FontRequests, List<string> NonBrandImages);

    public static TheoryData<string> Languages =>
        new()
        {
            { "en" },
            { "ar" },
        };

    [JourneyTheory]
    [MemberData(nameof(Languages))]
    public Task Low_data_mode_takes_the_pictures_fonts_and_motion_off_a_phone(string language) =>
        JourneyPage.RunAsync(
            browser,
            site.BaseUrl,
            JourneyPage.PhoneWidth,
            language,
            nameof(PerformanceBudgetJourney),
            async normal =>
            {
                foreach (var path in new[] { "/", "/privacy" })
                {
                    var before = await MeasureAsync(normal, path);
                    Console.WriteLine($"PERF|{language}|{path}|normal|requests {before.Requests}|total {before.Total}|fonts {before.Fonts}|images {before.Images}|scripts {before.Scripts}");
                    Assert.True(before.FontRequests > 0, $"{path} ({language}): a normal page loads the site's fonts");

                    await JourneyPage.RunAsync(
                        browser,
                        site.BaseUrl,
                        JourneyPage.PhoneWidth,
                        language,
                        nameof(PerformanceBudgetJourney) + ".LowData",
                        async low =>
                        {
                            // The device asks to save data: no cookie, just the header a phone's data saver sends.
                            await low.Page.Context.SetExtraHTTPHeadersAsync(new Dictionary<string, string> { ["Save-Data"] = "on" });
                            var after = await MeasureAsync(low, path);
                            Console.WriteLine($"PERF|{language}|{path}|low-data|requests {after.Requests}|total {after.Total}|fonts {after.Fonts}|images {after.Images}|scripts {after.Scripts}");

                            Assert.Equal(0, after.FontRequests);
                            Assert.True(after.NonBrandImages.Count == 0, $"{path} ({language}): low-data still loads pictures: {string.Join(", ", after.NonBrandImages)}");
                            Assert.True(after.Total < before.Total, $"{path} ({language}): low-data total {after.Total} is not under normal {before.Total} (raw bytes)");
                            Assert.True(after.Requests < before.Requests, $"{path} ({language}): low-data makes {after.Requests} requests, normal {before.Requests}");
                            // The aurora stands still and no script of the page transitions is fetched.
                            Assert.Equal("on", await low.Page.Locator("html").GetAttributeAsync("data-lowdata"));
                            Assert.Equal("still", await low.Page.Locator("html").GetAttributeAsync("data-aurora"));
                            await Assertions.Expect(low.Page.Locator(".k-aurora")).ToHaveCountAsync(1);
                            await low.AssertCleanAsync();
                        }
                    );
                }

                await normal.AssertCleanAsync();
            }
        );

    private static async Task<Transfer> MeasureAsync(JourneyPage journey, string path)
    {
        var responses = new List<IResponse>();
        void OnResponse(object? sender, IResponse response) => responses.Add(response);
        journey.Page.Response += OnResponse;
        try
        {
            await journey.GotoAsync(path);
            await journey.Page.WaitForLoadStateAsync(LoadState.NetworkIdle);
        }
        finally
        {
            journey.Page.Response -= OnResponse;
        }

        long total = 0,
            fonts = 0,
            images = 0,
            scripts = 0;
        var fontRequests = 0;
        var nonBrand = new List<string>();
        foreach (var response in responses)
        {
            long size;
            try
            {
                size = (await response.BodyAsync()).LongLength;
            }
            catch (PlaywrightException)
            {
                size = 0; // a redirect or a cancelled request has no body
            }
            total += size;
            switch (response.Request.ResourceType)
            {
                case "font":
                    fonts += size;
                    fontRequests++;
                    break;
                case "image":
                    images += size;
                    // The brand mark and crest are small SVGs of the shell and stay in low-data mode.
                    if (!response.Url.Contains("/img/k/", StringComparison.Ordinal))
                        nonBrand.Add(response.Url);
                    break;
                case "script":
                    scripts += size;
                    break;
            }
        }
        return new Transfer(responses.Count, total, fonts, images, scripts, fontRequests, nonBrand);
    }
}
