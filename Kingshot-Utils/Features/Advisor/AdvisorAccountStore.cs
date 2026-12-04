using Kingshot_Utils.Data;

namespace Kingshot_Utils.Features.Advisor;

/// <summary>The advisor page's saved form: one JSON document per signed-in user, in <c>advisor_accounts</c>.</summary>
public sealed class AdvisorAccountStore(IMySqlDb db)
{
    /// <summary>The user's saved account as stored, or null when they have not saved one yet.</summary>
    public Task<string?> GetJsonAsync(long userId, CancellationToken ct = default) =>
        db.ExecuteScalarAsync<string>("SELECT account_json FROM advisor_accounts WHERE user_id = @userId", new { userId }, ct);

    /// <summary>Saves the user's account, replacing the earlier one.</summary>
    public Task SaveJsonAsync(long userId, string json, CancellationToken ct = default) =>
        db.ExecuteAsync(
            """
            INSERT INTO advisor_accounts (user_id, account_json) VALUES (@userId, @json)
            ON DUPLICATE KEY UPDATE account_json = @json
            """,
            new { userId, json },
            ct
        );
}
