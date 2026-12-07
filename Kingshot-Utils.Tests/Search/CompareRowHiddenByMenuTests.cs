using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Search;
using Kingshot_Utils.Features.Shell;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Kingshot_Utils.Tests.Search;

/// <summary>Search leaves a menu page out exactly when the menu does, so Compare never shows in search while its menu link is hidden.</summary>
public class CompareRowHiddenByMenuTests
{
    private sealed class Access(params string[] hidden) : IAccessService
    {
        public Task<FeatureGate> GateAsync(string featureKey, CancellationToken ct = default) =>
            Task.FromResult<FeatureGate>(hidden.Contains(featureKey) ? new FeatureGate.Hidden() : new FeatureGate.Allowed());

        public Task<bool> CanAsync(string featureKey, CancellationToken ct = default) => Task.FromResult(!hidden.Contains(featureKey));
    }

    private static async Task<HashSet<string>> MenuHiddenAsync(params string[] hiddenFeatures)
    {
        using var services = new ServiceCollection()
            .AddSingleton<IAccessService>(new Access(hiddenFeatures))
            .AddSingleton<Kingshot_Utils.Settings.ISettings>(new Kingshot_Utils.Tests.Notifications.DefaultSettings()) // the menu also reads the changelog switch
            .BuildServiceProvider();
        return await ShellModelFactory.HiddenSectionsAsync(services, NullLogger.Instance, default);
    }

    private static PageRow CompareRow() => PageCatalog.Rows.Single(r => r.ItemKey == "scout.compare");

    [Fact]
    public async Task Compare_is_hidden_when_both_lookups_are_off_even_though_the_compare_features_are_open()
    {
        var hidden = await MenuHiddenAsync("player.lookup", "alliance.lookup");
        Assert.True(PageCatalog.HiddenByMenu(CompareRow(), hidden));
    }

    [Fact]
    public async Task Compare_is_hidden_when_player_lookup_and_alliance_compare_are_off()
    {
        var hidden = await MenuHiddenAsync("player.lookup", "alliance.compare");
        Assert.True(PageCatalog.HiddenByMenu(CompareRow(), hidden));
    }

    [Fact]
    public async Task Compare_stays_when_one_side_is_fully_open()
    {
        var hidden = await MenuHiddenAsync("player.lookup", "player.compare");
        Assert.False(PageCatalog.HiddenByMenu(CompareRow(), hidden));
    }

    [Fact]
    public void Every_menu_row_names_its_menu_item_and_the_extras_do_not()
    {
        Assert.All(PageCatalog.Rows.Where(r => r.Key is "compare" or "scout-search" or "my-alliance"), r => Assert.NotNull(r.ItemKey));
        Assert.All(PageCatalog.Rows.Where(r => r.Key is "compare-players" or "plans"), r => Assert.Null(r.ItemKey));
    }
}
