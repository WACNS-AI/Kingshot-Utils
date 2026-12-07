using Kingshot_Utils.Features.Plans;
using Kingshot_Utils.Paging;

namespace Kingshot_Utils.Features.Accounts;

public sealed record SignInModel(IReadOnlyList<string> Providers, string ReturnUrl, string? Error)
{
    /// <summary>The email and password block; null while that sign-in is switched off.</summary>
    public PasswordFormModel? Password { get; init; }
}

/// <summary>The email and password forms of the sign-in page. The error codes are whitelisted words the page turns into a message.</summary>
public sealed record PasswordFormModel(int MinLength, bool SignUpEnabled)
{
    /// <summary>The email typed into the sign-in form, put back after a refusal. Never goes into a URL.</summary>
    public string? Email { get; init; }

    /// <summary>invalid, ip or banned.</summary>
    public string? SignInError { get; init; }

    /// <summary>invalid, name, taken, weak, mismatch or ip.</summary>
    public string? SignUpError { get; init; }

    public string? SignUpName { get; init; }
    public string? SignUpEmail { get; init; }
}

/// <summary>The set-password form. The token is the one in the page's own address.</summary>
public sealed record SetPasswordModel(string Token, string Email, int MinLength)
{
    /// <summary>weak.TooShort, weak.Common and so on, or mismatch.</summary>
    public string? Error { get; init; }

    public bool Done { get; init; }
}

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

    /// <summary>Who the site sees this account as (link, verification, role). Null only in tests that build the model by hand.</summary>
    public Me.MeContext? Me { get; init; }

    public bool MeIsOfficer { get; init; }

    /// <summary>The IANA time zone saved for the account (null: none yet, the site default applies).</summary>
    public string? SavedTimeZone { get; init; }

    /// <summary><c>me.device_hint.enabled</c>.</summary>
    public bool DeviceHintEnabled { get; init; }

    /// <summary>The page of the account's own claims shown on the account page.</summary>
    public Paged<GovernorClaim> ClaimsPage { get; init; } = new([], 1, 1, 0);

    public IReadOnlyList<GovernorClaim> Claims => ClaimsPage.Items;

    /// <summary>When the site owner last viewed this account, to tell the person (null: never, or the notice is switched off).</summary>
    public DateTime? ViewedByOwnerUtc { get; init; }

    /// <summary>Approved claims that recently took this account's player.</summary>
    public IReadOnlyList<GovernorClaim> MovedAway { get; init; } = [];

    /// <summary>The account's email sign-in, or null when it has none.</summary>
    public PasswordStatus? Password { get; init; }

    /// <summary>The shortest password the site accepts (for the form's hint).</summary>
    public int PasswordMinLength { get; init; } = 12;
}

/// <summary>The claim form for <see cref="GovernorId"/>. <see cref="Error"/> is a whitelisted code from the last try.</summary>
public sealed record ClaimPageModel(string GovernorId, string ContactGovernorId, int MaxKb, string? Error);
