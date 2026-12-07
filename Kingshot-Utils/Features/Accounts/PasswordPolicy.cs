namespace Kingshot_Utils.Features.Accounts;

public enum PasswordProblem
{
    None,
    TooShort,
    TooLong,
    Common,
    SameAsEmail,
}

/// <summary>The strength rule: a length range, not on the common-password list, not the email. No composition rules.</summary>
public static class PasswordPolicy
{
    public const int MaxLength = 128;

    public static PasswordProblem Check(string? password, string? email, int minLength)
    {
        if (string.IsNullOrEmpty(password) || password.Length < minLength)
            return PasswordProblem.TooShort;
        if (password.Length > MaxLength)
            return PasswordProblem.TooLong;
        if (CommonPasswords.Contains(password))
            return PasswordProblem.Common;
        if (email is not null)
        {
            var typed = password.Trim();
            if (string.Equals(typed, email, StringComparison.OrdinalIgnoreCase) || string.Equals(typed, EmailAddress.LocalPart(email), StringComparison.OrdinalIgnoreCase))
                return PasswordProblem.SameAsEmail;
        }

        return PasswordProblem.None;
    }
}
