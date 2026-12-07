namespace Kingshot_Utils.Features.Schedule;

/// <summary>The IANA zone ids this server knows, for the recurrence editor's searchable list.</summary>
public static class ScheduleZones
{
    private static readonly Lazy<IReadOnlyList<string>> All_ = new(Load);

    public static IReadOnlyList<string> Ids => All_.Value;

    private static IReadOnlyList<string> Load()
    {
        var ids = new HashSet<string>(StringComparer.Ordinal) { Recurrence.Utc };
        foreach (var zone in TimeZoneInfo.GetSystemTimeZones())
        {
            // Linux lists IANA ids; Windows lists its own names, which convert.
            if (zone.Id.Contains('/'))
                ids.Add(zone.Id);
            else if (TimeZoneInfo.TryConvertWindowsIdToIanaId(zone.Id, out var iana))
                ids.Add(iana);
        }

        return ids.Order(StringComparer.Ordinal).ToList();
    }

    /// <summary>True for an id the server can resolve (and that looks like an IANA id, so a Windows name is refused).</summary>
    public static bool IsKnown(string? id) =>
        Me.UserLocaleStore.IsValidTimeZone(id?.Trim()) && (id!.Trim() == Recurrence.Utc || id.Contains('/')) && TimeZoneInfo.TryFindSystemTimeZoneById(id.Trim(), out _);
}
