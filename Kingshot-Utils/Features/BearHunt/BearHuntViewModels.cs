using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Admin;
using Kingshot_Utils.Features.BearHunt;
using Kingshot_Utils.Paging;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Features.BearHunt;

/// <param name="Rules">The owner's thresholds, shown next to each list so members know what it means.</param>
/// <param name="Window">How many latest hunts the report looks at.</param>
/// <param name="Hunts">Every hunt, newest first, one page (SQL).</param>
/// <param name="Attendance">Per-player aggregates over the window, one page (sliced in memory).</param>
public sealed record BearHuntPageVm(
    BearHuntReport Report,
    BearHuntRules Rules,
    int Window,
    string? Intro,
    bool CanManage,
    Paged<HuntSummary> Hunts,
    Paged<PlayerAttendance> Attendance,
    Paged<UnreliablePlayer> Unreliable,
    Paged<PromotionCandidate> Promotion
)
{
    /// <summary>When the next hunt is (the next stored hunt, else the next calendar event named like a bear hunt); null when none is scheduled.</summary>
    public DateTime? NextHuntUtc { get; init; }
}

public sealed record BearHuntHuntVm(Hunt Hunt, HuntSummary Summary, Paged<HuntEntry> Entries, string Sort, bool CanManage);
