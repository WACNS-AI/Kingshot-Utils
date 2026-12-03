using Kingshot_Utils.Data;
using Kingshot_Utils.MightPulse.Storage;

namespace Kingshot_Utils.Search;

/// <summary>Once per database, after startup: indexes every copy stored before name search existed.</summary>
public sealed class SearchBackfill(
    SearchIndex index,
    StoredResourceStore store,
    IMySqlDb db,
    ILogger<SearchBackfill>? logger = null,
    Jobs.IJobLeadership? leadership = null
)
    : BackgroundService
{
    public const string FlagName = "search-index-built";

    protected override Task ExecuteAsync(CancellationToken stoppingToken) => DbLane.RunInBackgroundAsync(() => BuildAsync(stoppingToken));

    private async Task BuildAsync(CancellationToken stoppingToken)
    {
        try
        {
            if (leadership is not null && !await leadership.IsLeaderAsync(stoppingToken))
                return; // the leading node builds the index
            if (
                await db.ExecuteScalarAsync<int>(
                    "SELECT COUNT(*) FROM app_flags WHERE name = @name",
                    new { name = FlagName },
                    stoppingToken
                ) > 0
            )
                return;
            var read = await index.RebuildAsync(store, stoppingToken);
            await db.ExecuteAsync(
                "INSERT IGNORE INTO app_flags (name, set_utc) VALUES (@name, UTC_TIMESTAMP(6))",
                new { name = FlagName },
                stoppingToken
            );
            logger?.LogInformation("Search index built from {Count} stored copies", read);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "Building the search index from stored data failed; it will be retried at the next start");
        }
    }
}
