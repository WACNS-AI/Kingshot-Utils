namespace Kingshot_Utils.Admin;

/// <summary>
/// Startup check of <c>Admin:InitialPassword</c>. Outside Development a password that is shorter than
/// <see cref="AdminCredentialService.MinPasswordLength"/> or still the example placeholder ("change-me…") stops the
/// app with a clear message; in Development it is only a warning. An unset password is fine (sign-in is then off
/// until a stored hash exists). The password itself is never logged or put in the message.
/// </summary>
public static class AdminPasswordGuard
{
    public const string PlaceholderPrefix = "change-me";

    public static void Check(string? initialPassword, bool isDevelopment, ILogger logger)
    {
        if (string.IsNullOrEmpty(initialPassword))
            return;

        var tooShort = initialPassword.Length < AdminCredentialService.MinPasswordLength;
        var placeholder = initialPassword.StartsWith(PlaceholderPrefix, StringComparison.OrdinalIgnoreCase);
        if (!tooShort && !placeholder)
            return;

        var reason = tooShort
            ? $"is shorter than {AdminCredentialService.MinPasswordLength} characters"
            : $"still starts with \"{PlaceholderPrefix}\" (the example value)";
        var message =
            $"Admin:InitialPassword {reason}. Set a password of at least {AdminCredentialService.MinPasswordLength} "
            + "characters (environment variable Admin__InitialPassword, or ADMIN_INITIAL_PASSWORD in .env for Docker Compose).";

        if (!isDevelopment)
            throw new InvalidOperationException(message);
        logger.LogWarning("{Message} Allowed in Development only.", message);
    }
}
