using System.Globalization;

namespace Kingshot_Utils.Features.Events;

/// <summary>One hour of the picker: its start in the viewer's zone, and the UTC hour bit it sets.</summary>
/// <param name="UtcHour">The UTC hour that contains the cell's start: the number the form posts (bit h of the stored mask).</param>
/// <param name="Local">The cell's start in the viewer's zone ("20", or "20:30" in a zone with a half-hour offset).</param>
/// <param name="Utc">The UTC hour for the small label ("17Z").</param>
/// <param name="InstantIso">The cell's start instant (UTC, ISO 8601), for the script and for tests.</param>
public sealed record GridCell(int UtcHour, string Local, string Utc, string InstantIso, DateTime LocalStart);

/// <param name="Label">The block's span in the viewer's zone ("00-04").</param>
public sealed record GridBlock(string Label, IReadOnlyList<GridCell> Cells);

/// <summary>A quick-pick chip. <see cref="Start"/> and <see cref="End"/> are local hours; the script turns them into cells in the browser's zone.</summary>
public sealed record PresetChip(string Id, string Label, int Start, int End, IReadOnlyList<int> LocalHours);

/// <summary>The availability picker as the page draws it.</summary>
/// <param name="ZoneId">The zone the server drew the grid in (the account's, else UTC).</param>
/// <param name="KeepZone">A signed-in member's grid stays in their account zone (the script does not redraw it), so the one-tap summary and the picker agree.</param>
/// <param name="StartIso">The event's start (UTC, ISO 8601); the script uses it to find the browser's local midnight.</param>
public sealed record AvailabilityGridVm(string ZoneId, string StartIso, int GroupHours, IReadOnlyList<GridBlock> Blocks, IReadOnlyList<PresetChip> Chips, bool KeepZone = false);

/// <summary>
/// Maps the 24 hours of the event's local day to the UTC hours the form stores. Pure and unit-tested: the grid starts at the
/// viewer's local midnight of the event's local date, so each cell's start instant is one hour after the one before (DST-correct)
/// and the cell sets the UTC hour that contains it. Storage (bit h of the mask = UTC hour h) and the lineup builder do not change.
/// </summary>
public static class AvailabilityGrid
{
    public static TimeZoneInfo ZoneOrUtc(string? id)
    {
        if (!string.IsNullOrWhiteSpace(id) && TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone))
            return zone;
        return TimeZoneInfo.Utc;
    }

    /// <summary>The instant of local midnight on the event's local date.</summary>
    public static DateTime LocalMidnightUtc(DateTime eventStartUtc, TimeZoneInfo zone)
    {
        var start = DateTime.SpecifyKind(eventStartUtc, DateTimeKind.Utc);
        var midnight = TimeZoneInfo.ConvertTimeFromUtc(start, zone).Date;
        // A day that begins in a DST gap (the clock skips midnight) starts at the first valid hour.
        while (zone.IsInvalidTime(midnight))
            midnight = midnight.AddHours(1);
        return DateTime.SpecifyKind(TimeZoneInfo.ConvertTimeToUtc(midnight, zone), DateTimeKind.Utc);
    }

    public static IReadOnlyList<GridCell> Cells(DateTime eventStartUtc, TimeZoneInfo zone)
    {
        var first = LocalMidnightUtc(eventStartUtc, zone);
        var cells = new List<GridCell>(24);
        for (var k = 0; k < 24; k++)
        {
            var instant = first.AddHours(k);
            var local = TimeZoneInfo.ConvertTimeFromUtc(instant, zone);
            cells.Add(new GridCell(instant.Hour, Clock(local), instant.Hour.ToString("00", CultureInfo.InvariantCulture) + "Z", UtcTime.Iso(instant), local));
        }

        return cells;
    }

    /// <summary>The cells in blocks of <paramref name="groupHours"/> (must divide 24; anything else gives blocks of 4).</summary>
    public static IReadOnlyList<GridBlock> Blocks(IReadOnlyList<GridCell> cells, int groupHours)
    {
        if (groupHours < 1 || 24 % groupHours != 0)
            groupHours = 4;
        var blocks = new List<GridBlock>();
        for (var i = 0; i < cells.Count; i += groupHours)
        {
            var part = cells.Skip(i).Take(groupHours).ToList();
            blocks.Add(new GridBlock(Clock(part[0].LocalStart) + "-" + Clock(part[^1].LocalStart.AddHours(1)), part));
        }

        return blocks;
    }

    /// <summary>The hours as spans in the viewer's zone ("18-23, 02-04"): runs of neighbouring cells; empty when none is set.</summary>
    public static string Summarize(IEnumerable<int> utcHours, IReadOnlyList<GridCell> cells)
    {
        var set = utcHours.ToHashSet();
        var spans = new List<string>();
        var k = 0;
        while (k < cells.Count)
        {
            if (!set.Contains(cells[k].UtcHour))
            {
                k++;
                continue;
            }

            var from = k;
            while (k + 1 < cells.Count && set.Contains(cells[k + 1].UtcHour))
                k++;
            spans.Add(Clock(cells[from].LocalStart) + "-" + Clock(cells[k].LocalStart.AddHours(1)));
            k++;
        }

        return string.Join(", ", spans);
    }

    private static string Clock(DateTime local) =>
        local.Minute == 0 ? local.Hour.ToString("00", CultureInfo.InvariantCulture) : local.ToString("HH:mm", CultureInfo.InvariantCulture);

    /// <summary>The UTC hours a preset sets for a viewer whose grid is <paramref name="cells"/>: the cells whose local start hour is in the preset.</summary>
    public static IReadOnlyList<int> UtcHoursOf(AvailabilityPreset preset, IReadOnlyList<GridCell> cells)
    {
        var local = preset.LocalHours().ToHashSet();
        return cells.Where(c => local.Contains(c.LocalStart.Hour)).Select(c => c.UtcHour).ToList();
    }
}
