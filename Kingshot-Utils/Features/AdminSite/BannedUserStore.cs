using Kingshot_Utils.Data;

namespace Kingshot_Utils.Features.AdminSite;

/// <summary>The accounts the owner has banned: the rows of <c>users</c> that have a <c>banned_utc</c>.</summary>
public sealed class BannedUserStore(IMySqlDb db)
{
    /// <summary>Every banned account, the most recently banned first.</summary>
    public async Task<IReadOnlyList<BannedAccount>> ListAsync(CancellationToken ct = default)
    {
        var rows = await db.QueryAsync<BannedRow>(
            "SELECT id AS Id, display_name AS DisplayName, banned_utc AS BannedUtc FROM users WHERE banned_utc IS NOT NULL ORDER BY banned_utc DESC",
            readOnly: true,
            ct: ct
        );
        return rows.Select(b => new BannedAccount(b.Id, b.DisplayName, DateTime.SpecifyKind(b.BannedUtc, DateTimeKind.Utc))).ToList();
    }

    private sealed class BannedRow
    {
        public long Id { get; set; }
        public string DisplayName { get; set; } = "";
        public DateTime BannedUtc { get; set; }
    }
}
