using System.Globalization;
using System.Text;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Events;

/// <summary>One troop type's counts per tier in the tier grid. <see cref="ByTier"/>[t] counts tier t (index 0 unused).</summary>
public sealed record TierGridRow(string TroopType, IReadOnlyList<int> ByTier, int NoTier);

/// <summary>Owner views of an event's sign-ups. Pure functions, so they are unit-tested without a database.</summary>
public static class SignupReports
{
    /// <summary>How many members are available in each UTC hour (index = hour).</summary>
    public static int[] Heatmap(IEnumerable<Signup> signups)
    {
        var counts = new int[24];
        foreach (var s in signups)
            for (var h = 0; h < 24; h++)
                if (s.AvailableAt(h))
                    counts[h]++;
        return counts;
    }

    /// <summary>Troop type × tier counts (configured types first, then any other type found on a sign-up); members who gave no troop type are counted under "" (shown as "—").</summary>
    public static IReadOnlyList<TierGridRow> TierGrid(IEnumerable<Signup> signups, int maxTier, IReadOnlyList<string>? troopTypes = null)
    {
        var rows = new List<TierGridRow>();
        var list = signups.ToList();
        // The configured types first, then any type still on a sign-up (one removed from the setting later), then "no type".
        var configured = troopTypes ?? EventSettings.TroopTypes.DefaultOf();
        var extra = list.Select(s => s.TroopType ?? "").Where(t => t != "" && !configured.Contains(t)).Distinct().Order(StringComparer.Ordinal);
        foreach (var type in configured.Concat(extra).Append(""))
        {
            var mine = list.Where(s => (s.TroopType ?? "") == type).ToList();
            if (mine.Count == 0)
                continue;
            var byTier = new int[maxTier + 1];
            var none = 0;
            foreach (var s in mine)
            {
                if (s.TroopTier is { } t && t >= 1 && t <= maxTier)
                    byTier[t]++;
                else
                    none++;
            }

            rows.Add(new TierGridRow(type, byTier, none));
        }

        return rows;
    }

    /// <summary>
    /// RFC 4180 CSV with a header row. Text cells that start with = + - @ are prefixed with ' so a spreadsheet never runs
    /// them as formulas.
    /// </summary>
    public static string Csv(IEnumerable<Signup> signups, IReadOnlyList<string> header)
    {
        var sb = new StringBuilder();
        sb.AppendJoin(',', header.Select(Cell)).Append("\r\n");
        var inv = CultureInfo.InvariantCulture;
        foreach (var s in signups)
        {
            string[] cells =
            [
                s.GovernorId,
                s.Nickname ?? "",
                s.AllianceTag ?? "",
                s.Kid?.ToString(inv) ?? "",
                s.Power?.ToString(inv) ?? "",
                s.Verified ? "yes" : "no",
                s.Availability is null ? "" : string.Join(' ', s.Hours.Select(h => h.ToString("00", inv))),
                s.TroopType ?? "",
                s.TroopTier?.ToString(inv) ?? "",
                s.Truegold?.ToString(inv) ?? "",
                s.Note ?? "",
                s.Attendance ?? "",
                s.CreatedUtc.ToString("yyyy-MM-dd HH:mm", inv),
                s.State == SignupState.Waitlist ? "waitlist" : "in",
            ];
            sb.AppendJoin(',', cells.Select(Cell)).Append("\r\n");
        }

        return sb.ToString();
    }

    private static string Cell(string value)
    {
        if (
            value.Length > 0
            && value[0] is '=' or '+' or '-' or '@'
            && !long.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _)
        )
            value = "'" + value;
        return value.IndexOfAny([',', '"', '\r', '\n']) >= 0 ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;
    }

    /// <summary>
    /// Plain text to paste in the alliance chat: the event, its UTC start, the count, then one line per member, strongest
    /// first. <paramref name="countLine"/> is the localized "N signed up" line; <paramref name="noName"/> stands in for a
    /// missing name.
    /// </summary>
    public static string ChatSummary(
        string title,
        DateTime startsUtc,
        string countLine,
        IEnumerable<Signup> signups,
        string noName,
        string? link
    )
    {
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.Append(title).Append(" · ").Append(startsUtc.ToString("yyyy-MM-dd HH:mm", inv)).Append(" UTC\n");
        sb.Append(countLine).Append('\n');
        var i = 0;
        foreach (var s in signups)
        {
            i++;
            sb.Append(i.ToString(inv)).Append(". ").Append(s.Nickname ?? noName);
            if (s.Power is { } p)
                sb.Append(" · ").Append(Compact(p));
            if (s.TroopType is not null || s.TroopTier is not null)
                sb.Append(" · ").Append(s.TroopType ?? "").Append(s.TroopTier is { } t ? " T" + t.ToString(inv) : "");
            sb.Append('\n');
        }

        if (link is not null)
            sb.Append(link).Append('\n');
        return sb.ToString().TrimEnd('\n');
    }

    /// <summary>"12.3M", invariant (chat text is read in any language, and digits stay Latin like the game's).</summary>
    public static string Compact(long value)
    {
        var inv = CultureInfo.InvariantCulture;
        return Math.Abs(value) switch
        {
            >= 1_000_000_000 => (value / 1e9).ToString("0.#", inv) + "B",
            >= 1_000_000 => (value / 1e6).ToString("0.#", inv) + "M",
            >= 1_000 => (value / 1e3).ToString("0.#", inv) + "K",
            _ => value.ToString(inv),
        };
    }
}
