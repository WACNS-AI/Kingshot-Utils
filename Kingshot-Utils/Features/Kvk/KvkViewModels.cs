using System.Globalization;
using System.Text;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Paging;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Kvk;

public enum KvkDayStatus
{
    Soon,
    InProgress,
    Ended,
}

public enum KvkDayOutcome
{
    None,
    Win,
    Loss,
    Tie,
}

/// <summary>One prep day. Shares are 0..1; times are UTC ISO-8601 with Z. Outcome is set only once the day has ended.</summary>
public sealed record KvkDayVm(
    int Day,
    string Numeral,
    KvkDayStatus Status,
    long? HomeScore,
    long? OpponentScore,
    double? HomeShare,
    KvkDayOutcome Outcome,
    string? BeginIso,
    string? EndIso,
    string? ThemeKey = null
)
{
    /// <summary>Home score minus opponent score for the day; null without both.</summary>
    public long? Margin => HomeScore is { } h && OpponentScore is { } o ? h - o : null;
}

/// <summary>One mirrored bar row. Fills are 0..1 of the larger of the two values.</summary>
public sealed record HeadToHeadRowVm(string Key, long Home, long Opponent, double HomeFill, double OpponentFill);

public static class RomanNumeral
{
    private static readonly (int Value, string Text)[] Table =
    [
        (1000, "M"),
        (900, "CM"),
        (500, "D"),
        (400, "CD"),
        (100, "C"),
        (90, "XC"),
        (50, "L"),
        (40, "XL"),
        (10, "X"),
        (9, "IX"),
        (5, "V"),
        (4, "IV"),
        (1, "I"),
    ];

    /// <summary>Roman numeral for 1..3999; anything else is returned as plain digits.</summary>
    public static string Of(int n)
    {
        if (n is < 1 or > 3999)
            return n.ToString(CultureInfo.InvariantCulture);
        var sb = new StringBuilder();
        foreach (var (value, text) in Table)
        {
            while (n >= value)
            {
                sb.Append(text);
                n -= value;
            }
        }

        return sb.ToString();
    }
}

/// <summary>Builds the prep-day rows from the scores payload.</summary>
public static class PrepDays
{
    /// <summary><paramref name="themeKeyOfDay"/> names a day's theme (a resource key); null leaves the day without one.</summary>
    public static IReadOnlyList<KvkDayVm> Build(IReadOnlyList<KvkDayScoreDto>? days, Func<int, string?>? themeKeyOfDay = null) =>
        (days ?? [])
            .Select((d, i) => (Dto: d, Day: d.Day is > 0 ? d.Day.Value : i + 1))
            .OrderBy(x => x.Day)
            .Select(x => Map(x.Dto, x.Day, themeKeyOfDay?.Invoke(x.Day)))
            .ToList();

    private static KvkDayVm Map(KvkDayScoreDto d, int day, string? themeKey)
    {
        var status = ParseStatus(d.Status);
        double? share = null;
        var outcome = KvkDayOutcome.None;
        if (d.KingdomScore is { } home && d.OpponentScore is { } opp && status != KvkDayStatus.Soon)
        {
            var sum = home + opp;
            share = sum > 0 ? (double)home / sum : null;
            // A day still being played has a live share but no result yet.
            if (status == KvkDayStatus.Ended)
            {
                outcome =
                    home > opp ? KvkDayOutcome.Win
                    : home < opp ? KvkDayOutcome.Loss
                    : KvkDayOutcome.Tie;
            }
        }

        return new KvkDayVm(
            day,
            RomanNumeral.Of(day),
            status,
            d.KingdomScore,
            d.OpponentScore,
            share,
            outcome,
            UtcTime.Iso(d.BeginTs),
            UtcTime.Iso(d.EndTs),
            themeKey
        );
    }

    /// <summary>"In Progress" / "Ended"; anything else (Upcoming, Not Started, missing) reads as available soon.</summary>
    private static KvkDayStatus ParseStatus(string? status)
    {
        var key = new string((status ?? "").Where(char.IsLetter).ToArray()).ToLowerInvariant();
        return key switch
        {
            "inprogress" or "live" or "active" => KvkDayStatus.InProgress,
            "ended" or "finished" or "complete" or "completed" => KvkDayStatus.Ended,
            _ => KvkDayStatus.Soon,
        };
    }
}

/// <summary>Builds the mirrored head-to-head rows from two kingdoms' stats.</summary>
public static class HeadToHead
{
    /// <summary>Every metric a head-to-head row can show: the numeric fields of <see cref="KingdomDto"/> the page knows how to name.</summary>
    private static readonly (string Key, Func<KingdomDto, long?> Get)[] Metrics =
    [
        ("active_players", k => k.ActivePlayers),
        ("gov_power", k => k.GovPower),
        ("kills", k => k.Kills),
        ("troop_power", k => k.TroopPower),
        ("migrant_score", k => k.MigrantScore),
        ("mystic_trial", k => k.MysticTrial),
    ];

    public static IReadOnlyList<string> MetricKeys { get; } = Metrics.Select(m => m.Key).ToList();

    /// <summary>
    /// A row is dropped when either side is null. Each fill is value over the larger value (0 when both are 0). <paramref name="metrics"/>
    /// (the <c>kvk.head_to_head_metrics</c> setting) picks and orders the rows; null shows the setting's default.
    /// </summary>
    public static IReadOnlyList<HeadToHeadRowVm> Build(KingdomDto? home, KingdomDto? opponent, IReadOnlyList<string>? metrics = null)
    {
        if (home is null || opponent is null)
            return [];

        var rows = new List<HeadToHeadRowVm>();
        foreach (var (key, get) in (metrics ?? KvkSettings.HeadToHeadMetrics.DefaultOf()).Select(k => Metrics.FirstOrDefault(m => m.Key == k)).Where(m => m.Key is not null))
        {
            if (get(home) is not { } h || get(opponent) is not { } o)
                continue;
            h = Math.Max(0, h);
            o = Math.Max(0, o);
            var max = Math.Max(h, o);
            rows.Add(new HeadToHeadRowVm(key, h, o, max == 0 ? 0 : (double)h / max, max == 0 ? 0 : (double)o / max));
        }

        return rows;
    }
}

/// <summary>The KvK page model. Scores are optional: when unpublished only the matchup is shown.</summary>
public sealed record KvkVm
{
    public int Kid { get; init; }
    public string? Name { get; init; }
    public int? OpponentKid { get; init; }
    public string? OpponentName { get; init; }
    public int? Season { get; init; }
    public string? Stage { get; init; }
    public bool Bye { get; init; }
    public int? PreviousSeason { get; init; }

    public bool ScoresAvailable { get; init; }

    /// <summary>NotFound when the scores are not published; any other non-Ok status is a real problem to explain.</summary>
    public MightPulseStatus ScoresStatus { get; init; } = MightPulseStatus.Ok;

    public long? HomeScore { get; init; }
    public long? OpponentScore { get; init; }
    public DateTimeOffset? UpdatedAt { get; init; }
    public IReadOnlyList<KvkDayVm> Days { get; init; } = [];
    public IReadOnlyList<HeadToHeadRowVm> HeadToHead { get; init; } = [];

    /// <summary>The one-sentence standing (S5-b); empty when the scores are not published, the kingdom has a bye or no day is known.</summary>
    public KvkVerdictVm Verdict { get; init; } = KvkVerdictVm.Empty;

    /// <summary>Set while the scores are still being fetched in the background: the page says so where the scores belong.</summary>
    public SecondaryFetching? ScoresFetching { get; init; }

    /// <summary>
    /// Set while a kingdom behind the head-to-head is still being fetched and the scores are not (one notice is enough; the
    /// page that fills in shows the next one).
    /// </summary>
    public SecondaryFetching? HeadToHeadFetching { get; init; }

    public bool HasInProgressDay => Days.Any(d => d.Status == KvkDayStatus.InProgress);

    /// <summary>The prep day a countdown points at: the live day's end, else the next day's start; null when neither has a time.</summary>
    public KvkCountdownVm? Countdown
    {
        get
        {
            var live = Days.FirstOrDefault(d => d.Status == KvkDayStatus.InProgress && d.EndIso is not null);
            if (live is not null)
                return new KvkCountdownVm(live.Day, live.Numeral, true, live.EndIso!);
            var next = Days.FirstOrDefault(d => d.Status == KvkDayStatus.Soon && d.BeginIso is not null);
            return next is null ? null : new KvkCountdownVm(next.Day, next.Numeral, false, next.BeginIso!);
        }
    }

    /// <summary>Prep days that have finished, and how many of them the home kingdom won.</summary>
    public int DaysEnded => Days.Count(d => d.Status == KvkDayStatus.Ended);

    public int DaysWon => Days.Count(d => d.Outcome == KvkDayOutcome.Win);

    public int DaysLost => Days.Count(d => d.Outcome == KvkDayOutcome.Loss);

    /// <summary>Home total minus opponent total; null without both.</summary>
    public long? Lead => HomeScore is { } h && OpponentScore is { } o ? h - o : null;

    /// <summary>The scores call is still being prepared upstream: the page should reload after its Retry-After.</summary>
    public bool ScoresPending => ScoresStatus == MightPulseStatus.Pending;

    /// <summary>Home share of the two totals, 0..1; null without both scores or when both are zero.</summary>
    public double? HomeShare => HomeScore is { } h && OpponentScore is { } o && h + o > 0 ? (double)h / (h + o) : null;
}

/// <summary>How soon a page showing a KvK should reload itself, for <c>&lt;meta name="retry-after"&gt;</c>.</summary>
public static class KvkRefresh
{
    /// <summary>
    /// The Retry-After seconds when the matchup or its scores are Pending, or (on a page that shows the head-to-head) a kingdom
    /// behind it is still being fetched; the <c>kvk.live_refresh_seconds</c> setting during a live day, otherwise null.
    /// </summary>
    public static int? Seconds(PageResult<KvkVm>? page, bool headToHeadShown = true, int? liveSeconds = null)
    {
        if (page is null)
            return null;
        if (page.Status == MightPulseStatus.Pending || page.Model is { ScoresPending: true })
            return page.RetryAfterSeconds;
        if (headToHeadShown && page.Model is { HeadToHeadFetching: { } fetching })
            return fetching.RetryAfterSeconds;
        return page.Model is { HasInProgressDay: true } ? liveSeconds ?? KvkSettings.LiveRefreshSeconds.DefaultOf() : null;
    }
}

/// <summary>The prep day a countdown points at: the live day's end, else the next day's start.</summary>
public sealed record KvkCountdownVm(int Day, string Numeral, bool Live, string Iso)
{
    /// <summary>The moment <see cref="Iso"/> names, as a UTC DateTime.</summary>
    public DateTime Target => DateTime.Parse(Iso, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);
}

public sealed record KvkMatchupRowVm(int Kid, string? Name, int? OpponentKid, string? OpponentName);

/// <summary>The season and stage of the matchup list, with the call's status and freshness.</summary>
public sealed record KvkSeasonVm(int? Season, string? Stage);

/// <summary>The matchup list page: the season (status and freshness) and one SQL-bounded page of pairings.</summary>
public sealed record KvkMatchupsPageResult(PageResult<KvkSeasonVm> Season, Paged<KvkMatchupRowVm> Rows);

/// <summary>What the empty state may say: the season's size and whether the kingdom is in the draw.</summary>
public sealed record KvkEmptyFacts(int? Season, string? Stage, long Pairings, bool KingdomInDraw);

/// <summary>View model for /kvk and /kvk/{kid}: <c>Page</c> is null on the kingdom form.</summary>
public sealed record KvkPageVm(
    int? Kid,
    PageResult<KvkVm>? Page,
    string? GoValue,
    bool GoInvalid,
    KvkEmptyFacts? Empty = null,
    IReadOnlyList<KvkMatchupRowVm>? LiveNow = null,
    WarBandVm? WarBand = null
) : Kingshot_Utils.Features.Entry.IRememberVisit
{
    public int? RememberKid => Page?.Model is null ? null : Kid;
    public (int Kid, string Tag)? RememberAlliance => null;
}

public sealed record KvkMatchupsViewVm(KvkMatchupsPageResult Data, string? FilterValue, bool FilterInvalid, int? FilterKid, int? HomeKid);
