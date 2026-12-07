using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Paging;

namespace Kingshot_Utils.Features.Schedule;

/// <summary>A mapping as typed in admin.</summary>
public sealed class ScheduleMappingForm
{
    public string? MatchKind { get; set; } = "exact";
    public string? Pattern { get; set; }
    public string? Category { get; set; }
    public long? EventTypeId { get; set; }
    public bool CreateEvent { get; set; } = true;
    public bool CreateHunt { get; set; }
    public int? LeadMinutes { get; set; }
    public bool Enabled { get; set; } = true;

    public static ScheduleMappingForm From(ScheduleMapping m) =>
        new()
        {
            MatchKind = KindName(m.MatchKind),
            Pattern = m.Pattern,
            Category = m.Category,
            EventTypeId = m.EventTypeId,
            CreateEvent = m.CreateEvent,
            CreateHunt = m.CreateHunt,
            LeadMinutes = m.LeadMinutes,
            Enabled = m.Enabled,
        };

    public static string KindName(MappingMatchKind k) =>
        k switch
        {
            MappingMatchKind.Contains => "contains",
            MappingMatchKind.Regex => "regex",
            _ => "exact",
        };

    public static MappingMatchKind? ParseKind(string? name) =>
        name switch
        {
            "exact" => MappingMatchKind.Exact,
            "contains" => MappingMatchKind.Contains,
            "regex" => MappingMatchKind.Regex,
            _ => null,
        };
}

/// <summary>The outcome of the "Test" box: the name typed, and the mapping it matches (null: none).</summary>
public sealed record MappingTestResult(string Name, string? Category, ScheduleMapping? Match);

/// <param name="Editing">The mapping the form edits, or null when it adds one.</param>
/// <param name="Errors">Codes of <c>Admin.ScheduleMapping.Error.{code}</c>.</param>
public sealed record AdminScheduleMappingVm(
    IReadOnlyList<ScheduleMapping> Mappings,
    IReadOnlyList<EventType> Types,
    Paged<UnmappedEvent> Unmapped,
    long? Editing,
    ScheduleMappingForm Form,
    IReadOnlyList<string> Errors,
    string? Done,
    MappingTestResult? Test
)
{
    public string TypeName(long id, System.Globalization.CultureInfo culture) => Types.FirstOrDefault(t => t.Id == id)?.Name(culture) ?? "—";
}
