namespace Kingshot_Utils.Features.Events;

/// <summary>
/// The Events hub at /events. The flags say which tiles the visitor may see; <c>GoValue</c> and <c>GoInvalid</c>
/// re-open the "another kingdom" form with the rejected input.
/// </summary>
public sealed record EventsHubVm(int? HomeKid, bool SignupsAllowed, bool BearHuntAllowed, long OpenSignups, long HuntCount, string? GoValue, bool GoInvalid);
