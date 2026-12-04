namespace Kingshot_Utils.Features.AdminSite;

public enum LoginOutcome
{
    None,
    WrongPassword,
    LockedOut,
}

public sealed record LoginViewModel(bool IsConfigured, LoginOutcome Outcome, string? ReturnUrl);
