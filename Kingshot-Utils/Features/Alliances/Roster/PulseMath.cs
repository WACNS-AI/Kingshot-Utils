using Kingshot_Utils.Features.History;

namespace Kingshot_Utils.Features.Alliances.Roster;

/// <summary>One member as the pulse strip sees them: who, and the stored power series (oldest first, null values allowed).</summary>
public sealed record PulseMember(string GovernorId, string? Name, string? AvatarUrl, IReadOnlyList<Point> Series);

/// <summary>A gainer on the movers tile.</summary>
public sealed record PulseMover(string GovernorId, string? Name, string? AvatarUrl, long Change);

/// <summary>A member who barely moved, for the stalling tile's avatars.</summary>
public sealed record PulseStaller(string GovernorId, string? Name, string? AvatarUrl);

/// <summary>
/// The member half of the pulse strip. <see cref="Enough"/> is false when fewer than the configured number of days are stored: the strip then says
/// "Pulse appears after {n} days of history" and shows no tiles.
/// </summary>
public sealed record PulseMembers(bool Enough, int StoredDays, IReadOnlyList<PulseMover> Movers, int StallCount, IReadOnlyList<PulseStaller> Stallers);

/// <summary>Movers and stalling (fix plan §3.6), pure so it is tested without a database. A member with no baseline is neither a mover nor stalling: no data is not zero.</summary>
public static class PulseMath
{
    /// <param name="stallAvatars">How many stalling avatars the tile draws.</param>
    public static PulseMembers Compute(
        IReadOnlyList<PulseMember> members,
        DateOnly today,
        int windowDays,
        decimal stallPercent,
        int minDays,
        int moversShown,
        int stallAvatars,
        int toleranceDays
    )
    {
        var from = today.AddDays(-windowDays);
        // The days stored in the window: the richest member series says how much history there is.
        var storedDays = members.Count == 0 ? 0 : members.Max(m => m.Series.Count(p => p.Value is not null && p.Day > from && p.Day <= today));
        if (storedDays < minDays)
            return new PulseMembers(false, storedDays, [], 0, []);

        var moves = new List<(PulseMember Member, long Change, double Pct, int Days)>();
        foreach (var m in members)
        {
            var baseline = HistoryMath.Baseline(m.Series, today, windowDays, toleranceDays);
            var change = HistoryMath.Change(m.Series, today, windowDays, toleranceDays);
            if (baseline?.Value is not { } b || b <= 0 || change is not { } c)
                continue;
            var days = m.Series.Count(p => p.Value is not null && p.Day > from && p.Day <= today);
            moves.Add((m, c, Math.Abs(c) * 100.0 / b, days));
        }

        var movers = moves
            .Where(x => x.Change > 0)
            .OrderByDescending(x => x.Change)
            .ThenBy(x => x.Member.GovernorId.Length)
            .ThenBy(x => x.Member.GovernorId, StringComparer.Ordinal)
            .Take(moversShown)
            .Select(x => new PulseMover(x.Member.GovernorId, x.Member.Name, x.Member.AvatarUrl, x.Change))
            .ToList();

        var stalling = moves
            .Where(x => x.Days >= minDays && x.Pct < (double)stallPercent)
            .OrderBy(x => x.Pct)
            .ThenBy(x => x.Member.GovernorId.Length)
            .ThenBy(x => x.Member.GovernorId, StringComparer.Ordinal)
            .ToList();

        return new PulseMembers(
            true,
            storedDays,
            movers,
            stalling.Count,
            stalling.Take(stallAvatars).Select(x => new PulseStaller(x.Member.GovernorId, x.Member.Name, x.Member.AvatarUrl)).ToList()
        );
    }

    /// <summary>The change as a percent of its baseline; null without a usable baseline.</summary>
    public static double? Percent(long? change, long? baseline) => change is { } c && baseline is > 0 ? Math.Round(c * 100.0 / baseline.Value, 2) : null;
}
