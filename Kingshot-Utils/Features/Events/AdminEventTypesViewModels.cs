using System.Globalization;
using System.Text.RegularExpressions;
using Kingshot_Utils.Admin;
using Kingshot_Utils.Features.Schedule;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Localization;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Features.Events;

/// <summary>An event type as typed in admin. Names and descriptions arrive as <c>name.{culture}</c> / <c>description.{culture}</c>.</summary>
public sealed class EventTypeForm
{
    public string? Slug { get; set; }
    public Dictionary<string, string?> Name { get; set; } = new();
    public Dictionary<string, string?> Description { get; set; } = new();
    public bool Enabled { get; set; }
    public int? SortOrder { get; set; }
    public bool HasTeams { get; set; }
    public int? Teams { get; set; }
    public int? RowsPerTeam { get; set; }
    public int? RowSize { get; set; }
    public int? MaxSignups { get; set; }
    public int? DeadlineMinutes { get; set; }
    public int? DurationMinutes { get; set; }
    public bool AskAvailability { get; set; }
    public bool AskTroopType { get; set; }
    public bool AskTroopTier { get; set; }
    public int? TroopTierMax { get; set; }
    public bool AskTruegold { get; set; }
    public int? TruegoldMax { get; set; }
    public bool AskNote { get; set; }
    /// <summary>"none", "every_n_days", "weekly" or "monthly".</summary>
    public string? RepeatKind { get; set; }
    public bool WaitlistEnabled { get; set; }
    public int? WaitlistMax { get; set; }

    /// <summary>Every N days, weeks or months, by the kind.</summary>
    public int? RepeatEvery { get; set; }

    /// <summary>Weekly: the weekdays, as <see cref="DayOfWeek"/> numbers (0 = Sunday).</summary>
    public List<int> RepeatDays { get; set; } = [];

    /// <summary>Monthly: 1-28, or 0 for the last day.</summary>
    public int? RepeatDayOfMonth { get; set; }

    /// <summary>Wall-clock start time in <see cref="RepeatZone"/>, <c>HH:mm</c>.</summary>
    public string? RepeatTime { get; set; }

    /// <summary>IANA zone id; UTC when empty.</summary>
    public string? RepeatZone { get; set; }

    /// <summary>First possible date, <c>yyyy-MM-dd</c>.</summary>
    public string? RepeatStart { get; set; }

    /// <summary>Last possible date, <c>yyyy-MM-dd</c>; empty for never.</summary>
    public string? RepeatEnd { get; set; }

    public static EventTypeForm From(EventType t) =>
        new()
        {
            Slug = t.Slug,
            Name = t.Names.ToDictionary(kv => kv.Key, kv => (string?)kv.Value),
            Description = t.Descriptions.ToDictionary(kv => kv.Key, kv => (string?)kv.Value),
            Enabled = t.Enabled,
            SortOrder = t.SortOrder,
            HasTeams = t.HasTeams,
            Teams = t.Teams,
            RowsPerTeam = t.RowsPerTeam,
            RowSize = t.RowSize,
            MaxSignups = t.MaxSignups,
            DeadlineMinutes = t.DeadlineMinutes,
            DurationMinutes = t.DurationMinutes,
            AskAvailability = t.AskAvailability,
            AskTroopType = t.AskTroopType,
            AskTroopTier = t.AskTroopTier,
            TroopTierMax = t.TroopTierMax,
            AskTruegold = t.AskTruegold,
            TruegoldMax = t.TruegoldMax,
            AskNote = t.AskNote,
            RepeatKind = RecurrenceForm.KindName(t.Recurrence?.Kind),
            RepeatEvery = t.Recurrence?.Every,
            RepeatDays = t.Recurrence?.Weekdays.Select(d => (int)d).ToList() ?? [],
            RepeatDayOfMonth = t.Recurrence?.DayOfMonth,
            RepeatTime = t.Recurrence?.LocalTime.ToString("HH:mm", CultureInfo.InvariantCulture),
            RepeatZone = t.Recurrence?.ZoneId ?? Recurrence.Utc,
            RepeatStart = t.Recurrence?.StartDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            RepeatEnd = t.Recurrence?.EndDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            WaitlistEnabled = t.WaitlistEnabled,
            WaitlistMax = t.WaitlistMax,
        };

    public static EventTypeForm New() =>
        new()
        {
            Enabled = true,
            SortOrder = 100,
            Teams = 1,
            RowsPerTeam = 1,
            RowSize = 5,
            MaxSignups = 0,
            DeadlineMinutes = 60,
            DurationMinutes = 60,
            TroopTierMax = 10,
            TruegoldMax = 10,
            AskNote = true,
            RepeatKind = "none",
            RepeatEvery = 1,
            RepeatZone = Recurrence.Utc,
            WaitlistEnabled = true,
            WaitlistMax = 20,
        };
}

/// <param name="Id">The type being edited, or null for the "add" form.</param>
public sealed record AdminEventTypeEditVm(long? Id, EventTypeForm Form, IReadOnlyList<CultureInfo> Cultures, IReadOnlyList<string> Errors)
{
    /// <summary>The next starts of the rule in the form, when "Preview" was pressed; null otherwise.</summary>
    public RecurrencePreview? Preview { get; init; }
}

/// <summary>The next starts of a recurrence, each as a UTC instant and in the rule's own zone, plus the summary sentence's parts.</summary>
public sealed record RecurrencePreview(Recurrence Rule, IReadOnlyList<DateTime> Starts);

public sealed record AdminEventTypesVm(IReadOnlyList<EventType> Types, IReadOnlyList<CultureInfo> Cultures, string? Done, string? Error);
