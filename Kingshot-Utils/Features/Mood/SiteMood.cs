using System.Globalization;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Features.GiftCodes;
using Kingshot_Utils.Features.Kvk;
using Kingshot_Utils.Features.Schedule;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Keys;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Mood;

/// <summary>What the mood is worked out from. Each answer comes from data the site already holds; none reaches the outside API.</summary>
public interface IMoodSources
{
    /// <summary>Where the kingdom's KvK is; <paramref name="battleStages"/> are the stage names (lower case) that mean the battle is on.</summary>
    Task<KvkPhase> KvkPhaseAsync(int kingdomId, IReadOnlyList<string> battleStages, CancellationToken ct);

    Task<bool> EventOpenAsync(CancellationToken ct);

    /// <summary>When the newest listed gift code was published; null when there is none or it has no publish time.</summary>
    Task<DateTime?> LastGiftPublishedUtcAsync(CancellationToken ct);
}

/// <summary>
/// The mood of the site: battle, prep, a fresh gift code, an open event, else calm. Worked out once per <c>MoodCacheSeconds</c> for
/// the whole site: concurrent requests on a cold cache share one computation, which does not belong to any one request (a request
/// that is cancelled only stops waiting). Any failure is calm and a warning in the log, remembered for at most
/// <see cref="FailureSeconds"/> so a persistent failure costs one lookup and one warning per interval, not one per page.
/// </summary>
public sealed class SiteMood(IMoodSources sources, ISiteSettingsService settings, TimeProvider time, ILogger<SiteMood> log)
{
    /// <summary>The longest a failed (calm) answer is kept.</summary>
    public const int FailureSeconds = 30;

    private sealed record Entry(MoodId Mood, DateTimeOffset Until);

    private readonly object _gate = new();
    private volatile Entry? _entry;
    private Task<MoodId>? _inflight;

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

    public Task<MoodId> GetAsync(CancellationToken ct)
    {
        if (Fresh() is { } hit)
            return Task.FromResult(hit);
        Task<MoodId> shared;
        lock (_gate)
        {
            if (Fresh() is { } again)
                return Task.FromResult(again);
            shared = _inflight ??= Task.Run(RunAsync, CancellationToken.None);
        }
        return shared.WaitAsync(ct);
    }

    private MoodId? Fresh() => _entry is { } e && time.GetUtcNow() < e.Until ? e.Mood : null;

    private async Task<MoodId> RunAsync()
    {
        MoodId mood;
        var seconds = FailureSeconds;
        try
        {
            var s = await settings.GetAsync(CancellationToken.None);
            seconds = Math.Max(1, s.MoodCacheSeconds);
            try
            {
                mood = await ComputeAsync(s);
            }
            catch (Exception ex)
            {
                log.LogWarning(ex, "The site mood could not be worked out; showing calm");
                mood = MoodId.Calm;
                seconds = Math.Min(seconds, FailureSeconds);
            }
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Site settings unavailable for the site mood; showing calm");
            mood = MoodId.Calm;
        }

        lock (_gate)
        {
            _entry = new Entry(mood, time.GetUtcNow().AddSeconds(seconds));
            _inflight = null;
        }
        return mood;
    }

    private async Task<MoodId> ComputeAsync(SiteSettings s)
    {
        var ct = CancellationToken.None;
        var stages = s.KvkBattleStages.Select(x => x.Trim().ToLowerInvariant()).Where(x => x.Length > 0).ToList();
        var kvk = s.HomeKingdomId is { } kid ? await sources.KvkPhaseAsync(kid, stages, ct) : KvkPhase.None;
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
public sealed class StoredMoodSources(
    StoredResourceStore store,
    IScheduleService schedule,
    ISiteSettingsService site,
    TimeProvider time,
    GiftCodeStore gifts
) : IMoodSources
{
    public async Task<KvkPhase> KvkPhaseAsync(int kingdomId, IReadOnlyList<string> battleStages, CancellationToken ct)
    {
        var matchup = await ReadAsync<KvkDto>(new KvkResource(kingdomId).Key, ct);
        if (matchup?.Stage is { } stage && battleStages.Contains(stage.Trim(), StringComparer.OrdinalIgnoreCase))
            return KvkPhase.Battle;
        var scores = await ReadAsync<KvkScoresDto>(new KvkScoresResource(kingdomId).Key, ct);
        // The same reading the War Room uses: a prep day that is in progress.
        return PrepDays.Build(scores?.Days).Any(d => d.Status == KvkDayStatus.InProgress) ? KvkPhase.Prep : KvkPhase.None;
    }

    /// <summary>Is an owner event taking sign-ups: read through the schedule, over the owner's calendar window.</summary>
    public async Task<bool> EventOpenAsync(CancellationToken ct)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var days = Math.Max(1, (await site.GetAsync(ct)).EventCalendarDays);
        var result = await schedule.GetAsync(new ScheduleQuery(now, now.AddDays(days), new HashSet<ScheduleKind> { ScheduleKind.OwnerEvent }), ct);
        return result.Items.Any(i => i.SignupOpen);
    }

    public Task<DateTime?> LastGiftPublishedUtcAsync(CancellationToken ct) => gifts.LastPublishedUtcAsync(ct);

    private async Task<T?> ReadAsync<T>(string key, CancellationToken ct)
        where T : class
    {
        var copy = await store.GetAsync(key, ct);
        return copy is { Status: MightPulseStatus.Ok } ? System.Text.Json.JsonSerializer.Deserialize<T>(copy.Json, MightPulseJson.Options) : null;
    }
}
