using System.Globalization;
using Kingshot_Utils.Features.Kvk;
using Kingshot_Utils.Models;
using Microsoft.Extensions.Localization;

namespace Kingshot_Utils.Features.Home;

/// <summary>
/// The chronicle band on Home, built from what the dashboard already loaded until snapshots supply real history:
/// the latest ended prep-day results, then the current matchup. It records what has happened, so upcoming events
/// stay in their own list and never appear here.
/// </summary>
public static class HomeChronicle
{
    public const int MaxResults = 2;

    public static IReadOnlyList<ChronicleItem> Build(int kid, KvkVm? kvk, IStringLocalizer l)
    {
        var id = kid.ToString(CultureInfo.InvariantCulture);
        var kvkHref = $"/kvk/{id}";
        var items = new List<ChronicleItem>();

        if (kvk is not null)
        {
            // Only ended days have a result; a day being played is never reported as won or lost.
            foreach (
                var day in kvk
                    .Days.Where(d => d.Status == KvkDayStatus.Ended && d.Outcome != KvkDayOutcome.None)
                    .OrderByDescending(d => d.Day)
                    .Take(MaxResults)
            )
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
                items.Add(
                    new ChronicleItem(
                        l["Home.Chronicle.Matchup", opp.ToString(CultureInfo.InvariantCulture)].Value,
                        ChronicleKind.Info,
                        kvkHref
                    )
                );
            }
        }

        return items;
    }

    private static DateTime? Utc(string? iso) => UpcomingEvents.Parse(iso)?.UtcDateTime;
}
