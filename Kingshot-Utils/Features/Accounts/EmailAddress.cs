namespace Kingshot_Utils.Features.Accounts;

/// <summary>The address a person signs in with: trimmed, lower-cased, and shaped like an address. Nothing here proves the mailbox exists.</summary>
public static class EmailAddress
{
    public const int MaxLength = 254;
    private const int MaxLocalLength = 64;
    private const string Forbidden = "<>(),;:\"\\[]";

    /// <summary>The normalized address, or null when the text is not a usable address.</summary>
    public static string? Normalize(string? raw)
    {
        var email = raw?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(email) || email.Length > MaxLength)
            return null;
        if (email.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || Forbidden.Contains(c)))
            return null;

        var at = email.IndexOf('@');
        if (at < 1 || at != email.LastIndexOf('@') || at > MaxLocalLength)
            return null;
        var local = email[..at];
        var domain = email[(at + 1)..];
        if (local.StartsWith('.') || local.EndsWith('.') || local.Contains(".."))
            return null;
        if (!domain.Contains('.') || domain.StartsWith('.') || domain.EndsWith('.') || domain.StartsWith('-') || domain.Contains(".."))
            return null;
        return email;
    }

    /// <summary>The part before the "@" of a normalized address.</summary>
    public static string LocalPart(string email) => email[..email.IndexOf('@')];
}
