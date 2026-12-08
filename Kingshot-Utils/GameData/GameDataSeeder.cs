using Kingshot_Utils.Data;
using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.GameData;

/// <summary>
/// At start, writes every seeded table that does not exist yet (once: a flag in <c>crawl_state</c> and the table's own existence
/// both stop a second run, so an owner's edits are never overwritten), then drops history older than <c>gamedata.history_keep_days</c>.
/// A failure is logged and never stops the site from starting; the Advisor then shows "no data" for what is missing.
/// </summary>
public sealed class GameDataSeeder(
    GameDataStore store,
    IEnumerable<IGameTableSeedSource> sources,
    IMySqlDb db,
    IDomainEventPublisher events,
    ISettings settings,
    TimeProvider clock,
    ILogger<GameDataSeeder> logger
) : IHostedService
{
    public const string SeededBy = "system:seed";

    public async Task StartAsync(CancellationToken ct)
    {
        try
        {
            await RunAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Seeding the game-data tables failed; it runs again at the next start");
        }
    }

    /// <summary>Seeds the missing tables and purges old history. Returns the slugs it wrote.</summary>
    public async Task<IReadOnlyList<string>> RunAsync(CancellationToken ct)
    {
        var written = new List<string>();
        var seeds = sources.SelectMany(s => s.Seeds()).ToList();
        // One read for every seed's flag: a start that has nothing to seed (every start but the first) asks the database once.
        var flagged = (
            await db.QueryAsync<string>(
                "SELECT name FROM crawl_state WHERE name IN @flags",
                new { flags = seeds.Select(s => FlagName(s.Slug)).ToArray() },
                ct: ct
            )
        ).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var seed in seeds)
        {
            var flag = FlagName(seed.Slug);
            if (!flagged.Add(flag)) // flagged before this start, or by an earlier seed of this run with the same slug
                continue;
            if (!await store.ExistsAsync(seed.Slug, ct))
            {
                await store.SaveAsync(seed, SeededBy, ct);
                await events.PublishAsync(new GameTableChanged(seed.Slug, clock.GetUtcNow().UtcDateTime), ct);
                written.Add(seed.Slug);
            }

            await db.ExecuteAsync(
                "INSERT INTO crawl_state (name, value, updated_utc) VALUES (@flag, '1', @now) AS new ON DUPLICATE KEY UPDATE value = new.value, updated_utc = new.updated_utc",
                new { flag, now = clock.GetUtcNow().UtcDateTime },
                ct
            );
        }

        await store.PurgeHistoryAsync(await settings.GetAsync(GameDataSettings.HistoryKeepDays, ct), ct);
        return written;
    }

    internal static string FlagName(string slug) => "gamedata.seeded." + slug;

    public Task StopAsync(CancellationToken ct) => Task.CompletedTask;
}
