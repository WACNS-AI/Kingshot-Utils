using Kingshot_Utils.Settings;

namespace Kingshot_Utils.BearHunt;

/// <summary>The public report and one hunt's results, read for the website (and later a bot).</summary>
public sealed class BearHuntService(BearHuntStore store, ISiteSettingsService settings)
{
    /// <summary>The §7.14 views over the owner's window of latest hunts.</summary>
    public async Task<(BearHuntReport Report, SiteSettings Settings)> ReportAsync(CancellationToken ct = default)
    {
        var s = await settings.GetAsync(ct);
        var hunts = await store.RecentAsync(Math.Max(1, s.BearHuntRecentHunts), ct);
        var entries = await store.EntriesForAsync(hunts.Select(h => h.Id), ct);
        return (BearHuntStats.Build(hunts, entries, BearHuntRules.From(s)), s);
    }

    /// <summary>One hunt with its lines (best damage first), or null when it does not exist.</summary>
    public async Task<(Hunt Hunt, HuntSummary Summary, IReadOnlyList<HuntEntry> Entries)?> HuntAsync(
        long id,
        CancellationToken ct = default
    )
    {
        if (await store.GetAsync(id, ct) is not { } hunt)
            return null;
        var entries = await store.EntriesAsync(id, ct);
        return (hunt, BearHuntStats.Summarize(hunt, entries), entries);
    }
}
