using Kingshot_Utils.Paging;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.BearHunt;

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

    /// <summary>One hunt with its headline numbers and one page of its lines, sorted by <paramref name="sort"/>, or null when it does not exist.</summary>
    public async Task<(Hunt Hunt, HuntSummary Summary, Paged<HuntEntry> Entries)?> HuntPageAsync(
        long id,
        string sort,
        PageRequest page,
        CancellationToken ct = default
    )
    {
        if (await store.GetAsync(id, ct) is not { } hunt)
            return null;
        var summary = await store.SummaryAsync(hunt, ct);
        var entries = await store.EntriesPageAsync(id, sort, page, ct);
        return (hunt, summary, entries);
    }

    /// <summary>One page of hunts, newest first, each with its headline numbers. Only this page's lines are loaded.</summary>
    public async Task<Paged<HuntSummary>> HuntsPageAsync(PageRequest page, CancellationToken ct = default)
    {
        var hunts = await store.HuntsPageAsync(page, ct);
        var entries = await store.EntriesForAsync(hunts.Items.Select(h => h.Id), ct);
        var summaries = hunts.Items.Select(h => BearHuntStats.Summarize(h, entries)).ToList();
        return new Paged<HuntSummary>(summaries, hunts.Page, hunts.Size, hunts.Total);
    }
}
