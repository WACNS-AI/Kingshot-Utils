using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Features;

/// <summary>Live search: the fragments a search field fetches while the visitor types.</summary>
public class SearchSuggestTests
{
    private static string Fixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    private static async Task<SiteFactory> WithAllianceAsync()
    {
        var f = new SiteFactory();
        await f
            .Services.GetRequiredService<StoredResourceStore>()
            .SaveAsync(
                new StoredCopy(
                    "alliance:1241:NAM",
                    Fixture("alliance_full.json"),
                    MightPulseStatus.Ok,
                    DateTimeOffset.UtcNow,
                    0,
                    null,
                    null
                )
            );
        return f;
    }

    private static async Task<string> GetAsync(SiteFactory f, string url) =>
        await (await f.CreateClient().GetAsync(url)).Content.ReadAsStringAsync();

    [Fact]
    public async Task Typing_a_name_lists_stored_players_with_a_link_to_all_results()
    {
        using var f = await WithAllianceAsync();
        var html = await GetAsync(f, "/players/suggest?q=ungfu");
        Assert.Contains("data-suggest-results", html);
        Assert.Contains("data-suggest-player=\"134423818\"", html);
        Assert.Contains("href=\"/players/134423818\"", html);
        Assert.Contains("href=\"/players/search?q=ungfu\"", html);
        Assert.DoesNotContain("<html", html); // a fragment, not a page
    }

    [Fact]
    public async Task Suggestions_reuse_the_spotlight_option_classes()
    {
        using var f = await WithAllianceAsync();
        var html = await GetAsync(f, "/players/suggest?q=ungfu");
        Assert.Contains("k-spot-opt", html);
        Assert.Contains("k-spot-title", html);
        Assert.Contains("k-spot-meta", html);
        Assert.Matches(@"k-spot-opt--more[^>]*>\s*<span class=""suggest-name k-spot-title"">", html);
    }

    [Fact]
    public async Task Typing_a_governor_id_offers_to_open_that_player()
    {
        using var f = await WithAllianceAsync();
        var html = await GetAsync(f, "/players/suggest?q=183828662");
        Assert.Contains("suggest-item--shortcut", html);
        Assert.Contains("href=\"/players/183828662\"", html);
    }

    [Fact]
    public async Task Short_text_shows_a_hint_and_no_matches()
    {
        using var f = await WithAllianceAsync();
        var html = await GetAsync(f, "/players/suggest?q=u");
        Assert.Contains("suggest-hint", html);
        Assert.DoesNotContain("role=\"option\"", html);
    }

    [Fact]
    public async Task No_match_says_so()
    {
        using var f = await WithAllianceAsync();
        var html = await GetAsync(f, "/players/suggest?q=zzzzqqq");
        Assert.Contains("data-suggest-empty", html);
    }

    [Fact]
    public async Task Alliance_suggestions_match_tags_and_names()
    {
        using var f = await WithAllianceAsync();
        var html = await GetAsync(f, "/alliances/suggest?q=nam");
        Assert.Contains("data-suggest-alliance=\"1241/NAM\"", html);
        Assert.Contains("href=\"/alliances/1241/NAM\"", html);
    }

    [Fact]
    public async Task Suggestion_count_follows_the_setting()
    {
        using var f = await WithAllianceAsync();
        var settings = f.Services.GetRequiredService<ISiteSettingsService>();
        await settings.SaveAsync((await settings.GetAsync()) with { SearchSuggestResults = 1, SearchMinChars = 1 });
        var html = await GetAsync(f, "/players/suggest?q=a");
        Assert.Equal(1, System.Text.RegularExpressions.Regex.Matches(html, "data-suggest-player=").Count);
    }

    [Fact]
    public async Task Search_fields_ask_for_suggestions()
    {
        using var f = new SiteFactory();
        Assert.Contains("data-suggest-url=\"/players/suggest\"", await GetAsync(f, "/players"));
        Assert.Contains("data-suggest-url=\"/alliances/suggest\"", await GetAsync(f, "/alliances"));
    }
}
