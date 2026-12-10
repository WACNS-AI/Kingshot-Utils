using Kingshot_Utils.Features.Mood;

namespace Kingshot_Utils.Features.Kvk;

/// <summary>Where a kingdom's KvK stands, as the war band shows it. <see cref="None"/> means the page has no war band (a bye, or no pairing).</summary>
public enum WarBandPhase
{
    None,
    Draw,
    Prep,
    Battle,
    Result,
}

/// <summary>
/// The war band of <c>/kvk/{kid}</c> (spec S5-b2, fix plan §3.5): the phase, which prep day is current, whether it is live, the next
/// or current countdown target, and the day tally when the season is over. Pure data: the view makes the words.
/// </summary>
/// <param name="Phase">The phase now.</param>
/// <param name="Day">The prep day the phase bar marks: the live day, else the last day that ended; null before any day ends.</param>
/// <param name="DayCount">How many prep days the bar draws (at least one).</param>
/// <param name="Live">A prep day is in progress, or the battle is on.</param>
/// <param name="CountdownIso">UTC ISO time the countdown runs to (end of the live day, or the next day's start); null when unknown.</param>
/// <param name="CountdownLive">True when the countdown ends a live day (the label says "ends in"), false when it counts to a start.</param>
/// <param name="NextDay">The next prep day that has not started, when the countdown is to a start; null otherwise.</param>
/// <param name="DaysWon">Prep days won and lost, for the result line (set on <see cref="WarBandPhase.Result"/>).</param>
/// <param name="DaysLost">See <see cref="DaysWon"/>.</param>
public sealed record WarBandVm(
    WarBandPhase Phase,
    int? Day,
    int DayCount,
    bool Live,
    string? CountdownIso,
    bool CountdownLive,
    int? NextDay,
    int DaysWon,
    int DaysLost
)
{
    /// <summary>The page mood this war band asks for: prep while a prep day is live, battle during the battle; null otherwise.</summary>
    public MoodId? Mood =>
        Phase switch
        {
            WarBandPhase.Prep when Live => MoodId.Prep,
            WarBandPhase.Battle => MoodId.Battle,
            _ => null,
        };

    /// <summary>The phase bar's current step: draw is 0, prep day n is n, battle follows the last prep day and result follows battle.</summary>
    public int StepIndex =>
        Phase switch
        {
            WarBandPhase.Draw => 0,
            WarBandPhase.Prep => Day ?? 1,
            WarBandPhase.Battle => DayCount + 1,
            WarBandPhase.Result => DayCount + 2,
            _ => 0,
        };

    /// <summary>The number of phase bar steps: draw, the prep days, battle, result.</summary>
    public int StepCount => DayCount + 3;

    /// <summary>The countdown's target as a UTC time; null when there is no countdown.</summary>
    public DateTime? CountdownUtc =>
        CountdownIso is null ? null : DateTime.Parse(CountdownIso, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal);
}

public static class KvkWarBand
{
    /// <summary>
    /// Works the war band out from the page's model. <paramref name="battleStages"/> are the site's <c>kvk.battle_stages</c> (any case). A
    /// bye, or a page with no opponent, has no war band. Order: battle, then a live prep day, then between prep days (counts to the next
    /// start), then the season's result once every prep day has ended, else the draw (no day has started).
    /// </summary>
    public static WarBandVm? Build(KvkVm vm, IReadOnlyList<string> battleStages)
    {
        if (vm.Bye || vm.OpponentKid is null)
            return null;

        var days = vm.Days;
        var dayCount = Math.Max(1, days.Count);
        var stages = battleStages.Select(s => s.Trim()).Where(s => s.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var (won, lost) = (vm.DaysWon, vm.DaysLost);

        if (vm.Stage is { } stage && stages.Contains(stage.Trim()))
        {
            return new WarBandVm(WarBandPhase.Battle, null, dayCount, true, null, false, null, won, lost);
        }

        if (days.FirstOrDefault(d => d.Status == KvkDayStatus.InProgress) is { } live)
            return new WarBandVm(WarBandPhase.Prep, live.Day, dayCount, true, live.EndIso, true, null, won, lost);

        var next = days.FirstOrDefault(d => d.Status == KvkDayStatus.Soon);
        var lastEnded = days.Where(d => d.Status == KvkDayStatus.Ended).Select(d => (int?)d.Day).Max();
        if (days.Count > 0 && next is null)
            return new WarBandVm(WarBandPhase.Result, lastEnded, dayCount, false, null, false, null, won, lost);

        if (lastEnded is { } endedDay)
            return new WarBandVm(WarBandPhase.Prep, endedDay, dayCount, false, next?.BeginIso, false, next?.Day, won, lost);

        return new WarBandVm(WarBandPhase.Draw, null, dayCount, false, next?.BeginIso, false, next?.Day, won, lost);
    }
}
