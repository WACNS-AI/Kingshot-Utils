using Kingshot_Utils.Data;
using Kingshot_Utils.Features.Privacy;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Privacy;

/// <summary>Every table in the migrated schema is in the privacy catalog or in its not-personal list (with a reason): a new table fails here until someone has classified it.</summary>
public sealed class PrivacySchemaCoverageTests
{
    [Fact]
    public async Task Every_table_is_classified()
    {
        using var f = new SiteFactory();
        var tables = await f.Services.GetRequiredService<IMySqlDb>().QueryAsync<string>("SELECT table_name FROM information_schema.tables WHERE table_schema = DATABASE() AND table_type = 'BASE TABLE'");

        var known = PrivacyCatalog.Tables.Concat(PrivacyCatalog.NotPersonal.Select(n => n.Table)).Concat(PrivacyCatalog.Ignored).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var unclassified = tables.Where(t => !known.Contains(t)).Order().ToList();
        Assert.True(
            unclassified.Count == 0,
            "These tables are not in the privacy catalog (add a StoreDescriptor with its four texts if it holds anything about a person, or a NotPersonal entry with the reason): "
                + string.Join(", ", unclassified)
        );

        // And the other way: a catalog entry for a table that no longer exists is a stale row on the public page.
        var present = tables.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var stale = PrivacyCatalog.Tables.Where(t => !present.Contains(t)).Order().ToList();
        Assert.True(stale.Count == 0, "The catalog describes tables that do not exist: " + string.Join(", ", stale));
    }
}
