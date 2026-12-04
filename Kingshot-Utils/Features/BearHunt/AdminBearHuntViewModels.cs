using System.Globalization;
using System.Text;
using Kingshot_Utils.Admin;
using Kingshot_Utils.Features.BearHunt;
using Kingshot_Utils.Diagnostics;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Features.BearHunt;

/// <summary>Every Bear Hunt setting as typed on Admin → Bear Hunt.</summary>
public sealed class BearHuntSettingsForm
{
    public int? BearHuntRecentHunts { get; set; }
    public int? BearHuntTopCount { get; set; }
    public int? BearHuntMinHunts { get; set; }
    public int? BearHuntFrontRows { get; set; }
    public int? BearHuntUnreliableBelowPercent { get; set; }
    public int? BearHuntPromotionAttendancePercent { get; set; }
    public int? BearHuntPromotionGrowthPercent { get; set; }
    public int? BearHuntImportMaxRows { get; set; }
    public int? BearHuntImportMaxKb { get; set; }
    public string? BearHuntIntro { get; set; }

    public static BearHuntSettingsForm From(SiteSettings s) =>
        new()
        {
            BearHuntRecentHunts = s.BearHuntRecentHunts,
            BearHuntTopCount = s.BearHuntTopCount,
            BearHuntMinHunts = s.BearHuntMinHunts,
            BearHuntFrontRows = s.BearHuntFrontRows,
            BearHuntUnreliableBelowPercent = s.BearHuntUnreliableBelowPercent,
            BearHuntPromotionAttendancePercent = s.BearHuntPromotionAttendancePercent,
            BearHuntPromotionGrowthPercent = s.BearHuntPromotionGrowthPercent,
            BearHuntImportMaxRows = s.BearHuntImportMaxRows,
            BearHuntImportMaxKb = s.BearHuntImportMaxKb,
            BearHuntIntro = s.BearHuntIntro,
        };

    /// <summary>Field name → (min, max) for every number on the form.</summary>
    public static readonly IReadOnlyDictionary<string, (int Min, int Max)> Ranges = new Dictionary<string, (int, int)>
    {
        [nameof(BearHuntRecentHunts)] = (1, 100),
        [nameof(BearHuntTopCount)] = (1, 100),
        [nameof(BearHuntMinHunts)] = (1, 50),
        [nameof(BearHuntFrontRows)] = (1, 20),
        [nameof(BearHuntUnreliableBelowPercent)] = (0, 100),
        [nameof(BearHuntPromotionAttendancePercent)] = (0, 100),
        [nameof(BearHuntPromotionGrowthPercent)] = (0, 1000),
        [nameof(BearHuntImportMaxRows)] = (10, 5000),
        [nameof(BearHuntImportMaxKb)] = (16, 10240),
    };

    public int? Value(string name) => (int?)typeof(BearHuntSettingsForm).GetProperty(name)!.GetValue(this);
}

/// <summary>One line of the hunt page's results form.</summary>
public sealed class EntryForm
{
    public long Id { get; set; }
    public bool Expected { get; set; }

    /// <summary>"yes", "no" or empty (not marked).</summary>
    public string? Joined { get; set; }

    public string? Damage { get; set; }
    public string? Rank { get; set; }
    public string? Row { get; set; }
}

/// <summary>An event the owner can start a hunt from.</summary>
public sealed record HuntSourceEvent(EventInstance Event, string TypeName, long Signups);

public sealed record AdminBearHuntVm(
    BearHuntSettingsForm Form,
    IReadOnlyList<HuntSummary> Hunts,
    IReadOnlyList<HuntSourceEvent> Events,
    IReadOnlyList<string> Errors,
    string? Done
);

public sealed record AdminHuntVm(
    Hunt Hunt,
    HuntSummary Summary,
    IReadOnlyList<HuntEntry> Entries,
    string? EventName,
    IReadOnlyList<string> Errors,
    IReadOnlyList<string> BadLines,
    string? Done
);

/// <param name="Data">The parsed grid as CSV, carried by the preview form so the file is not uploaded again.</param>
public sealed record AdminImportVm(
    Hunt Hunt,
    string? Data,
    IReadOnlyList<string> Columns,
    ImportMapping? Mapping,
    IReadOnlyList<ImportRow> Rows,
    string? Error
);

/// <summary>The import's column choices as posted; an empty choice means "not imported".</summary>
public sealed class ImportMappingForm
{
    public int? Name { get; set; }
    public int? GovernorId { get; set; }
    public int? Damage { get; set; }
    public int? Rank { get; set; }
    public int? Row { get; set; }
    public int? Joined { get; set; }
    public bool HeaderRow { get; set; }

    public ImportMapping ToMapping() => new(Name, GovernorId, Damage, Rank, Row, Joined, HeaderRow);
}
