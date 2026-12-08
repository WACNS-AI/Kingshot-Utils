using System.Globalization;
using System.Text;
using Kingshot_Utils.Admin;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Features.Events;

/// <summary>The event settings as typed in admin.</summary>
public sealed class EventSettingsForm
{
    public GiftRedeemAudience WhoMay { get; set; }
    public string? AllianceTags { get; set; }
    public int? CreateAheadHours { get; set; }
    public int? ReminderMinutes { get; set; }
    public int? CalendarDays { get; set; }
    public string? DailyReset { get; set; }
    public bool Recaptcha { get; set; }
    public string? Intro { get; set; }
    public int? ReliabilityMinEvents { get; set; }

    public static EventSettingsForm From(SiteSettings s) =>
        new()
        {
            WhoMay = s.EventSignupWhoMay,
            AllianceTags = string.Join(", ", s.EventAllianceTags),
            CreateAheadHours = s.EventCreateAheadHours,
            ReminderMinutes = s.EventReminderMinutes,
            CalendarDays = s.EventCalendarDays,
            DailyReset = s.GameDailyResetUtc,
            Recaptcha = s.EventSignupRecaptcha,
            Intro = s.EventSignupsIntro,
            ReliabilityMinEvents = s.EventReliabilityMinEvents,
        };
}

/// <summary>One event in the owner's list.</summary>
public sealed record AdminEventRow(EventInstance Event, EventType? Type, long Count, long Waiting = 0);

public sealed record AdminEventsVm(
    EventSettingsForm Form,
    IReadOnlyList<EventType> Types,
    IReadOnlyList<AdminEventRow> Events,
    IReadOnlyList<string> Errors,
    string? Done
);

/// <param name="Reliability">Joined / no-show counts per governor ID, only for members at or above the owner's threshold.</param>
public sealed record AdminEventVm(
    EventInstance Event,
    EventType Type,
    IReadOnlyList<Signup> Signups,
    int[] Heatmap,
    IReadOnlyList<TierGridRow> TierGrid,
    string ChatSummary,
    string PageUrl,
    IReadOnlyDictionary<string, Reliability> Reliability,
    IReadOnlyList<string> Errors,
    string? Done,
    LineupVm? Lineup = null,
    IReadOnlyList<Signup>? Waitlist = null
);

public sealed record AdminSignupEditVm(EventInstance Event, EventType Type, Signup Signup, bool Invalid);
