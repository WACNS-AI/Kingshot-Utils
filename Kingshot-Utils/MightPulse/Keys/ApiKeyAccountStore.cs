using Kingshot_Utils.Data;
using MySqlConnector;

namespace Kingshot_Utils.MightPulse.Keys;

public sealed record ApiKeyAccount(int Id, string Name, string GroupKey, long KeyCount);

public sealed class ApiKeyAccountStore(IMySqlDb db)
{
    public Task<IReadOnlyList<ApiKeyAccount>> ListAsync(CancellationToken ct = default) =>
        db.QueryAsync<ApiKeyAccount>(
            "SELECT a.id AS Id, a.name AS Name, a.group_key AS GroupKey, "
                + "(SELECT COUNT(*) FROM api_keys k WHERE k.account_group = a.group_key) AS KeyCount "
                + "FROM api_key_accounts a ORDER BY a.id",
            ct: ct
        );

    public Task<string?> GroupKeyAsync(int accountId, CancellationToken ct = default) =>
        db.QuerySingleOrDefaultAsync<string>(
            "SELECT group_key FROM api_key_accounts WHERE id = @accountId",
            new { accountId }, ct: ct
        );

    public async Task<int> CreateAsync(string name, CancellationToken ct = default)
    {
        var groupKey = "account:" + Guid.NewGuid().ToString("N");
        try
        {
            return await db.ExecuteScalarAsync<int>(
                "INSERT INTO api_key_accounts (group_key, name, created_utc) VALUES (@groupKey, @name, UTC_TIMESTAMP(6)); SELECT LAST_INSERT_ID();",
                new { groupKey, name = name.Trim() }, ct
            );
        }
        catch (MySqlException e) when (e.Number == 1062)
        {
            throw new DuplicateApiKeyAccountException();
        }
    }

    public async Task<bool> RenameAsync(int id, string name, CancellationToken ct = default)
    {
        try
        {
            return await db.ExecuteAsync(
                "UPDATE api_key_accounts SET name = @name WHERE id = @id",
                new { id, name = name.Trim() }, ct
            ) > 0;
        }
        catch (MySqlException e) when (e.Number == 1062)
        {
            throw new DuplicateApiKeyAccountException();
        }
    }

    public Task<int> DeleteEmptyAsync(int id, CancellationToken ct = default) =>
        db.ExecuteAsync(
            "DELETE FROM api_key_accounts WHERE id = @id AND group_key <> 'default' "
                + "AND NOT EXISTS (SELECT 1 FROM api_keys WHERE account_group = api_key_accounts.group_key)",
            new { id }, ct
        );
}

public sealed class DuplicateApiKeyAccountException : Exception { }
