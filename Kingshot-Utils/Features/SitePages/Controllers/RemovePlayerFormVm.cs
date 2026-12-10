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
    bool ContactInvalid = false,
    PrivateLinkVm? Link = null
);

/// <summary>The private link shown once after a request: <see cref="Path"/> is <c>/privacy/removal/{token}</c> (the token is not kept anywhere else); <see cref="Done"/> when the verified holder was removed at once.</summary>
public sealed record PrivateLinkVm(string Path, bool Done);

/// <summary>What the private status page shows: dates, the status, the owner's note and what was deleted (a store and a count), never a name.</summary>
public sealed record RemovalStatusVm(
    string Status,
    DateTime CreatedUtc,
    DateTime? DecidedUtc,
    string? Note,
    IReadOnlyList<KeyValuePair<string, int>> Cleared,
    int ReviewTargetDays
);

public static class RemovalStatusPage
{
    public const string Prefix = "/privacy/removal/";

    public static string PathFor(string token) => Prefix + token;
}
