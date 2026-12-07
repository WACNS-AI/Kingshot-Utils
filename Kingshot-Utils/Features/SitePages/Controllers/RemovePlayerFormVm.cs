namespace Kingshot_Utils.Features.SitePages.Controllers;

/// <summary>The form a tracked player uses to ask to be removed. Invalid fields come back flagged; values are kept.</summary>
public sealed record RemovePlayerFormVm(
    string? GovernorId = null,
    string? Contact = null,
    string? Reason = null,
    bool Sent = false,
    bool Done = false,
    bool GovernorIdInvalid = false,
    bool ReasonInvalid = false,
    bool ContactInvalid = false
);
