using System.Security.Cryptography;
using System.Text;
using Dapper;
using Kingshot_Utils.Data;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using MySqlConnector;

namespace Kingshot_Utils.Features.Accounts;

public enum PasswordSignInStatus
{
    Success,

    /// <summary>No account with that email, or one still waiting for its first password.</summary>
    Unknown,
    WrongPassword,

    /// <summary>The account is locked after too many wrong passwords. The page shows the same message as for a wrong password.</summary>
    Locked,
    Banned,
}

/// <param name="UserId">The account the email belongs to, when there is one (for the audit row; never shown to the visitor).</param>
public sealed record PasswordSignInResult(PasswordSignInStatus Status, UserAccount? User, long? UserId);

public enum CreateAccountStatus
{
    Created,
    InvalidEmail,
    InvalidName,
    EmailTaken,
    NoSuchAccount,
    AlreadyHasEmailSignIn,
}

/// <param name="Token">The one-time token, in the clear: shown once and never stored.</param>
public sealed record IssuedLink(string Token, DateTime ExpiresUtc);

public sealed record CreateAccountResult(CreateAccountStatus Status, long? UserId = null, IssuedLink? Link = null);

public enum SetPasswordStatus
{
    Set,
    LinkInvalid,
    Weak,
    Mismatch,
}

public sealed record SetPasswordResult(SetPasswordStatus Status, PasswordProblem Problem = PasswordProblem.None, UserAccount? User = null);

public enum ChangePasswordStatus
{
    Changed,
    WrongCurrent,
    Locked,
    Weak,
    NoPassword,
}

public enum RemovePasswordStatus
{
    Removed,
    NotSet,
    LastSignInMethod,
}

public enum SignUpStatus
{
    Created,
    InvalidEmail,
    Weak,
    EmailTaken,
    InvalidName,
}

public sealed record SignUpResult(SignUpStatus Status, PasswordProblem Problem = PasswordProblem.None, UserAccount? User = null);

/// <summary>What a valid set-password link is for. Never carries the token.</summary>
public sealed record PasswordLinkInfo(long LinkId, long UserId, string DisplayName, string Email, DateTime ExpiresUtc);

/// <summary>An account's email sign-in as the account page and Admin show it.</summary>
public sealed record PasswordStatus(string Email, bool HasPassword, DateTime? LinkExpiresUtc);

/// <summary>
/// Email + password credentials: sign-in, owner-created accounts, set-password links, change and remove, and the per-account lockout.
/// Hashes come from ASP.NET Core's <see cref="PasswordHasher{TUser}"/>; links are 32 random bytes of which only the SHA-256 is stored.
/// Every state change that should end other sessions rotates <c>users.security_stamp</c>.
/// </summary>
public sealed class PasswordAccountService(IMySqlDb db, ISiteSettingsService settings, AccountService accounts, TimeProvider time)
{
    /// <summary>PBKDF2 rounds: the library's default or this, whichever is higher.</summary>
    public const int IterationCount = 210_000;

    public const int DisplayNameMaxLength = 100;
    private const int TokenBytes = 32;
    private const int TokenLength = 43; // 32 bytes as unpadded base64url

    private static readonly PasswordHasher<object> Hasher = new(
        Options.Create(new PasswordHasherOptions { IterationCount = Math.Max(new PasswordHasherOptions().IterationCount, IterationCount) })
    );

    // A hash of a throwaway password with the same cost as a real one: verifying against it makes an unknown email take as long as a known one.
    private static readonly Lazy<string> DummyHash = new(() => Hasher.HashPassword(null!, Guid.NewGuid().ToString("N")));

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    private static bool IsDuplicate(Exception ex) => ex is MySqlException { ErrorCode: MySqlErrorCode.DuplicateKeyEntry };

    /// <summary>A hash of <paramref name="password"/> in the library's v3 format.</summary>
    public static string Hash(string password) => Hasher.HashPassword(null!, password);

    /// <summary>True when <paramref name="hash"/> belongs to <paramref name="password"/>; <paramref name="rehash"/> says it was made with fewer rounds than now.</summary>
    public static bool Verify(string hash, string password, out bool rehash)
    {
        var result = Hasher.VerifyHashedPassword(null!, hash, password);
        rehash = result == PasswordVerificationResult.SuccessRehashNeeded;
        return result != PasswordVerificationResult.Failed;
    }

    /// <summary>SHA-256 of the token as 64 lower-case hex characters, the form stored and looked up.</summary>
    public static string HashToken(string token) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private static bool LooksLikeToken(string? token) =>
        token is { Length: TokenLength } && token.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    private static string NewToken() => Base64Url(RandomNumberGenerator.GetBytes(TokenBytes));

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static string NewStamp() => Guid.NewGuid().ToString("N");

    // ------------------------------------------------------------ sign in --
    private sealed class CredentialRow
    {
        public long UserId { get; set; }
        public string? Hash { get; set; }
        public DateTime? LockedUntil { get; set; }
        public DateTime? BannedUtc { get; set; }
    }

    private const string CredentialSelect =
        "SELECT p.user_id AS UserId, p.password_hash AS Hash, p.locked_until_utc AS LockedUntil, u.banned_utc AS BannedUtc "
        + "FROM user_passwords p JOIN users u ON u.id = p.user_id ";

    /// <summary>
    /// Checks an email and password. An unknown email, a wrong password and a locked account all take the time of one real check, and
    /// the caller shows one message for all three. A banned account is only reported once the password is right.
    /// </summary>
    public async Task<PasswordSignInResult> SignInAsync(string? email, string? password, CancellationToken ct = default)
    {
        var normal = EmailAddress.Normalize(email);
        var row =
            normal is null || string.IsNullOrEmpty(password) || password.Length > PasswordPolicy.MaxLength
                ? null
                : await db.QuerySingleOrDefaultAsync<CredentialRow>(
                    CredentialSelect + "WHERE p.email = @email",
                    new { email = normal },
                    ct: ct
                );

        if (row?.Hash is null)
        {
            Verify(DummyHash.Value, password ?? "", out _);
            return new(PasswordSignInStatus.Unknown, null, row?.UserId);
        }

        // The attempt is counted BEFORE the password is checked, in one conditional update: simultaneous guesses each take a slot
        // and none is checked once the limit is reached. Checking first and counting after would let a burst of parallel requests
        // all read "not locked" and all be checked. A right password clears the count again below.
        var now = Now;
        if (!await ReserveAttemptAsync(row.UserId, ct))
        {
            Verify(DummyHash.Value, password!, out _);
            return new(PasswordSignInStatus.Locked, null, row.UserId);
        }

        if (!Verify(row.Hash, password!, out var rehash))
            return new(PasswordSignInStatus.WrongPassword, null, row.UserId);

        if (row.BannedUtc is not null)
            return new(PasswordSignInStatus.Banned, null, row.UserId);

        // Success only if the credential is still the one just verified: a password change or a redeemed link that lands between
        // the read and this update must win, so the old password cannot open a session that outlives the change, and a rehash
        // cannot overwrite the new hash with one of the old password.
        var kept = await db.ExecuteAsync(
            "UPDATE user_passwords SET failed_count = 0, failed_window_utc = NULL, locked_until_utc = NULL"
                + (rehash ? ", password_hash = @hash, updated_utc = @now" : "")
                + " WHERE user_id = @userId AND password_hash = @verified",
            new
            {
                userId = row.UserId,
                hash = rehash ? Hash(password!) : null,
                verified = row.Hash,
                now,
            },
            ct
        );
        if (kept != 1)
            return new(PasswordSignInStatus.WrongPassword, null, row.UserId);
        var user = await accounts.GetAsync(row.UserId, ct);
        if (user is null)
            return new(PasswordSignInStatus.Unknown, null, row.UserId);
        await accounts.TouchLastSeenAsync(user.Id, ct);
        return new(PasswordSignInStatus.Success, user, user.Id);
    }

    /// <summary>
    /// Counts one password attempt before it is checked: starts a window or adds to the open one, and locks the account when the
    /// count reaches the limit (the attempt that reaches it is still checked). Refused (false) while the account is locked. One
    /// statement under the row lock, so simultaneous attempts cannot slip past it. MySQL evaluates the assignments left to right,
    /// so the lock reads the new count. A right password clears the count with <see cref="ClearFailuresAsync"/>.
    /// </summary>
    private async Task<bool> ReserveAttemptAsync(long userId, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        var now = Now;
        var window = TimeSpan.FromMinutes(s.PasswordLockoutMinutes);
        return await db.ExecuteAsync(
            """
            UPDATE user_passwords SET
                failed_count = CASE WHEN failed_window_utc IS NULL OR failed_window_utc <= @windowStart THEN 1 ELSE failed_count + 1 END,
                failed_window_utc = CASE WHEN failed_window_utc IS NULL OR failed_window_utc <= @windowStart THEN @now ELSE failed_window_utc END,
                locked_until_utc = CASE WHEN failed_count >= @max THEN @until ELSE locked_until_utc END
            WHERE user_id = @userId AND (locked_until_utc IS NULL OR locked_until_utc <= @now)
            """,
            new
            {
                userId,
                now,
                windowStart = now - window,
                max = s.PasswordLockoutAttempts,
                until = now + window,
            },
            ct
        ) == 1;
    }

    private Task<int> ClearFailuresAsync(long userId, CancellationToken ct) =>
        db.ExecuteAsync(
            "UPDATE user_passwords SET failed_count = 0, failed_window_utc = NULL, locked_until_utc = NULL WHERE user_id = @userId",
            new { userId },
            ct
        );

    /// <summary>Whether the account is locked right now (for tests and the audit trail).</summary>
    public async Task<bool> IsLockedAsync(long userId, CancellationToken ct = default) =>
        await db.ExecuteScalarAsync<long>(
            "SELECT COUNT(*) FROM user_passwords WHERE user_id = @userId AND locked_until_utc > @now",
            new { userId, now = Now },
            ct
        ) > 0;

    // ----------------------------------------------------------- status --
    private sealed class StatusRow
    {
        public string Email { get; set; } = "";
        public bool HasPassword { get; set; }
        public DateTime? LinkExpiresUtc { get; set; }
    }

    /// <summary>The account's email sign-in, or null when it has none.</summary>
    public async Task<PasswordStatus?> GetStatusAsync(long userId, CancellationToken ct = default)
    {
        var row = await db.QuerySingleOrDefaultAsync<StatusRow>(
            "SELECT p.email AS Email, p.password_hash IS NOT NULL AS HasPassword, "
                + "(SELECT MAX(l.expires_utc) FROM password_links l WHERE l.user_id = p.user_id AND l.used_utc IS NULL AND l.revoked_utc IS NULL AND l.expires_utc > @now) AS LinkExpiresUtc "
                + "FROM user_passwords p WHERE p.user_id = @userId",
            new { userId, now = Now },
            ct: ct
        );
        return row is null ? null : new PasswordStatus(row.Email, row.HasPassword, row.LinkExpiresUtc);
    }

    // ------------------------------------------------- owner-created accounts --
    /// <summary>
    /// Creates an account with no linked provider and no password yet: the email is reserved and a set-password link is issued. The email is
    /// kept on the account too, unverified.
    /// </summary>
    public async Task<CreateAccountResult> CreateAccountAsync(
        string? displayName,
        string? email,
        long? createdBy,
        CancellationToken ct = default
    )
    {
        var name = CleanName(displayName);
        if (name is null)
            return new(CreateAccountStatus.InvalidName);
        if (EmailAddress.Normalize(email) is not { } normal)
            return new(CreateAccountStatus.InvalidEmail);

        var hours = (await settings.GetAsync(ct)).SetPasswordLinkHours;
        long userId = 0;
        IssuedLink? link = null;
        var taken = false;
        try
        {
            await db.InTransactionAsync(
                async (conn, tx) =>
                {
                    taken = await VerifiedByAnotherAsync(conn, tx, normal, null, ct);
                    if (taken)
                        return;

                    var now = Now;
                    userId = await conn.ExecuteScalarAsync<long>(
                        new CommandDefinition(
                            "INSERT INTO users (display_name, email, email_verified, security_stamp, created_utc) VALUES (@name, @email, 0, @stamp, @now); SELECT LAST_INSERT_ID();",
                            new
                            {
                                name,
                                email = normal,
                                stamp = NewStamp(),
                                now,
                            },
                            tx,
                            cancellationToken: ct
                        )
                    );
                    await conn.ExecuteAsync(
                        new CommandDefinition(
                            "INSERT INTO user_roles (user_id, role_id) SELECT @userId, id FROM roles WHERE role_key = @role",
                            new { userId, role = Roles.User },
                            tx,
                            cancellationToken: ct
                        )
                    );
                    await InsertCredentialAsync(conn, tx, userId, normal, null, now, ct);
                    link = await InsertLinkAsync(conn, tx, userId, createdBy, hours, now, ct);
                },
                ct
            );
        }
        catch (Exception ex) when (IsDuplicate(ex))
        {
            return new(CreateAccountStatus.EmailTaken);
        }

        return taken ? new(CreateAccountStatus.EmailTaken) : new(CreateAccountStatus.Created, userId, link);
    }

    /// <summary>
    /// Whether an account other than <paramref name="exceptUserId"/> has proved <paramref name="email"/> through a provider. Such an
    /// address is that account's: it is never handed to another account as its sign-in (no account is ever joined by email).
    /// </summary>
    private static async Task<bool> VerifiedByAnotherAsync(
        MySqlConnection conn,
        MySqlTransaction tx,
        string email,
        long? exceptUserId,
        CancellationToken ct
    ) =>
        await conn.ExecuteScalarAsync<long?>(
            new CommandDefinition(
                "SELECT id FROM users WHERE verified_email = @email AND (@except IS NULL OR id <> @except)",
                new { email, except = exceptUserId },
                tx,
                cancellationToken: ct
            )
        )
            is not null;

    /// <summary>Gives an existing account an email sign-in (no password yet) and issues its first link.</summary>
    public async Task<CreateAccountResult> AddEmailSignInAsync(long userId, string? email, long? createdBy, CancellationToken ct = default)
    {
        if (EmailAddress.Normalize(email) is not { } normal)
            return new(CreateAccountStatus.InvalidEmail);

        var hours = (await settings.GetAsync(ct)).SetPasswordLinkHours;
        var status = CreateAccountStatus.Created;
        IssuedLink? link = null;
        try
        {
            await db.InTransactionAsync(
                async (conn, tx) =>
                {
                    status = CreateAccountStatus.Created;
                    var exists = await conn.ExecuteScalarAsync<long?>(
                        new CommandDefinition(
                            "SELECT id FROM users WHERE id = @userId FOR UPDATE",
                            new { userId },
                            tx,
                            cancellationToken: ct
                        )
                    );
                    if (exists is null)
                    {
                        status = CreateAccountStatus.NoSuchAccount;
                        return;
                    }

                    var has = await conn.ExecuteScalarAsync<long>(
                        new CommandDefinition(
                            "SELECT COUNT(*) FROM user_passwords WHERE user_id = @userId",
                            new { userId },
                            tx,
                            cancellationToken: ct
                        )
                    );
                    if (has > 0)
                    {
                        status = CreateAccountStatus.AlreadyHasEmailSignIn;
                        return;
                    }

                    if (await VerifiedByAnotherAsync(conn, tx, normal, userId, ct))
                    {
                        status = CreateAccountStatus.EmailTaken;
                        return;
                    }

                    var now = Now;
                    await InsertCredentialAsync(conn, tx, userId, normal, null, now, ct);
                    await conn.ExecuteAsync(
                        new CommandDefinition(
                            "UPDATE users SET email = @email, email_verified = 0 WHERE id = @userId AND email IS NULL",
                            new { userId, email = normal },
                            tx,
                            cancellationToken: ct
                        )
                    );
                    link = await InsertLinkAsync(conn, tx, userId, createdBy, hours, now, ct);
                },
                ct
            );
        }
        catch (Exception ex) when (IsDuplicate(ex))
        {
            return new(CreateAccountStatus.EmailTaken);
        }

        return new(status, userId, status == CreateAccountStatus.Created ? link : null);
    }

    private static Task<int> InsertCredentialAsync(
        MySqlConnection conn,
        MySqlTransaction tx,
        long userId,
        string email,
        string? hash,
        DateTime now,
        CancellationToken ct
    ) =>
        conn.ExecuteAsync(
            new CommandDefinition(
                "INSERT INTO user_passwords (user_id, email, password_hash, created_utc, updated_utc) VALUES (@userId, @email, @hash, @now, @now)",
                new
                {
                    userId,
                    email,
                    hash,
                    now,
                },
                tx,
                cancellationToken: ct
            )
        );

    private static string? CleanName(string? displayName)
    {
        var name = displayName?.Trim();
        return string.IsNullOrEmpty(name) || name.Length > DisplayNameMaxLength || name.Any(char.IsControl) ? null : name;
    }

    // ------------------------------------------------------------- links --
    /// <summary>Issues a new link for an account that has an email sign-in; its older unredeemed links stop working. Null when it has none.</summary>
    public async Task<IssuedLink?> IssueLinkAsync(long userId, long? createdBy, CancellationToken ct = default)
    {
        var hours = (await settings.GetAsync(ct)).SetPasswordLinkHours;
        IssuedLink? link = null;
        await db.InTransactionAsync(
            async (conn, tx) =>
            {
                link = null;
                var has = await conn.ExecuteScalarAsync<long?>(
                    new CommandDefinition(
                        "SELECT user_id FROM user_passwords WHERE user_id = @userId FOR UPDATE",
                        new { userId },
                        tx,
                        cancellationToken: ct
                    )
                );
                if (has is not null)
                    link = await InsertLinkAsync(conn, tx, userId, createdBy, hours, Now, ct);
            },
            ct
        );
        return link;
    }

    /// <summary>Revokes the account's unredeemed links. Returns how many were open.</summary>
    public Task<int> RevokeLinksAsync(long userId, CancellationToken ct = default) =>
        db.ExecuteAsync(
            "UPDATE password_links SET revoked_utc = @now WHERE user_id = @userId AND used_utc IS NULL AND revoked_utc IS NULL AND expires_utc > @now",
            new { userId, now = Now },
            ct
        );

    private static async Task<IssuedLink> InsertLinkAsync(
        MySqlConnection conn,
        MySqlTransaction tx,
        long userId,
        long? createdBy,
        int hours,
        DateTime now,
        CancellationToken ct
    )
    {
        // One live link per account: a new one replaces the old.
        await conn.ExecuteAsync(
            new CommandDefinition(
                "UPDATE password_links SET revoked_utc = @now WHERE user_id = @userId AND used_utc IS NULL AND revoked_utc IS NULL",
                new { userId, now },
                tx,
                cancellationToken: ct
            )
        );
        var token = NewToken();
        var expires = now.AddHours(hours);
        await conn.ExecuteAsync(
            new CommandDefinition(
                "INSERT INTO password_links (user_id, token_hash, created_utc, expires_utc, created_by_user_id) VALUES (@userId, @hash, @now, @expires, @createdBy)",
                new
                {
                    userId,
                    hash = HashToken(token),
                    now,
                    expires,
                    createdBy,
                },
                tx,
                cancellationToken: ct
            )
        );
        return new IssuedLink(token, expires);
    }

    private sealed class LinkRow
    {
        public long LinkId { get; set; }
        public long UserId { get; set; }
        public string DisplayName { get; set; } = "";
        public string Email { get; set; } = "";
        public DateTime ExpiresUtc { get; set; }
    }

    /// <summary>What a link is for, when it is valid right now (not used, revoked or expired, and its account is not banned). Changes nothing.</summary>
    public async Task<PasswordLinkInfo?> PeekLinkAsync(string? token, CancellationToken ct = default)
    {
        if (!LooksLikeToken(token))
            return null;
        var row = await db.QuerySingleOrDefaultAsync<LinkRow>(
            "SELECT l.id AS LinkId, l.user_id AS UserId, u.display_name AS DisplayName, p.email AS Email, l.expires_utc AS ExpiresUtc "
                + "FROM password_links l JOIN users u ON u.id = l.user_id JOIN user_passwords p ON p.user_id = l.user_id "
                + "WHERE l.token_hash = @hash AND l.used_utc IS NULL AND l.revoked_utc IS NULL AND l.expires_utc > @now AND u.banned_utc IS NULL",
            new { hash = HashToken(token!), now = Now },
            ct: ct
        );
        return row is null ? null : new PasswordLinkInfo(row.LinkId, row.UserId, row.DisplayName, row.Email, row.ExpiresUtc);
    }

    /// <summary>
    /// Sets the password a valid link is for. The strength and the confirmation are checked before the link is touched, so a typo does
    /// not burn it. The link is then consumed by one conditional update, so of two simultaneous requests only one wins.
    /// </summary>
    public async Task<SetPasswordResult> SetPasswordWithLinkAsync(
        string? token,
        string? password,
        string? confirm,
        CancellationToken ct = default
    )
    {
        if (await PeekLinkAsync(token, ct) is not { } info)
            return new(SetPasswordStatus.LinkInvalid);
        var problem = PasswordPolicy.Check(password, info.Email, (await settings.GetAsync(ct)).PasswordMinLength);
        if (problem != PasswordProblem.None)
            return new(SetPasswordStatus.Weak, problem);
        if (!string.Equals(password, confirm, StringComparison.Ordinal))
            return new(SetPasswordStatus.Mismatch);

        var hash = Hash(password!);
        var won = false;
        await db.InTransactionAsync(
            async (conn, tx) =>
            {
                var now = Now;
                won =
                    await conn.ExecuteAsync(
                        new CommandDefinition(
                            "UPDATE password_links SET used_utc = @now WHERE id = @id AND used_utc IS NULL AND revoked_utc IS NULL AND expires_utc > @now",
                            new { id = info.LinkId, now },
                            tx,
                            cancellationToken: ct
                        )
                    ) == 1;
                if (!won)
                    return;

                await conn.ExecuteAsync(
                    new CommandDefinition(
                        "UPDATE user_passwords SET password_hash = @hash, updated_utc = @now, failed_count = 0, failed_window_utc = NULL, locked_until_utc = NULL WHERE user_id = @userId",
                        new
                        {
                            hash,
                            now,
                            userId = info.UserId,
                        },
                        tx,
                        cancellationToken: ct
                    )
                );
                await conn.ExecuteAsync(
                    new CommandDefinition(
                        "UPDATE password_links SET revoked_utc = @now WHERE user_id = @userId AND used_utc IS NULL AND revoked_utc IS NULL",
                        new { userId = info.UserId, now },
                        tx,
                        cancellationToken: ct
                    )
                );
                await RotateStampAsync(conn, tx, info.UserId, ct);
            },
            ct
        );
        return won
            ? new SetPasswordResult(SetPasswordStatus.Set, PasswordProblem.None, await accounts.GetAsync(info.UserId, ct))
            : new SetPasswordResult(SetPasswordStatus.LinkInvalid);
    }

    private static Task<int> RotateStampAsync(MySqlConnection conn, MySqlTransaction tx, long userId, CancellationToken ct) =>
        conn.ExecuteAsync(
            new CommandDefinition(
                "UPDATE users SET security_stamp = @stamp WHERE id = @userId",
                new { userId, stamp = NewStamp() },
                tx,
                cancellationToken: ct
            )
        );

    // ----------------------------------------------- change, remove, sign up --
    /// <summary>
    /// Changes the password after checking the current one (which counts toward the lockout like a sign-in does). Rotates the security
    /// stamp, so other sessions end; the caller signs the current browser in again.
    /// </summary>
    public async Task<ChangePasswordStatus> ChangePasswordAsync(long userId, string? current, string? next, CancellationToken ct = default)
    {
        var row = await db.QuerySingleOrDefaultAsync<CredentialRow>(CredentialSelect + "WHERE p.user_id = @userId", new { userId }, ct: ct);
        if (row?.Hash is null)
            return ChangePasswordStatus.NoPassword;
        // Counted before the check, like a sign-in, so parallel requests cannot all be checked while the account is unlocked.
        if (!await ReserveAttemptAsync(userId, ct))
            return ChangePasswordStatus.Locked;
        if (string.IsNullOrEmpty(current) || current.Length > PasswordPolicy.MaxLength || !Verify(row.Hash, current, out _))
            return ChangePasswordStatus.WrongCurrent;
        await ClearFailuresAsync(userId, ct);

        var email = await db.ExecuteScalarAsync<string>("SELECT email FROM user_passwords WHERE user_id = @userId", new { userId }, ct);
        if (PasswordPolicy.Check(next, email, (await settings.GetAsync(ct)).PasswordMinLength) != PasswordProblem.None)
            return ChangePasswordStatus.Weak;

        var hash = Hash(next!);
        await db.InTransactionAsync(
            async (conn, tx) =>
            {
                await conn.ExecuteAsync(
                    new CommandDefinition(
                        "UPDATE user_passwords SET password_hash = @hash, updated_utc = @now, failed_count = 0, failed_window_utc = NULL, locked_until_utc = NULL WHERE user_id = @userId",
                        new
                        {
                            hash,
                            now = Now,
                            userId,
                        },
                        tx,
                        cancellationToken: ct
                    )
                );
                await RotateStampAsync(conn, tx, userId, ct);
            },
            ct
        );
        return ChangePasswordStatus.Changed;
    }

    /// <summary>The problem a new password has under the current settings (None when it is fine). Used to say why a change was refused.</summary>
    public async Task<PasswordProblem> CheckNewPasswordAsync(string? password, string? email, CancellationToken ct = default) =>
        PasswordPolicy.Check(password, EmailAddress.Normalize(email), (await settings.GetAsync(ct)).PasswordMinLength);

    /// <summary>
    /// Removes the email sign-in (the credential and its links) and rotates the stamp. Refused while it is the account's only way in:
    /// the account must have a linked provider. The users row is locked, as unlinking does, so two removals cannot both pass the check.
    /// </summary>
    public async Task<RemovePasswordStatus> RemovePasswordAsync(long userId, CancellationToken ct = default)
    {
        var status = RemovePasswordStatus.Removed;
        await db.InTransactionAsync(
            async (conn, tx) =>
            {
                status = RemovePasswordStatus.Removed;
                await conn.ExecuteScalarAsync<long?>(
                    new CommandDefinition("SELECT id FROM users WHERE id = @userId FOR UPDATE", new { userId }, tx, cancellationToken: ct)
                );
                var has = await conn.ExecuteScalarAsync<long>(
                    new CommandDefinition(
                        "SELECT COUNT(*) FROM user_passwords WHERE user_id = @userId",
                        new { userId },
                        tx,
                        cancellationToken: ct
                    )
                );
                if (has == 0)
                {
                    status = RemovePasswordStatus.NotSet;
                    return;
                }

                var logins = await conn.ExecuteScalarAsync<long>(
                    new CommandDefinition(
                        "SELECT COUNT(*) FROM user_logins WHERE user_id = @userId",
                        new { userId },
                        tx,
                        cancellationToken: ct
                    )
                );
                if (logins == 0)
                {
                    status = RemovePasswordStatus.LastSignInMethod;
                    return;
                }

                await conn.ExecuteAsync(
                    new CommandDefinition("DELETE FROM password_links WHERE user_id = @userId", new { userId }, tx, cancellationToken: ct)
                );
                await conn.ExecuteAsync(
                    new CommandDefinition("DELETE FROM user_passwords WHERE user_id = @userId", new { userId }, tx, cancellationToken: ct)
                );
                await RotateStampAsync(conn, tx, userId, ct);
            },
            ct
        );
        return status;
    }

    /// <summary>Public sign-up with an email and a password. The caller checks the setting; the email is unverified, so it never joins another account.</summary>
    public async Task<SignUpResult> SignUpAsync(string? displayName, string? email, string? password, CancellationToken ct = default)
    {
        if (EmailAddress.Normalize(email) is not { } normal)
            return new(SignUpStatus.InvalidEmail);
        var local = EmailAddress.LocalPart(normal);
        var name = CleanName(string.IsNullOrWhiteSpace(displayName) ? local[..Math.Min(local.Length, DisplayNameMaxLength)] : displayName);
        if (name is null)
            return new(SignUpStatus.InvalidName);
        var problem = PasswordPolicy.Check(password, normal, (await settings.GetAsync(ct)).PasswordMinLength);
        if (problem != PasswordProblem.None)
            return new(SignUpStatus.Weak, problem);

        var hash = Hash(password!);
        long userId = 0;
        var taken = false;
        try
        {
            await db.InTransactionAsync(
                async (conn, tx) =>
                {
                    taken = false;
                    // Someone else already proved this address through a provider: it is theirs, and accounts are never merged by email.
                    var verifiedOwner = await conn.ExecuteScalarAsync<long?>(
                        new CommandDefinition(
                            "SELECT id FROM users WHERE verified_email = @email",
                            new { email = normal },
                            tx,
                            cancellationToken: ct
                        )
                    );
                    if (verifiedOwner is not null)
                    {
                        taken = true;
                        return;
                    }

                    var now = Now;
                    userId = await conn.ExecuteScalarAsync<long>(
                        new CommandDefinition(
                            "INSERT INTO users (display_name, email, email_verified, security_stamp, created_utc, last_seen_utc) VALUES (@name, @email, 0, @stamp, @now, @now); SELECT LAST_INSERT_ID();",
                            new
                            {
                                name,
                                email = normal,
                                stamp = NewStamp(),
                                now,
                            },
                            tx,
                            cancellationToken: ct
                        )
                    );
                    await conn.ExecuteAsync(
                        new CommandDefinition(
                            "INSERT INTO user_roles (user_id, role_id) SELECT @userId, id FROM roles WHERE role_key = @role",
                            new { userId, role = Roles.User },
                            tx,
                            cancellationToken: ct
                        )
                    );
                    await InsertCredentialAsync(conn, tx, userId, normal, hash, now, ct);
                },
                ct
            );
        }
        catch (Exception ex) when (IsDuplicate(ex))
        {
            return new(SignUpStatus.EmailTaken);
        }

        return taken ? new(SignUpStatus.EmailTaken) : new(SignUpStatus.Created, PasswordProblem.None, await accounts.GetAsync(userId, ct));
    }
}
