using System.Globalization;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Features.GiftCodes;
using Kingshot_Utils.Features.Kvk;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Keys;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Settings;
using Microsoft.Extensions.Caching.Memory;

namespace Kingshot_Utils.Features.Mood;

/// <summary>What the mood is worked out from. Each answer comes from data the site already holds; none reaches the outside API.</summary>
public interface IMoodSources
{
    Task<KvkPhase> KvkPhaseAsync(int kingdomId, CancellationToken ct);

    Task<bool> EventOpenAsync(CancellationToken ct);

    /// <summary>When the newest listed gift code was published; null when there is none or it has no publish time.</summary>
    Task<DateTime?> LastGiftPublishedUtcAsync(CancellationToken ct);
}

/// <summary>
/// The mood of the site: battle, prep, a fresh gift code, an open event, else calm. Read once per <c>MoodCacheSeconds</c> for the
/// whole site (every page asks, nobody waits on a lookup). Any failure is calm and a warning in the log, never an error page.
/// </summary>
public sealed class SiteMood(
    IMoodSources sources,
    ISiteSettingsService settings,
    IMemoryCache cache,
    TimeProvider time,
    ILogger<SiteMood> log
)
{
    public const string CacheKey = "site-mood";

    /// <summary>Priority: battle, then prep, then a fresh gift code, then an open event, else calm. A gift counts for exactly <paramref name="giftMoodHours"/> hours.</summary>
    public static MoodId Pick(KvkPhase kvk, bool eventOpen, DateTime? lastGiftPublishedUtc, DateTime nowUtc, int giftMoodHours)
    {
        if (kvk == KvkPhase.Battle)
            return MoodId.Battle;
        if (kvk == KvkPhase.Prep)
            return MoodId.Prep;
        if (lastGiftPublishedUtc is { } published && nowUtc - published <= TimeSpan.FromHours(giftMoodHours))
            return MoodId.Gift;
        return eventOpen ? MoodId.Event : MoodId.Calm;
    }

    public async Task<MoodId> GetAsync(CancellationToken ct)
    {
        if (cache.TryGetValue(CacheKey, out MoodId cached))
            return cached;
        try
        {
            var s = await settings.GetAsync(ct);
            var mood = await ComputeAsync(s, ct);
            cache.Set(CacheKey, mood, TimeSpan.FromSeconds(Math.Max(1, s.MoodCacheSeconds)));
            return mood;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "The site mood could not be worked out; showing calm");
            return MoodId.Calm;
        }
    }

    private async Task<MoodId> ComputeAsync(SiteSettings s, CancellationToken ct)
    {
        var kvk = s.HomeKingdomId is { } kid ? await sources.KvkPhaseAsync(kid, ct) : KvkPhase.None;
        // Battle and prep outrank everything, so the other two are only looked up when the KvK says nothing.
        if (kvk != KvkPhase.None)
            return Pick(kvk, false, null, default, s.GiftMoodHours);
        var gift = await sources.LastGiftPublishedUtcAsync(ct);
        var open = await sources.EventOpenAsync(ct);
        return Pick(kvk, open, gift, time.GetUtcNow().UtcDateTime, s.GiftMoodHours);
    }
}

/// <summary>
/// The real sources. The KvK is read from the stored copy only (<c>kvk:{kid}</c> for the stage, <c>kvkscores:{kid}</c> for the prep
/// days), never through <see cref="IMightPulseClient"/>: a mood is not worth an outside call.
/// </summary>
public sealed class StoredMoodSources(StoredResourceStore store, GameCalendarService calendar, GiftCodeStore gifts) : IMoodSources
{
    /// <summary>
    /// Stage names (lower case) that mean the battle is on. The stages seen in stored data and fixtures are "resurrection" and
    /// "armament" (prep scores arrive during "armament"); none is known to mark the battle, so none is listed and
    /// <see cref="KvkPhase.Battle"/> is never chosen yet. Add the name here once it is seen in a stored copy.
    /// </summary>
    internal static readonly string[] BattleStages = [];

    public async Task<KvkPhase> KvkPhaseAsync(int kingdomId, CancellationToken ct)
    {
        var matchup = await ReadAsync<KvkDto>(new KvkResource(kingdomId).Key, ct);
        if (matchup?.Stage is { } stage && BattleStages.Contains(stage.Trim().ToLowerInvariant()))
            return KvkPhase.Battle;
        var scores = await ReadAsync<KvkScoresDto>(new KvkScoresResource(kingdomId).Key, ct);
        // The same reading the War Room uses: a prep day that is in progress.
        return PrepDays.Build(scores?.Days).Any(d => d.Status == KvkDayStatus.InProgress) ? KvkPhase.Prep : KvkPhase.None;
    }

    public async Task<bool> EventOpenAsync(CancellationToken ct) =>
        (await calendar.GetAsync(CultureInfo.InvariantCulture, ct)).Items.Any(i => i.Open);

    public async Task<DateTime?> LastGiftPublishedUtcAsync(CancellationToken ct)
    {
        var (_, newest) = await gifts.ActiveHeadAsync(1, ct);
        return newest.FirstOrDefault()?.PublishedUtc;
    }

    private async Task<T?> ReadAsync<T>(string key, CancellationToken ct)
        where T : class
    {
        var copy = await store.GetAsync(key, ct);
        return copy is { Status: MightPulseStatus.Ok } ? System.Text.Json.JsonSerializer.Deserialize<T>(copy.Json, MightPulseJson.Options) : null;
    }
}
