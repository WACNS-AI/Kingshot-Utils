using System.Globalization;
using Kingshot_Utils.Features.Kvk;
using Kingshot_Utils.Models;
using Microsoft.Extensions.Localization;

namespace Kingshot_Utils.Features.Home;

/// <summary>
/// The chronicle band on Home, built from what the dashboard already loaded until snapshots supply real history:
/// the latest ended prep-day results, the current matchup, then the next events.
/// </summary>
public static class HomeChronicle
{
    public const int MaxResults = 2;
    public const int MaxEvents = 2;

    public static IReadOnlyList<ChronicleItem> Build(int kid, KvkVm? kvk, IReadOnlyList<EventItemVm> upcoming, IStringLocalizer l)
    {
        var id = kid.ToString(CultureInfo.InvariantCulture);
        var kvkHref = $"/kvk/{id}";
        var items = new List<ChronicleItem>();

        if (kvk is not null)
        {
            // Only ended days have a result; a day being played is never reported as won or lost.
            foreach (var day in kvk.Days
                         .Where(d => d.Status == KvkDayStatus.Ended && d.Outcome != KvkDayOutcome.None)
                         .OrderByDescending(d => d.Day)
                         .Take(MaxResults))
            {
                var (key, kind) = day.Outcome switch
                {
                    KvkDayOutcome.Win => ("Home.Chronicle.DayWon", ChronicleKind.Win),
                    KvkDayOutcome.Loss => ("Home.Chronicle.DayLost", ChronicleKind.Loss),
                    _ => ("Home.Chronicle.DayTied", ChronicleKind.Info),
                };
                items.Add(new ChronicleItem(l[key, day.Numeral].Value, kind, kvkHref, Utc(day.EndIso)));
            }

            if (!kvk.Bye && kvk.OpponentKid is { } opp)
            {
                items.Add(new ChronicleItem(l["Home.Chronicle.Matchup", opp.ToString(CultureInfo.InvariantCulture)].Value,
                    ChronicleKind.Info, kvkHref));
            }
        }

        foreach (var e in upcoming.Take(MaxEvents))
        {
            items.Add(new ChronicleItem(l["Home.Chronicle.Next", e.Name].Value, ChronicleKind.Info, $"/events/{id}", Utc(e.BeginIso)));
        }

        return items;
    }

    private static DateTime? Utc(string? iso) => UpcomingEvents.Parse(iso)?.UtcDateTime;
}
