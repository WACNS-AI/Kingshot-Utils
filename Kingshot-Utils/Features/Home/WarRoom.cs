using System.Globalization;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Features.Kvk;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Home;

public enum WarRoomMode
{
    KvkPrep,
    NextEvent,
    Quiet,
}

/// <summary>One countdown tile. <see cref="UntilUtc"/> null reads as "None scheduled".</summary>
public sealed record CountdownTileVm(string LabelKey, string? LabelArg, string? Name, DateTime? UntilUtc, bool IsDailyReset);

public sealed record WarRoomVm(
    WarRoomMode Mode,
    int? Day,
    int? DayCount,
    string? NextName,
    string SubKey,
    IReadOnlyList<string> SubArgs,
    string? LeadKey,
    IReadOnlyList<string> LeadArgs,
    IReadOnlyList<CountdownTileVm> Tiles
);

/// <summary>
/// The War Room's rules, from the <c>home.war_room.*</c> settings: which situation wins (<see cref="ModeOrder"/>: kvk, event, quiet), the order of the three
/// tiles (<see cref="TileOrder"/>: reset, next, then) and how soon a coming KvK day may take the third tile (<see cref="KvkSoonHours"/>, 0 = no limit).
/// </summary>
public sealed record WarRoomOptions(IReadOnlyList<string> ModeOrder, IReadOnlyList<string> TileOrder, int KvkSoonHours)
{
    public static WarRoomOptions From(ISettings? settings) =>
        new(
            settings.ValueOf(HomeSettings.WarRoomModeOrder),
            settings.ValueOf(HomeSettings.WarRoomTileOrder),
            settings.ValueOf(HomeSettings.WarRoomKvkSoonHours)
        );
}

/// <summary>The War Room card on Home: what the kingdom is doing now and three countdowns. Pure; the caller supplies the clock.</summary>
public static class WarRoomBuilder
{
    public static WarRoomVm Build(int kid, KvkVm? kvk, GameCalendarVm? calendar, IReadOnlyList<EventItemVm> apiEvents, DateTime nowUtc, WarRoomOptions? options = null)
    {
        options ??= WarRoomOptions.From(null);
        var kidText = kid.ToString(CultureInfo.InvariantCulture);

        var calendarFuture = (calendar?.Items ?? [])
            .Where(i => i.StartsUtc > nowUtc)
            .Select(i => new Upcoming(i.Name, i.StartsUtc))
            .OrderBy(u => u.Utc)
            .ThenBy(u => u.Name, StringComparer.Ordinal)
            .ToList();

        var apiFuture = apiEvents
            .Select(e => new Upcoming(e.Name, UpcomingEvents.Parse(e.BeginIso)?.UtcDateTime ?? DateTime.MinValue))
            .Where(u => u.Utc > nowUtc)
            .OrderBy(u => u.Utc)
            .ThenBy(u => u.Name, StringComparer.Ordinal)
            .ToList();

        var allFuture = calendarFuture.Concat(apiFuture).OrderBy(u => u.Utc).ToList();
        var soonest = allFuture.FirstOrDefault();
        var tileTwoEvent = soonest;

        var inProgress = kvk?.Days.FirstOrDefault(d => d.Status == KvkDayStatus.InProgress);
        var mode = WarRoomMode.Quiet;
        foreach (var candidate in options.ModeOrder)
        {
            var found =
                candidate == "kvk" && inProgress is not null ? WarRoomMode.KvkPrep
                : candidate == "event" && soonest is not null ? WarRoomMode.NextEvent
                : (WarRoomMode?)null;
            if (found is { } picked)
            {
                mode = picked;
                break;
            }
        }

        var hasMatchup = kvk is { Bye: false, OpponentKid: not null };
        string subKey;
        IReadOnlyList<string> subArgs;
        if (hasMatchup)
        {
            subKey = "HomeKc.Sub.Matchup";
            subArgs = [kidText, kvk!.OpponentKid!.Value.ToString(CultureInfo.InvariantCulture)];
        }
        else if (kvk is { Bye: true })
        {
            subKey = "HomeKc.Sub.Bye";
            subArgs = [kidText];
        }
        else
        {
            subKey = "HomeKc.Sub.Kingdom";
            subArgs = [kidText];
        }

        string? leadKey = null;
        IReadOnlyList<string> leadArgs = [];
        var wins = hasMatchup ? kvk!.DaysWon : 0;
        var losses = hasMatchup ? kvk!.Days.Count(d => d.Outcome == KvkDayOutcome.Loss) : 0;
        if (wins + losses > 0)
        {
            var winsText = wins.ToString(CultureInfo.InvariantCulture);
            var lossesText = losses.ToString(CultureInfo.InvariantCulture);
            if (wins > losses)
            {
                leadKey = "HomeKc.Sub.Leading";
                leadArgs = [winsText, lossesText];
            }
            else if (wins < losses)
            {
                leadKey = "HomeKc.Sub.Behind";
                leadArgs = [winsText, lossesText];
            }
            else
            {
                leadKey = "HomeKc.Sub.Level";
                leadArgs = [winsText];
            }
        }

        var resetTile = new CountdownTileVm("HomeKc.Tile.Reset", null, null, calendar?.NextResetUtc, true);
        var nextTile = new CountdownTileVm("HomeKc.Tile.NextEvent", null, tileTwoEvent?.Name, tileTwoEvent?.Utc, false);

        var kvkSoon = (kvk?.Days ?? [])
            .Where(d => d.Status == KvkDayStatus.Soon)
            .Select(d => new SoonDay(d, UpcomingEvents.Parse(d.BeginIso)?.UtcDateTime ?? DateTime.MinValue))
            .Where(s => s.Utc > nowUtc && (options.KvkSoonHours == 0 || s.Utc - nowUtc <= TimeSpan.FromHours(options.KvkSoonHours)))
            .OrderBy(s => s.Utc)
            .FirstOrDefault();

        CountdownTileVm thirdTile;
        if (kvkSoon is not null)
        {
            thirdTile = new CountdownTileVm("HomeKc.Tile.KvkDay", kvkSoon.Day.Numeral, null, kvkSoon.Utc, false);
        }
        else
        {
            var then = allFuture.FirstOrDefault(u => tileTwoEvent is null || u.Name != tileTwoEvent.Name || u.Utc != tileTwoEvent.Utc);
            thirdTile = new CountdownTileVm("HomeKc.Tile.Then", null, then?.Name, then?.Utc, false);
        }

        return new WarRoomVm(
            mode,
            mode == WarRoomMode.KvkPrep ? inProgress!.Day : null,
            mode == WarRoomMode.KvkPrep ? kvk!.Days.Count : null,
            mode == WarRoomMode.NextEvent ? soonest!.Name : null,
            subKey,
            subArgs,
            leadKey,
            leadArgs,
            options.TileOrder.Select(t => t switch { "reset" => resetTile, "next" => nextTile, _ => thirdTile }).ToList()
        );
    }

    private sealed record Upcoming(string Name, DateTime Utc);

    private sealed record SoonDay(KvkDayVm Day, DateTime Utc);
}
