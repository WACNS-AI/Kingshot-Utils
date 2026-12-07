using System.Globalization;
using System.Text.RegularExpressions;
using Kingshot_Utils.Admin;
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
    public int? RepeatEveryDays { get; set; }
    public bool WaitlistEnabled { get; set; }
    public int? WaitlistMax { get; set; }

    /// <summary>The first start of the repeat rule, UTC, as <c>yyyy-MM-ddTHH:mm</c> (datetime-local).</summary>
    public string? RepeatFirst { get; set; }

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
            WaitlistEnabled = t.WaitlistEnabled,
            WaitlistMax = t.WaitlistMax,
            RepeatEveryDays = t.Repeat?.EveryDays,
            RepeatFirst = t.Repeat?.FirstUtc.ToString("yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture),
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
            WaitlistEnabled = true,
            WaitlistMax = 20,
        };
}

/// <param name="Id">The type being edited, or null for the "add" form.</param>
public sealed record AdminEventTypeEditVm(long? Id, EventTypeForm Form, IReadOnlyList<CultureInfo> Cultures, IReadOnlyList<string> Errors);

public sealed record AdminEventTypesVm(IReadOnlyList<EventType> Types, IReadOnlyList<CultureInfo> Cultures, string? Done, string? Error);
