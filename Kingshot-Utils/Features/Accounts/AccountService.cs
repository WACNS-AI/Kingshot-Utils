using Dapper;
using Kingshot_Utils.Data;
using MySqlConnector;

namespace Kingshot_Utils.Features.Accounts;

public sealed record UserLogin(string Provider, string? Email, bool EmailVerified, DateTime CreatedUtc);

public sealed record UserAccount(
    long Id,
    string DisplayName,
    string? AvatarUrl,
    string? Email,
    bool EmailVerified,
    string SecurityStamp,
    DateTime CreatedUtc,
    DateTime? LastSeenUtc,
    DateTime? BannedUtc,
    IReadOnlyList<string> Roles,
    IReadOnlyList<UserLogin> Logins,
    string? PasswordEmail = null,
    bool HasPassword = false
);

public abstract record SignInOutcome
{
    public sealed record SignedIn(UserAccount User) : SignInOutcome;

    public sealed record Created(UserAccount User) : SignInOutcome;

    public sealed record EmailInUse(IReadOnlyList<string> ExistingProviders) : SignInOutcome;

    public sealed record Banned : SignInOutcome;
}

public enum LinkResult
{
    Linked,
    AlreadyLinkedHere,
    BelongsToAnotherAccount,
    EmailInUse,
    ProviderAlreadyLinked,
}

public enum ClaimOwnerResult
{
    Claimed,
    OwnerAlreadyExists,
    NotAllowed,
}

/// <summary>The owner account cannot be banned or deleted; transfer ownership first.</summary>
public sealed class OwnerProtectedException()
    : InvalidOperationException("The owner account cannot be banned or deleted. Transfer ownership first.");

public sealed class AccountService(IMySqlDb db, TimeProvider time)
{
    private sealed class UserRow
    {
        public long Id { get; set; }
        public string DisplayName { get; set; } = "";
        public string? AvatarUrl { get; set; }
        public string? Email { get; set; }
        public bool EmailVerified { get; set; }
        public string SecurityStamp { get; set; } = "";
        public DateTime CreatedUtc { get; set; }
        public DateTime? LastSeenUtc { get; set; }
        public DateTime? BannedUtc { get; set; }
    }

    private sealed class PasswordRow
    {
        public string Email { get; set; } = "";
        public bool HasPassword { get; set; }
    }

    private sealed class LoginRow
    {
        public string Provider { get; set; } = "";
        public string? Email { get; set; }
        public bool EmailVerified { get; set; }
        public DateTime CreatedUtc { get; set; }
    }

    private const string UserColumns =
        "id AS Id, display_name AS DisplayName, avatar_url AS AvatarUrl, email AS Email, email_verified AS EmailVerified, "
        + "security_stamp AS SecurityStamp, created_utc AS CreatedUtc, last_seen_utc AS LastSeenUtc, banned_utc AS BannedUtc";

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    /// <summary>Thrown inside a transaction to roll it back when another request won a race.</summary>
    private sealed class RaceLostException : Exception;

    private static bool IsDuplicate(Exception ex) => ex is MySqlException { ErrorCode: MySqlErrorCode.DuplicateKeyEntry };

    public async Task<SignInOutcome> SignInExternalAsync(ExternalIdentity id, CancellationToken ct = default)
    {
        var email = ExternalIdentity.Normalize(id.Email);
        var verified = id.EmailVerified && email is not null;

        // A concurrent first sign-in can win the insert; roll back and re-read, which then finds the winner's rows.
        for (var attempt = 1; ; attempt++)
        {
            SignInOutcome? terminal = null; // Banned / EmailInUse
            long? userId = null;
            var created = false;
            try
            {
                await db.InTransactionAsync(
                    async (conn, tx) =>
                    {
                        terminal = null;
                        userId = null;
                        created = false;

                        Task<int> Exec(string sql, object? p) =>
                            conn.ExecuteAsync(new CommandDefinition(sql, p, tx, cancellationToken: ct));

                        var existing = await conn.QuerySingleOrDefaultAsync<UserRow>(
                            new CommandDefinition(
                                "SELECT u.id AS Id, u.banned_utc AS BannedUtc FROM user_logins l JOIN users u ON u.id = l.user_id WHERE l.provider = @p AND l.provider_key = @k",
                                new { p = id.Provider, k = id.ProviderKey },
                                tx,
                                cancellationToken: ct
                            )
                        );
                        if (existing is not null)
                        {
                            if (existing.BannedUtc is not null)
                            {
                                terminal = new SignInOutcome.Banned();
                                return;
                            }

                            await Exec("UPDATE users SET last_seen_utc = @now WHERE id = @id", new { now = Now, id = existing.Id });
                            await RefreshLoginAsync(conn, tx, existing.Id, id, email, verified, ct);
                            userId = existing.Id;
                            return;
                        }

                        if (verified)
                        {
                            var ownerId = await conn.ExecuteScalarAsync<long?>(
                                new CommandDefinition(
                                    "SELECT id FROM users WHERE verified_email = @email",
                                    new { email },
                                    tx,
                                    cancellationToken: ct
                                )
                            );
                            if (ownerId is not null)
                            {
                                var providers = (
                                    await conn.QueryAsync<string>(
                                        new CommandDefinition(
                                            "SELECT DISTINCT provider FROM user_logins WHERE user_id = @id ORDER BY provider",
                                            new { id = ownerId },
                                            tx,
                                            cancellationToken: ct
                                        )
                                    )
                                ).ToList();
                                terminal = new SignInOutcome.EmailInUse(providers);
                                return;
                            }
                        }

                        var now = Now;
                        var name = Truncate(id.DisplayName ?? email?.Split('@')[0], 100) ?? "Player";
                        long newId;
                        try
                        {
                            newId = await conn.ExecuteScalarAsync<long>(
                                new CommandDefinition(
                                    "INSERT INTO users (display_name, avatar_url, email, email_verified, security_stamp, created_utc, last_seen_utc) "
                                        + "VALUES (@name, @avatar, @email, @verified, @stamp, @now, @now); SELECT LAST_INSERT_ID();",
                                    new
                                    {
                                        name,
                                        avatar = Truncate(id.AvatarUrl, 500),
                                        email,
                                        verified,
                                        stamp = NewStamp(),
                                        now,
                                    },
                                    tx,
                                    cancellationToken: ct
                                )
                            );
                            await Exec(
                                "INSERT INTO user_logins (provider, provider_key, user_id, email, email_verified, display_name, created_utc) VALUES (@p, @k, @uid, @email, @verified, @name, @now)",
                                new
                                {
                                    p = id.Provider,
                                    k = id.ProviderKey,
                                    uid = newId,
                                    email,
                                    verified,
                                    name = Truncate(id.DisplayName, 100),
                                    now,
                                }
                            );
                        }
                        catch (Exception ex) when (IsDuplicate(ex))
                        {
                            throw new RaceLostException(); // same identity or same verified email inserted concurrently
                        }

                        await Exec(
                            "INSERT INTO user_roles (user_id, role_id) SELECT @uid, id FROM roles WHERE role_key = @role",
                            new { uid = newId, role = Roles.User }
                        );
                        userId = newId;
                        created = true;
                    },
                    ct
                );
            }
            catch (RaceLostException) when (attempt < 3)
            {
                continue;
            }

            if (terminal is not null)
            {
                return terminal;
            }

            var user = await GetAsync(userId!.Value, ct) ?? throw new InvalidOperationException("Signed-in user vanished.");
            return created ? new SignInOutcome.Created(user) : new SignInOutcome.SignedIn(user);
        }
    }

    public async Task<UserAccount?> GetAsync(long userId, CancellationToken ct = default)
    {
        var row = await db.QuerySingleOrDefaultAsync<UserRow>(
            $"SELECT {UserColumns} FROM users WHERE id = @userId",
            new { userId },
            ct: ct
        );
        if (row is null)
        {
            return null;
        }

        var roles = await db.QueryAsync<string>(
            "SELECT r.role_key FROM user_roles ur JOIN roles r ON r.id = ur.role_id WHERE ur.user_id = @userId ORDER BY r.id",
            new { userId },
            ct: ct
        );
        var logins = await db.QueryAsync<LoginRow>(
            "SELECT provider AS Provider, email AS Email, email_verified AS EmailVerified, created_utc AS CreatedUtc FROM user_logins WHERE user_id = @userId ORDER BY created_utc, provider",
            new { userId },
            ct: ct
        );
        var password = await db.QuerySingleOrDefaultAsync<PasswordRow>(
            "SELECT email AS Email, password_hash IS NOT NULL AS HasPassword FROM user_passwords WHERE user_id = @userId",
            new { userId },
            ct: ct
        );
        return new UserAccount(
            row.Id,
            row.DisplayName,
            row.AvatarUrl,
            row.Email,
            row.EmailVerified,
            row.SecurityStamp,
            row.CreatedUtc,
            row.LastSeenUtc,
            row.BannedUtc,
            roles,
            logins.Select(l => new UserLogin(l.Provider, l.Email, l.EmailVerified, l.CreatedUtc)).ToList(),
            password?.Email,
            password?.HasPassword ?? false
        );
    }

    public async Task<LinkResult> LinkAsync(long userId, ExternalIdentity id, CancellationToken ct = default)
    {
        var email = ExternalIdentity.Normalize(id.Email);
        var verified = id.EmailVerified && email is not null;

        var result = LinkResult.Linked;
        try
        {
            await db.InTransactionAsync(
                async (conn, tx) =>
                {
                    result = LinkResult.Linked;
                    Task<int> Exec(string sql, object? p) => conn.ExecuteAsync(new CommandDefinition(sql, p, tx, cancellationToken: ct));

                    var ownerId = await conn.ExecuteScalarAsync<long?>(
                        new CommandDefinition(
                            "SELECT user_id FROM user_logins WHERE provider = @p AND provider_key = @k",
                            new { p = id.Provider, k = id.ProviderKey },
                            tx,
                            cancellationToken: ct
                        )
                    );
                    if (ownerId is not null)
                    {
                        result = ownerId == userId ? LinkResult.AlreadyLinkedHere : LinkResult.BelongsToAnotherAccount;
                        if (ownerId == userId)
                        {
                            await RefreshLoginAsync(conn, tx, userId, id, email, verified, ct);
                        }

                        return;
                    }

                    var sameProvider = await conn.ExecuteScalarAsync<long?>(
                        new CommandDefinition(
                            "SELECT 1 FROM user_logins WHERE user_id = @userId AND provider = @p",
                            new { userId, p = id.Provider },
                            tx,
                            cancellationToken: ct
                        )
                    );
                    if (sameProvider is not null)
                    {
                        result = LinkResult.ProviderAlreadyLinked;
                        return;
                    }

                    if (verified)
                    {
                        var other = await conn.ExecuteScalarAsync<long?>(
                            new CommandDefinition(
                                "SELECT id FROM users WHERE verified_email = @email AND id <> @userId",
                                new { email, userId },
                                tx,
                                cancellationToken: ct
                            )
                        );
                        if (other is not null)
                        {
                            result = LinkResult.EmailInUse;
                            return;
                        }
                    }

                    try
                    {
                        await Exec(
                            "INSERT INTO user_logins (provider, provider_key, user_id, email, email_verified, display_name, created_utc) VALUES (@p, @k, @userId, @email, @verified, @name, @now)",
                            new
                            {
                                p = id.Provider,
                                k = id.ProviderKey,
                                userId,
                                email,
                                verified,
                                name = Truncate(id.DisplayName, 100),
                                now = Now,
                            }
                        );

                        if (email is not null)
                        {
                            await ApplyPrimaryEmailAsync(conn, tx, userId, email, verified, ct);
                        }
                    }
                    catch (Exception ex) when (IsDuplicate(ex))
                    {
                        throw new RaceLostException();
                    }
                },
                ct
            );
        }
        catch (RaceLostException)
        {
            // Lost a race for the same identity (or verified email): report what the winner left behind.
            var winner = await db.QuerySingleOrDefaultAsync<long?>(
                "SELECT user_id FROM user_logins WHERE provider = @p AND provider_key = @k",
                new { p = id.Provider, k = id.ProviderKey },
                ct: ct
            );
            if (winner is null)
            {
                var hasProvider = await db.ExecuteScalarAsync<long?>(
                    "SELECT 1 FROM user_logins WHERE user_id = @userId AND provider = @p",
                    new { userId, p = id.Provider },
                    ct
                );
                return hasProvider is not null ? LinkResult.ProviderAlreadyLinked : LinkResult.EmailInUse;
            }

            return winner == userId ? LinkResult.AlreadyLinkedHere : LinkResult.BelongsToAnotherAccount;
        }

        return result;
    }

    /// <summary>
    /// Removes a login. Refused (false) when it is the account's last way to sign in or does not exist. A set password counts as a
    /// way in only when <paramref name="passwordCounts"/> is true, which the caller passes only while password sign-in is switched
    /// on: with it off a password cannot be used, so unlinking the last provider would lock the user out.
    /// </summary>
    public async Task<bool> UnlinkAsync(long userId, string provider, CancellationToken ct = default, bool passwordCounts = false)
    {
        var removed = false;
        await db.InTransactionAsync(
            async (conn, tx) =>
            {
                removed = false;
                // Lock the user row so two concurrent unlinks cannot both pass the count check.
                await conn.ExecuteScalarAsync<long?>(
                    new CommandDefinition("SELECT id FROM users WHERE id = @userId FOR UPDATE", new { userId }, tx, cancellationToken: ct)
                );
                var count = await conn.ExecuteScalarAsync<long>(
                    new CommandDefinition(
                        "SELECT COUNT(*) FROM user_logins WHERE user_id = @userId",
                        new { userId },
                        tx,
                        cancellationToken: ct
                    )
                );
                // A password counts as a way in too, once it is set and password sign-in is on.
                var passwords = !passwordCounts ? 0 : await conn.ExecuteScalarAsync<long>(
                    new CommandDefinition(
                        "SELECT COUNT(*) FROM user_passwords WHERE user_id = @userId AND password_hash IS NOT NULL",
                        new { userId },
                        tx,
                        cancellationToken: ct
                    )
                );
                if (count + passwords <= 1)
                {
                    return;
                }

                var gone = await conn.QuerySingleOrDefaultAsync<LoginRow>(
                    new CommandDefinition(
                        "SELECT email AS Email FROM user_logins WHERE user_id = @userId AND provider = @provider",
                        new { userId, provider },
                        tx,
                        cancellationToken: ct
                    )
                );
                if (gone is null)
                {
                    return;
                }

                await conn.ExecuteAsync(
                    new CommandDefinition(
                        "DELETE FROM user_logins WHERE user_id = @userId AND provider = @provider",
                        new { userId, provider },
                        tx,
                        cancellationToken: ct
                    )
                );
                removed = true;

                // The primary email must not outlive the login it came from (it would also keep its unique verified slot).
                var primary = await conn.ExecuteScalarAsync<string?>(
                    new CommandDefinition("SELECT email FROM users WHERE id = @userId", new { userId }, tx, cancellationToken: ct)
                );
                if (primary is not null && primary == gone.Email)
                {
                    var next = await conn.QueryFirstOrDefaultAsync<LoginRow>(
                        new CommandDefinition(
                            "SELECT email AS Email, email_verified AS EmailVerified FROM user_logins l WHERE user_id = @userId AND email IS NOT NULL "
                                + "AND NOT (email_verified = 1 AND EXISTS (SELECT 1 FROM users o WHERE o.verified_email = l.email AND o.id <> @userId)) "
                                + "ORDER BY email_verified DESC, created_utc, provider LIMIT 1",
                            new { userId },
                            tx,
                            cancellationToken: ct
                        )
                    );
                    await conn.ExecuteAsync(
                        new CommandDefinition(
                            "UPDATE users SET email = @email, email_verified = @verified WHERE id = @userId",
                            new
                            {
                                userId,
                                email = next?.Email,
                                verified = next?.EmailVerified ?? false,
                            },
                            tx,
                            cancellationToken: ct
                        )
                    );
                }
            },
            ct
        );
        return removed;
    }

    /// <summary>Makes the email held by the given login the account's primary email. False if there is none or it belongs to someone else.</summary>
    public async Task<bool> SetPrimaryEmailFromAsync(long userId, string provider, CancellationToken ct = default)
    {
        var login = await db.QuerySingleOrDefaultAsync<LoginRow>(
            "SELECT provider AS Provider, email AS Email, email_verified AS EmailVerified FROM user_logins WHERE user_id = @userId AND provider = @provider",
            new { userId, provider },
            ct: ct
        );
        if (login?.Email is null)
        {
            return false;
        }

        try
        {
            return await db.ExecuteAsync(
                    "UPDATE users SET email = @email, email_verified = @verified WHERE id = @userId",
                    new
                    {
                        userId,
                        email = login.Email,
                        verified = login.EmailVerified,
                    },
                    ct
                ) > 0;
        }
        catch (Exception ex) when (IsDuplicate(ex))
        {
            return false; // the unique verified_email index says another account owns it
        }
    }

    private const string OwnerRoleFilter =
        "EXISTS (SELECT 1 FROM user_roles ur JOIN roles r ON r.id = ur.role_id WHERE ur.user_id = users.id AND r.role_key = 'owner')";

    /// <summary>Deletes the account. Throws <see cref="OwnerProtectedException"/> for the owner.</summary>
    public async Task DeleteAsync(long userId, CancellationToken ct = default)
    {
        var affected = 0;
        await db.InTransactionAsync(
            async (conn, tx) =>
            {
                affected = await conn.ExecuteAsync(
                    new CommandDefinition(
                        $"DELETE FROM users WHERE id = @userId AND NOT {OwnerRoleFilter}",
                        new { userId },
                        tx,
                        cancellationToken: ct
                    )
                );
                if (affected == 0)
                    return;

                // History stays, detached from the person: no user id, and no IP so it cannot be charged to a guest from the same address.
                await conn.ExecuteAsync(
                    new CommandDefinition(
                        "UPDATE refresh_log SET user_id = NULL, ip = NULL WHERE user_id = @userId",
                        new { userId },
                        tx,
                        cancellationToken: ct
                    )
                );
                await conn.ExecuteAsync(
                    new CommandDefinition(
                        "UPDATE stored_resources SET refreshed_by_user_id = NULL WHERE refreshed_by_user_id = @userId",
                        new { userId },
                        tx,
                        cancellationToken: ct
                    )
                );
            },
            ct
        );
        if (affected == 0 && await IsOwnerAsync(userId, ct))
        {
            throw new OwnerProtectedException();
        }
    }

    /// <summary>Bans or unbans the account (and rotates its stamp). Throws <see cref="OwnerProtectedException"/> when banning the owner.</summary>
    public async Task SetBannedAsync(long userId, bool banned, CancellationToken ct = default)
    {
        var guard = banned ? $" AND NOT {OwnerRoleFilter}" : "";
        var affected = await db.ExecuteAsync(
            $"UPDATE users SET banned_utc = @banned, security_stamp = @stamp WHERE id = @userId{guard}",
            new
            {
                userId,
                banned = banned ? Now : (DateTime?)null,
                stamp = NewStamp(),
            },
            ct
        );
        if (affected == 0 && banned && await IsOwnerAsync(userId, ct))
        {
            throw new OwnerProtectedException();
        }
    }

    // ---------------------------------------------------------------- owner --
    private const string OwnerRoleId = "(SELECT id FROM roles WHERE role_key = 'owner')";

    public async Task<bool> OwnerExistsAsync(CancellationToken ct = default) =>
        await db.ExecuteScalarAsync<long>($"SELECT COUNT(*) FROM user_roles WHERE role_id = {OwnerRoleId}", null, ct) > 0;

    /// <summary>The account holding the owner role, or null when none does.</summary>
    public async Task<long?> OwnerIdAsync(CancellationToken ct = default) =>
        await db.ExecuteScalarAsync<long?>(
            $"SELECT user_id FROM user_roles WHERE role_id = {OwnerRoleId} ORDER BY user_id LIMIT 1",
            null,
            ct
        );

    public async Task<bool> IsOwnerAsync(long userId, CancellationToken ct = default) =>
        await db.ExecuteScalarAsync<long>(
            $"SELECT COUNT(*) FROM user_roles WHERE user_id = @userId AND role_id = {OwnerRoleId}",
            new { userId },
            ct
        ) > 0;

    /// <summary>
    /// Makes the account the owner if there is none. Call only after the owner password has been verified. The owner role row is
    /// locked for the transaction, so two simultaneous claims cannot both win.
    /// </summary>
    public async Task<ClaimOwnerResult> ClaimOwnerAsync(long userId, CancellationToken ct = default)
    {
        var result = ClaimOwnerResult.Claimed;
        await db.InTransactionAsync(
            async (conn, tx) =>
            {
                result = ClaimOwnerResult.Claimed;
                var roleId = await LockOwnerRoleAsync(conn, tx, ct);
                var holders = await conn.ExecuteScalarAsync<long>(
                    new CommandDefinition(
                        "SELECT COUNT(*) FROM (SELECT user_id FROM user_roles WHERE role_id = @roleId FOR UPDATE) h",
                        new { roleId },
                        tx,
                        cancellationToken: ct
                    )
                );
                if (holders > 0)
                {
                    result = ClaimOwnerResult.OwnerAlreadyExists;
                    return;
                }

                var active = await conn.ExecuteScalarAsync<long?>(
                    new CommandDefinition(
                        "SELECT id FROM users WHERE id = @userId AND banned_utc IS NULL FOR UPDATE",
                        new { userId },
                        tx,
                        cancellationToken: ct
                    )
                );
                if (active is null)
                {
                    result = ClaimOwnerResult.NotAllowed; // banned or deleted mid-claim
                    return;
                }

                await conn.ExecuteAsync(
                    new CommandDefinition(
                        "INSERT INTO user_roles (user_id, role_id) VALUES (@userId, @roleId)",
                        new { userId, roleId },
                        tx,
                        cancellationToken: ct
                    )
                );
                await DropManagerRoleAsync(conn, tx, userId, ct);
            },
            ct
        );
        return result;
    }

    /// <summary>Moves the owner role from <paramref name="fromUserId"/> to <paramref name="toUserId"/> in one transaction; the old owner keeps the user role.</summary>
    public async Task TransferOwnerAsync(long fromUserId, long toUserId, CancellationToken ct = default)
    {
        if (fromUserId == toUserId)
        {
            throw new InvalidOperationException("Ownership cannot be transferred to its current holder.");
        }

        await db.InTransactionAsync(
            async (conn, tx) =>
            {
                var roleId = await LockOwnerRoleAsync(conn, tx, ct);
                var holders = (
                    await conn.QueryAsync<long>(
                        new CommandDefinition(
                            "SELECT user_id FROM user_roles WHERE role_id = @roleId FOR UPDATE",
                            new { roleId },
                            tx,
                            cancellationToken: ct
                        )
                    )
                ).ToList();
                if (!holders.Contains(fromUserId))
                {
                    throw new InvalidOperationException("Only the current owner can transfer ownership.");
                }

                await RequireActiveUserAsync(conn, tx, toUserId, ct);
                // The former owner's other sessions still carry the owner role claim; a new stamp has them rejected at the next validation.
                await conn.ExecuteAsync(
                    new CommandDefinition(
                        "UPDATE users SET security_stamp = @stamp WHERE id = @fromUserId",
                        new { fromUserId, stamp = NewStamp() },
                        tx,
                        cancellationToken: ct
                    )
                );
                await conn.ExecuteAsync(
                    new CommandDefinition(
                        "DELETE FROM user_roles WHERE user_id = @fromUserId AND role_id = @roleId",
                        new { fromUserId, roleId },
                        tx,
                        cancellationToken: ct
                    )
                );
                await conn.ExecuteAsync(
                    new CommandDefinition(
                        "INSERT INTO user_roles (user_id, role_id) VALUES (@toUserId, @roleId)",
                        new { toUserId, roleId },
                        tx,
                        cancellationToken: ct
                    )
                );
                // The owner never also holds the manager role.
                await DropManagerRoleAsync(conn, tx, toUserId, ct);
            },
            ct
        );
    }

    // ---------------------------------------------------------------- manager --
    /// <summary>Whether the account holds the manager role.</summary>
    public async Task<bool> IsManagerAsync(long userId, CancellationToken ct = default) =>
        await db.ExecuteScalarAsync<long>(
            "SELECT COUNT(*) FROM user_roles ur JOIN roles r ON r.id = ur.role_id WHERE ur.user_id = @userId AND r.role_key = 'manager'",
            new { userId },
            ct
        ) > 0;

    /// <summary>
    /// Gives or takes the manager role and rotates the account's security stamp when the role changed, so open sessions pick the new
    /// role up at the next validation. Throws <see cref="OwnerProtectedException"/> when making the owner a manager, and
    /// <see cref="InvalidOperationException"/> for a missing or banned account. Returns false when nothing changed. The owner role row
    /// is locked first so this cannot interleave with an ownership transfer.
    /// </summary>
    public async Task<bool> SetManagerAsync(long userId, bool manager, CancellationToken ct = default)
    {
        var changed = false;
        await db.InTransactionAsync(
            async (conn, tx) =>
            {
                changed = false;
                var ownerRoleId = await LockOwnerRoleAsync(conn, tx, ct);
                var exists = await conn.ExecuteScalarAsync<long?>(
                    new CommandDefinition(
                        "SELECT id FROM users WHERE id = @userId FOR UPDATE",
                        new { userId },
                        tx,
                        cancellationToken: ct
                    )
                );
                if (exists is null)
                    throw new InvalidOperationException("That account does not exist.");

                if (manager)
                {
                    var isOwner = await conn.ExecuteScalarAsync<long>(
                        new CommandDefinition(
                            "SELECT COUNT(*) FROM user_roles WHERE user_id = @userId AND role_id = @ownerRoleId",
                            new { userId, ownerRoleId },
                            tx,
                            cancellationToken: ct
                        )
                    );
                    if (isOwner > 0)
                        throw new OwnerProtectedException();

                    var banned = await conn.ExecuteScalarAsync<long>(
                        new CommandDefinition(
                            "SELECT COUNT(*) FROM users WHERE id = @userId AND banned_utc IS NOT NULL",
                            new { userId },
                            tx,
                            cancellationToken: ct
                        )
                    );
                    if (banned > 0)
                        throw new InvalidOperationException("That account is banned.");

                    var added = await conn.ExecuteAsync(
                        new CommandDefinition(
                            "INSERT IGNORE INTO user_roles (user_id, role_id) SELECT @userId, id FROM roles WHERE role_key = 'manager'",
                            new { userId },
                            tx,
                            cancellationToken: ct
                        )
                    );
                    if (added > 0)
                    {
                        changed = true;
                        await BumpStampAsync(conn, tx, userId, ct);
                    }
                }
                else
                {
                    changed = await DropManagerRoleAsync(conn, tx, userId, ct);
                }
            },
            ct
        );
        return changed;
    }

    /// <summary>Removes the manager role inside the caller's transaction and rotates the stamp when it was held.</summary>
    private static async Task<bool> DropManagerRoleAsync(MySqlConnection conn, MySqlTransaction tx, long userId, CancellationToken ct)
    {
        var removed = await conn.ExecuteAsync(
            new CommandDefinition(
                "DELETE ur FROM user_roles ur JOIN roles r ON r.id = ur.role_id WHERE ur.user_id = @userId AND r.role_key = 'manager'",
                new { userId },
                tx,
                cancellationToken: ct
            )
        );
        if (removed == 0)
            return false;

        await BumpStampAsync(conn, tx, userId, ct);
        return true;
    }

    private static Task BumpStampAsync(MySqlConnection conn, MySqlTransaction tx, long userId, CancellationToken ct) =>
        conn.ExecuteAsync(
            new CommandDefinition("UPDATE users SET security_stamp = @stamp WHERE id = @userId", new { userId, stamp = NewStamp() }, tx, cancellationToken: ct)
        );

    private static Task<int> LockOwnerRoleAsync(MySqlConnection conn, MySqlTransaction tx, CancellationToken ct) =>
        conn.ExecuteScalarAsync<int>(
            new CommandDefinition("SELECT id FROM roles WHERE role_key = 'owner' FOR UPDATE", transaction: tx, cancellationToken: ct)
        );

    private static async Task RequireActiveUserAsync(MySqlConnection conn, MySqlTransaction tx, long userId, CancellationToken ct)
    {
        var ok = await conn.ExecuteScalarAsync<long?>(
            new CommandDefinition(
                "SELECT id FROM users WHERE id = @userId AND banned_utc IS NULL FOR UPDATE",
                new { userId },
                tx,
                cancellationToken: ct
            )
        );
        if (ok is null)
        {
            throw new InvalidOperationException("That account does not exist or is banned.");
        }
    }

    /// <summary>The account's current role keys (empty when it no longer exists).</summary>
    public async Task<IReadOnlyList<string>> GetRolesAsync(long userId, CancellationToken ct = default) =>
        await db.QueryAsync<string>(
            "SELECT r.role_key FROM user_roles ur JOIN roles r ON r.id = ur.role_id WHERE ur.user_id = @userId ORDER BY r.id",
            new { userId },
            ct: ct
        );

    /// <summary>The current security stamp, or null when the user is deleted or banned.</summary>
    public async Task<string?> GetStampAsync(long userId, CancellationToken ct = default) =>
        await db.QuerySingleOrDefaultAsync<string>(
            "SELECT security_stamp FROM users WHERE id = @userId AND banned_utc IS NULL",
            new { userId },
            ct: ct
        );

    public async Task TouchLastSeenAsync(long userId, CancellationToken ct = default) =>
        await db.ExecuteAsync("UPDATE users SET last_seen_utc = @now WHERE id = @userId", new { userId, now = Now }, ct);

    /// <summary>Refreshes a login's stored details from a fresh identity, then applies the primary-email rule.</summary>
    private async Task RefreshLoginAsync(
        MySqlConnection conn,
        MySqlTransaction tx,
        long userId,
        ExternalIdentity id,
        string? email,
        bool verified,
        CancellationToken ct
    )
    {
        await conn.ExecuteAsync(
            new CommandDefinition(
                "UPDATE user_logins SET email = COALESCE(@email, email), email_verified = IF(@email IS NULL, email_verified, @verified), display_name = COALESCE(@name, display_name) "
                    + "WHERE provider = @p AND provider_key = @k",
                new
                {
                    email,
                    verified,
                    name = Truncate(id.DisplayName, 100),
                    p = id.Provider,
                    k = id.ProviderKey,
                },
                tx,
                cancellationToken: ct
            )
        );
        if (email is not null)
        {
            await ApplyPrimaryEmailAsync(conn, tx, userId, email, verified, ct);
        }
    }

    /// <summary>A verified email replaces a missing/unverified primary (unless another account owns it); an unverified one only fills a gap.</summary>
    private static Task<int> ApplyPrimaryEmailAsync(
        MySqlConnection conn,
        MySqlTransaction tx,
        long userId,
        string email,
        bool verified,
        CancellationToken ct
    ) =>
        conn.ExecuteAsync(
            new CommandDefinition(
                verified
                    ? "UPDATE users SET email = @email, email_verified = 1 WHERE id = @userId AND (email IS NULL OR email_verified = 0) "
                        + "AND NOT EXISTS (SELECT 1 FROM (SELECT id FROM users WHERE verified_email = @email AND id <> @userId) o)"
                    : "UPDATE users SET email = @email, email_verified = 0 WHERE id = @userId AND email IS NULL",
                new { email, userId },
                tx,
                cancellationToken: ct
            )
        );

    private static string NewStamp() => Guid.NewGuid().ToString("N");

    private static string? Truncate(string? s, int max) =>
        s is null ? null
        : s.Length <= max ? s
        : s[..max];
}
