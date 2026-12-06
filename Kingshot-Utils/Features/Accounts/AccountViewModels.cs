using Kingshot_Utils.Features.Plans;
using Kingshot_Utils.Paging;

namespace Kingshot_Utils.Features.Accounts;

public sealed record SignInModel(IReadOnlyList<string> Providers, string ReturnUrl, string? Error);

public sealed record EmailInUseModel(string Attempted, IReadOnlyList<string> ExistingProviders, IReadOnlyList<string> EnabledProviders);

public sealed record AccountModel(
    UserAccount User,
    IReadOnlyList<string> AddableProviders,
    string? Done,
    string? Error,
    Plan Plan,
    DateTime? PlanEndsUtc,
    (int Kid, string? Tag)? Home = null,
    int? SiteHomeKid = null,
    GovernorLink? Player = null
)
{
    /// <summary>The ID the player just tried to link that another account holds (offered as a claim).</summary>
    public string? HeldId { get; init; }

    /// <summary>Claims are switched on and the owner's contact governor is set.</summary>
    public bool ClaimsOpen { get; init; }

    /// <summary>The owner's governor ID, to message in-game about a claim.</summary>
    public string? ContactGovernorId { get; init; }

    /// <summary>The page of the account's own claims shown on the account page.</summary>
    public Paged<GovernorClaim> ClaimsPage { get; init; } = new([], 1, 1, 0);

    public IReadOnlyList<GovernorClaim> Claims => ClaimsPage.Items;

    /// <summary>When the site owner last viewed this account, to tell the person (null: never, or the notice is switched off).</summary>
    public DateTime? ViewedByOwnerUtc { get; init; }

    /// <summary>Approved claims that recently took this account's player.</summary>
    public IReadOnlyList<GovernorClaim> MovedAway { get; init; } = [];
}

/// <summary>The claim form for <see cref="GovernorId"/>. <see cref="Error"/> is a whitelisted code from the last try.</summary>
public sealed record ClaimPageModel(string GovernorId, string ContactGovernorId, int MaxKb, string? Error);
