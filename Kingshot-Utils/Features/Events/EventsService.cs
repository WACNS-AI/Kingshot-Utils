using Kingshot_Utils.MightPulse;

namespace Kingshot_Utils.Features.Events;

/// <summary>One event. <c>When</c> is the API display string, shown only when the Unix times are missing.</summary>
public sealed record EventVm(string Name, string? When, string? BeginIso, string? EndIso);

public sealed record EventCategoryVm(string Name, IReadOnlyList<EventVm> Events);

public sealed record EventsVm(int Kid, string? Date, int Count, IReadOnlyList<EventCategoryVm> Categories);

/// <summary>View model for /events and /events/{kid}: <c>Page</c> is null on the kingdom form.</summary>
public sealed record EventsPageVm(int? Kid, PageResult<EventsVm>? Page, string? GoValue, bool GoInvalid);

/// <summary>A kingdom's events by category. Times are UTC ISO-8601 with Z, from begin_ts / end_ts (Unix seconds).</summary>
public sealed class EventsService(IMightPulseClient client)
{
    public async Task<PageResult<EventsVm>> GetAsync(int kid, CancellationToken ct)
    {
        var result = await client.GetEventsAsync(kid, ct: ct);
        return PageResult.From(
            result,
            dto =>
            {
                var categories = (dto.Categories ?? [])
                    .Select(c => new EventCategoryVm(
                        c.Name ?? "",
                        (c.Events ?? [])
                            .Where(e => !string.IsNullOrWhiteSpace(e.Name))
                            .Select(e => new EventVm(e.Name!, e.When, UtcTime.Iso(e.BeginTs), UtcTime.Iso(e.EndTs)))
                            .ToList()
                    ))
                    .Where(c => c.Events.Count > 0)
                    .ToList();
                return new EventsVm(kid, dto.Date, dto.Count ?? categories.Sum(c => c.Events.Count), categories);
            }
        );
    }
}
