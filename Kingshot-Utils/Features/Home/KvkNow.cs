using System.Globalization;
using Kingshot_Utils.Features.Kvk;
using Kingshot_Utils.MightPulse;

namespace Kingshot_Utils.Features.Home;

/// <summary>What the "KvK now" card says (S9 section 4.4). <see cref="Hidden"/> draws nothing.</summary>
public enum KvkNowState
{
    /// <summary>No current season, or the last prep day ended longer ago than <c>home.kvk.show_days_after</c> days.</summary>
    Hidden,

    /// <summary>A matchup with published scores: totals, split bar, verdict and day pills.</summary>
    Scores,

    /// <summary>The kingdom has a bye this KvK.</summary>
    Bye,

    /// <summary>The matchup is known but the scores are not published (or not stored yet).</summary>
    ScoresNotPublished,

    /// <summary>The site holds no KvK copy for this kingdom (it does not collect it automatically).</summary>
    NoCopy,

    /// <summary>The section could not be built or the stored scores are broken: one line.</summary>
    Failed,
}

/// <summary>The KvK-now card: the stored matchup of my kingdom and whether a prep day is live. <see cref="ShowVerdict"/> follows the <c>insights.verdicts</c> gate.</summary>
public sealed record KvkNowVm(KvkNowState State, int Kid, KvkVm? Kvk, bool Live, bool ShowVerdict, DateTimeOffset? DataTime)
{
    public static KvkNowVm Hidden(int kid) => new(KvkNowState.Hidden, kid, null, false, true, null);
}

/// <summary>Decides whether Home shows the KvK-now card and in which state. Pure: the caller supplies the clock and the rule.</summary>
public static class KvkNowBuilder
{
    /// <param name="result">The stored KvK copy of the kingdom (a stored-only read); null when the read itself failed.</param>
    /// <param name="showDaysAfter">How many days after the last prep day ended the card stays (<c>home.kvk.show_days_after</c>).</param>
    public static KvkNowVm Build(PageResult<KvkVm>? result, int kid, DateTimeOffset now, int showDaysAfter, bool showVerdict)
    {
        if (result is null)
            return new KvkNowVm(KvkNowState.Failed, kid, null, false, showVerdict, null);

        if (result.Model is not { } kvk)
        {
            // A stored-only miss means we do not collect this kingdom; the matchup call saying "not found" means there is no season to show.
            if (result.ErrorCode == StoredOnly.Code)
                return new KvkNowVm(KvkNowState.NoCopy, kid, null, false, showVerdict, null);
            return result.Status == MightPulseStatus.NotFound
                ? KvkNowVm.Hidden(kid)
                : new KvkNowVm(KvkNowState.Failed, kid, null, false, showVerdict, null);
        }

        var dataTime = kvk.UpdatedAt ?? result.DataTime;
        if (kvk.Bye)
            return new KvkNowVm(KvkNowState.Bye, kid, kvk, false, showVerdict, dataTime);

        // A stored copy keeps the day statuses of its last read: a day that copy calls live or coming but whose end time has passed has ended,
        // so a copy nobody refreshed does not keep the card "Live" (and the page reloading itself) after the season.
        kvk = SettleDays(kvk, now);
        var live = kvk.HasInProgressDay;
        if (kvk.Days.Count > 0 && !InWindow(kvk, now, showDaysAfter))
            return KvkNowVm.Hidden(kid);

        if (kvk.ScoresAvailable)
            return new KvkNowVm(KvkNowState.Scores, kid, kvk, live, showVerdict, dataTime);
        // Scores that are not published, or not in the stored copy yet (a stored-only miss), read the same to a visitor: not there yet.
        return kvk.ScoresStatus is MightPulseStatus.NotFound or MightPulseStatus.Unavailable
            ? new KvkNowVm(KvkNowState.ScoresNotPublished, kid, kvk, false, showVerdict, dataTime)
            : new KvkNowVm(KvkNowState.Failed, kid, kvk, false, showVerdict, dataTime);
    }

    /// <summary>The copy with every live or coming day whose end time is past marked ended; the same instance when nothing changes.</summary>
    private static KvkVm SettleDays(KvkVm kvk, DateTimeOffset now)
    {
        if (!kvk.Days.Any(d => d.Status != KvkDayStatus.Ended && EndOf(d) is { } end && end <= now))
            return kvk;
        return kvk with
        {
            Days = kvk.Days.Select(d => d.Status != KvkDayStatus.Ended && EndOf(d) is { } end && end <= now ? d with { Status = KvkDayStatus.Ended } : d).ToList(),
        };
    }

    private static DateTimeOffset? EndOf(KvkDayVm day) =>
        day.EndIso is { } iso
        && DateTimeOffset.TryParse(iso, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var end)
            ? end
            : null;

    /// <summary>Any day live or soon, or every day ended and the last one less than <paramref name="showDaysAfter"/> days ago.</summary>
    private static bool InWindow(KvkVm kvk, DateTimeOffset now, int showDaysAfter)
    {
        if (kvk.Days.Any(d => d.Status is KvkDayStatus.InProgress or KvkDayStatus.Soon))
            return true;
        DateTimeOffset? lastEnd = null;
        foreach (var day in kvk.Days)
        {
            if (EndOf(day) is { } end && (lastEnd is null || end > lastEnd))
                lastEnd = end;
        }

        // Without an end time to measure from, the card stays (the day pills still tell the result).
        return lastEnd is not { } last || now - last < TimeSpan.FromDays(showDaysAfter);
    }
}
