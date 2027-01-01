using System.Globalization;
using Kingshot_Utils.Features.Intel.Targets;
using Kingshot_Utils.Features.Kvk.Dossier;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Transfers;

/// <summary>The transfers job's settings, read once for a tick.</summary>
public sealed record TransferOptions(
    bool Enabled,
    string Groups,
    int IndexHours,
    int LiveMinutes,
    int SettleDays,
    int BackfillMonths,
    int KeepMonths
)
{
    public static TransferOptions From(ISettings s) =>
        new(
            s.Current(TransferSettings.Enabled),
            s.Current(TransferSettings.Groups),
            s.Current(TransferSettings.IndexHours),
            s.Current(TransferSettings.LiveMinutes),
            s.Current(TransferSettings.SettleDays),
            s.Current(TransferSettings.BackfillMonths),
            s.Current(TransferSettings.KeepMonths)
        );
}

/// <summary>
/// When the job reads a group (kingdom feeds spec §4): every <c>transfers.live_minutes</c> while the transfer runs, once a day for
/// <c>transfers.settle_days</c> after it, then one final read and never again. A transfer that was over before that and was never read is
/// read only when it is one of the newest <c>transfers.backfill_months</c>.
/// </summary>
public static class TransferSchedule
{
    private static readonly TimeSpan SettlingEvery = TimeSpan.FromDays(1);

    private enum Phase
    {
        Idle,
        Live,
        Ended,
    }

    /// <summary>
    /// Whether the transfer has begun: its start time has passed, or without one it is flagged live or its end has passed.
    /// </summary>
    public static bool HasStarted(TransferWindow w, DateTime now) => w.StartsUtc is { } start ? now >= start : w.Live || now >= w.EndsUtc;

    /// <summary>A read made at or after the end plus the settle days is final.</summary>
    public static bool IsFinal(TransferWindow w, DateTime readUtc, int settleDays) =>
        w.EndsUtc is { } end && readUtc >= end.AddDays(settleDays);

    /// <summary>The groups to read now, live ones first, then by month (newest first) and number. <paramref name="kingdoms"/> null: all groups.</summary>
    public static IReadOnlyList<(string Month, TransferGroupRow Group)> Due(
        IReadOnlyList<TransferWindow> windows,
        DateTime now,
        TransferOptions o,
        IReadOnlySet<int>? kingdoms
    ) =>
        [
            .. from p in Pending(windows, now, o, kingdoms)
            let phase = PhaseOf(p.Window, now)
            where IsOld(p.Window, p.Group, phase, now, o)
            orderby phase == Phase.Live descending, p.Window.Month descending, p.Group.Group
            select (p.Window.Month, p.Group),
        ];

    /// <summary>
    /// When something is next due, never earlier than <paramref name="now"/>: the list of transfers (<paramref name="indexSeenUtc"/>
    /// plus the index hours, now when never read) or a group, at the first moment <see cref="Due"/> names one. A failed read's wait
    /// is not counted.
    /// </summary>
    public static DateTime NextDue(
        IReadOnlyList<TransferWindow> windows,
        DateTime? indexSeenUtc,
        DateTime now,
        TransferOptions o,
        IReadOnlySet<int>? kingdoms
    )
    {
        var index = indexSeenUtc?.AddHours(o.IndexHours) is { } at && at > now ? at : now;

        // The only moments at which a group can become due: a transfer starts, ends or is over, or a read grows old.
        var moments = new SortedSet<DateTime> { now };
        void Add(DateTime? moment)
        {
            if (moment is { } t && t > now && t < index)
                moments.Add(t);
        }

        foreach (var w in windows)
        {
            Add(w.StartsUtc);
            Add(w.EndsUtc);
            Add(w.EndsUtc?.AddDays(o.SettleDays));
            foreach (var g in w.Groups)
            {
                Add(g.ReadUtc?.AddMinutes(o.LiveMinutes));
                Add(g.ReadUtc?.Add(SettlingEvery));
            }
        }

        foreach (var t in moments)
        {
            if (t < index && Due(windows, t, o, kingdoms).Count > 0)
                return t;
        }

        return index;
    }

    /// <summary>The selected groups the job still reads, now or later: not final, and live or ended with a read to come.</summary>
    public static IReadOnlyList<(TransferWindow Window, TransferGroupRow Group)> Pending(
        IReadOnlyList<TransferWindow> windows,
        DateTime now,
        TransferOptions o,
        IReadOnlySet<int>? kingdoms
    )
    {
        var newest = Newest(windows, now, o);
        return
        [
            .. from w in windows
            let phase = PhaseOf(w, now)
            from g in w.Groups
            where Selected(g, kingdoms) && !IsRead(w, g, o) && WillRead(w, g, phase, now, o, newest)
            select (w, g),
        ];
    }

    /// <summary>
    /// True when the job has the final answer for this kingdom's group in that month, or will still read it: the page then never asks itself.
    /// </summary>
    public static bool Covers(
        IReadOnlyList<TransferWindow> windows,
        string month,
        int kid,
        DateTime now,
        TransferOptions o,
        IReadOnlySet<int>? kingdoms
    )
    {
        if (windows.FirstOrDefault(w => w.Month == month) is not { } window)
            return false;
        var phase = PhaseOf(window, now);
        var newest = Newest(windows, now, o);
        return window.Groups.Any(g =>
            kid >= g.FirstKid
            && kid <= g.LastKid
            && (IsRead(window, g, o) || Selected(g, kingdoms) && WillRead(window, g, phase, now, o, newest))
        );
    }

    /// <summary>How long after a failed read of one of this transfer's groups the job asks again.</summary>
    public static TimeSpan RetryAfter(TransferWindow w, DateTime now, TransferOptions o) =>
        PhaseOf(w, now) == Phase.Live ? TimeSpan.FromMinutes(o.LiveMinutes) : SettlingEvery;

    /// <summary>The first month that is kept, as <c>2026-01</c>; null when everything is kept.</summary>
    public static string? PurgeBefore(DateTime now, int keepMonths) =>
        keepMonths <= 0 ? null : now.AddMonths(-keepMonths).ToString("yyyy-MM", CultureInfo.InvariantCulture);

    /// <summary>With both times known they alone say whether it runs: the stored flag can be hours old.</summary>
    private static Phase PhaseOf(TransferWindow w, DateTime now)
    {
        if (now < w.StartsUtc)
            return Phase.Idle; // not started
        if (now >= w.EndsUtc)
            return Phase.Ended;
        return (w.StartsUtc is not null && w.EndsUtc is not null) || w.Live ? Phase.Live : Phase.Idle;
    }

    private static HashSet<string> Newest(IReadOnlyList<TransferWindow> windows, DateTime now, TransferOptions o) =>
        [
            .. windows
                .Where(w => w.Groups.Count > 0 && PhaseOf(w, now) == Phase.Ended)
                .Select(w => w.Month)
                .OrderDescending(StringComparer.Ordinal)
                .Take(o.BackfillMonths),
        ];

    private static bool Selected(TransferGroupRow g, IReadOnlySet<int>? kingdoms) =>
        kingdoms is null || kingdoms.Any(k => k >= g.FirstKid && k <= g.LastKid);

    private static bool IsRead(TransferWindow w, TransferGroupRow g, TransferOptions o) =>
        g.ReadUtc is { } read && IsFinal(w, read, o.SettleDays);

    /// <summary>Whether the job still reads a selected group whose answer is not final.</summary>
    private static bool WillRead(
        TransferWindow w,
        TransferGroupRow g,
        Phase phase,
        DateTime now,
        TransferOptions o,
        HashSet<string> newest
    ) =>
        phase == Phase.Live
        || phase == Phase.Ended && (g.ReadUtc is not null || !IsFinal(w, now, o.SettleDays) || newest.Contains(w.Month));

    private static bool IsOld(TransferWindow w, TransferGroupRow g, Phase phase, DateTime now, TransferOptions o) =>
        g.ReadUtc is not { } read
        || (
            phase == Phase.Live
                ? now - read >= TimeSpan.FromMinutes(o.LiveMinutes)
                : IsFinal(w, now, o.SettleDays) || now - read >= SettlingEvery
        );
}

/// <summary>The kingdoms whose groups <c>transfers.groups</c> selects; null = every group.</summary>
public sealed class TransferKingdoms(ISiteSettingsService site, IServiceScopeFactory scopes, TargetStore targets)
{
    public async Task<IReadOnlySet<int>?> SelectedAsync(TransferOptions o, CancellationToken ct)
    {
        if (o.Groups == TransferSettings.GroupsAll)
            return null;

        var kingdoms = new HashSet<int>();
        var home = (await site.GetAsync(ct).ConfigureAwait(false)).HomeKingdomId;
        if (home is { } own)
            kingdoms.Add(own);
        if (o.Groups != TransferSettings.GroupsTracked)
            return kingdoms;

        if (home is { } kid)
        {
            using var scope = scopes.CreateScope();
            if (await scope.ServiceProvider.GetRequiredService<IKvkOpponent>().ForAsync(kid, ct).ConfigureAwait(false) is { } opponent)
                kingdoms.Add(opponent.OpponentKid);
        }

        foreach (var tracked in await targets.TrackedAsync(TargetKind.Kingdom, ct).ConfigureAwait(false))
        {
            if (tracked.Kid is { } followed)
                kingdoms.Add(followed);
        }

        return kingdoms;
    }
}
