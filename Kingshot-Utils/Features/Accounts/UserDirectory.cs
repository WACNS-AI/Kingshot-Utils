using Kingshot_Utils.Data;

namespace Kingshot_Utils.Features.Accounts;

public sealed record UserListRow(
    long Id,
    string DisplayName,
    string? AvatarUrl,
    string? Email,
    bool EmailVerified,
    DateTime CreatedUtc,
    DateTime? LastSeenUtc,
    DateTime? BannedUtc,
    bool IsOwner,
    string Providers,
    int? PlanId,
    DateTime? PlanEndsUtc,
    int Refreshes24h = 0,
    string? PasswordEmail = null,
    bool HasPassword = false,
    DateTime? PasswordLinkExpiresUtc = null,
    bool IsManager = false,
    string? LinkedGovernorId = null,
    string? VerificationMethod = null,
    DateTime? VerifiedUtc = null
);

public sealed record UserPage(IReadOnlyList<UserListRow> Rows, int Total, int Page, int PageSize)
{
    public int PageCount => Math.Max(1, (Total + PageSize - 1) / PageSize);
}

/// <summary>Read-only listing and search of accounts for the owner's Users page. Contains emails: never expose on a public page.</summary>
public sealed class UserDirectory(IMySqlDb db, TimeProvider time)
{
    public const int PageSize = 50;

    private sealed class Row
    {
        public long Id { get; set; }
        public string DisplayName { get; set; } = "";
        public string? AvatarUrl { get; set; }
        public string? Email { get; set; }
        public bool EmailVerified { get; set; }
        public DateTime CreatedUtc { get; set; }
        public DateTime? LastSeenUtc { get; set; }
        public DateTime? BannedUtc { get; set; }
        public bool IsOwner { get; set; }
        public string? Providers { get; set; }
        public int? PlanId { get; set; }
        public DateTime? PlanEndsUtc { get; set; }
        public int Refreshes24h { get; set; }
        public string? PasswordEmail { get; set; }
        public bool HasPassword { get; set; }
        public DateTime? PasswordLinkExpiresUtc { get; set; }
        public bool IsManager { get; set; }
        public string? LinkedGovernorId { get; set; }
        public string? VerificationMethod { get; set; }
        public DateTime? VerifiedUtc { get; set; }
    }

    /// <summary>Accounts whose display name, primary email or any login email contains <paramref name="query"/> (all of them when blank), newest first.</summary>
    public async Task<UserPage> SearchAsync(string? query, int page, CancellationToken ct = default)
    {
        query = query?.Trim();
        var pattern = string.IsNullOrEmpty(query) ? null : "%" + EscapeLike(query) + "%";
        var now = time.GetUtcNow().UtcDateTime;

        const string where =
            "(@pattern IS NULL OR u.display_name LIKE @pattern OR u.email LIKE @pattern "
            + "OR EXISTS (SELECT 1 FROM user_logins sl WHERE sl.user_id = u.id AND sl.email LIKE @pattern) "
            + "OR EXISTS (SELECT 1 FROM user_passwords sp WHERE sp.user_id = u.id AND sp.email LIKE @pattern))";

        var total = await db.ExecuteScalarAsync<int>($"SELECT COUNT(*) FROM users u WHERE {where}", new { pattern }, ct);
        page = Math.Clamp(page, 1, Math.Max(1, (total + PageSize - 1) / PageSize));
        var rows = await db.QueryAsync<Row>(
            "SELECT u.id AS Id, u.display_name AS DisplayName, u.avatar_url AS AvatarUrl, u.email AS Email, u.email_verified AS EmailVerified, "
                + "u.created_utc AS CreatedUtc, u.last_seen_utc AS LastSeenUtc, u.banned_utc AS BannedUtc, "
                + "EXISTS (SELECT 1 FROM user_roles ur JOIN roles r ON r.id = ur.role_id WHERE ur.user_id = u.id AND r.role_key = 'owner') AS IsOwner, "
                + "EXISTS (SELECT 1 FROM user_roles ur JOIN roles r ON r.id = ur.role_id WHERE ur.user_id = u.id AND r.role_key = 'manager') AS IsManager, "
                + "(SELECT GROUP_CONCAT(l.provider ORDER BY l.provider SEPARATOR ',') FROM user_logins l WHERE l.user_id = u.id) AS Providers, "
                + "(SELECT gl.governor_id FROM governor_links gl WHERE gl.user_id = u.id) AS LinkedGovernorId, "
                + "(SELECT gv.method FROM governor_verifications gv JOIN governor_links gl ON gl.user_id = gv.user_id AND gl.governor_id = gv.governor_id WHERE gv.user_id = u.id AND gv.revoked_utc IS NULL) AS VerificationMethod, "
                + "(SELECT gv.verified_utc FROM governor_verifications gv JOIN governor_links gl ON gl.user_id = gv.user_id AND gl.governor_id = gv.governor_id WHERE gv.user_id = u.id AND gv.revoked_utc IS NULL) AS VerifiedUtc, "
                + "up.plan_id AS PlanId, up.ends_utc AS PlanEndsUtc, "
                + "pw.email AS PasswordEmail, pw.password_hash IS NOT NULL AS HasPassword, "
                + "(SELECT MAX(l.expires_utc) FROM password_links l WHERE l.user_id = u.id AND l.used_utc IS NULL AND l.revoked_utc IS NULL AND l.expires_utc > @now) AS PasswordLinkExpiresUtc, "
                + $"(SELECT COUNT(*) FROM refresh_log rl WHERE rl.user_id = u.id AND rl.requested_utc > @since AND rl.outcome IN {Kingshot_Utils.MightPulse.Storage.RefreshService.CountedOutcomesSql}) AS Refreshes24h "
                + "FROM users u LEFT JOIN user_plans up ON up.user_id = u.id AND up.starts_utc <= @now AND (up.ends_utc IS NULL OR up.ends_utc > @now) "
                + "LEFT JOIN user_passwords pw ON pw.user_id = u.id "
                + $"WHERE {where} ORDER BY u.id DESC LIMIT @take OFFSET @skip",
            new
            {
                pattern,
                now,
                since = now - TimeSpan.FromHours(24),
                take = PageSize,
                skip = (page - 1) * PageSize,
            },
            ct: ct
        );

        return new UserPage(
            rows.Select(r => new UserListRow(
                    r.Id,
                    r.DisplayName,
                    r.AvatarUrl,
                    r.Email,
                    r.EmailVerified,
                    r.CreatedUtc,
                    r.LastSeenUtc,
                    r.BannedUtc,
                    r.IsOwner,
                    r.Providers ?? "",
                    r.PlanId,
                    r.PlanEndsUtc,
                    r.Refreshes24h,
                    r.PasswordEmail,
                    r.HasPassword,
                    r.PasswordLinkExpiresUtc,
                    r.IsManager,
                    r.LinkedGovernorId,
                    r.VerificationMethod,
                    r.VerifiedUtc is { } v ? DateTime.SpecifyKind(v, DateTimeKind.Utc) : null
                ))
                .ToList(),
            total,
            page,
            PageSize
        );
    }

    private static string EscapeLike(string s) => s.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
}
