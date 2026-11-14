using Kingshot_Utils.Data;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Data;

public class MySqlDbTests
{
    private sealed class FakeTransientException : Exception;

    [Fact]
    public async Task Arabic_emoji_and_markup_round_trip_unencoded()
    {
        using var f = new SiteFactory();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        const string value = "<KING> ملك 👑 A&B";

        await db.ExecuteAsync(
            "CREATE TABLE tmp_roundtrip (id INT PRIMARY KEY, name VARCHAR(100) NOT NULL) DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci"
        );
        await db.ExecuteAsync("INSERT INTO tmp_roundtrip (id, name) VALUES (1, @name)", new { name = value });

        var read = await db.QuerySingleOrDefaultAsync<string>("SELECT name FROM tmp_roundtrip WHERE id = 1");
        Assert.Equal(value, read);
    }

    [Fact]
    public async Task Deadlock_1213_is_retried_then_succeeds()
    {
        using var f = new SiteFactory();
        var db = new MySqlDb(f.Services.GetRequiredService<DbOptions>(), ex => ex is FakeTransientException);
        var attempts = 0;

        await db.InTransactionAsync(
            (_, _) =>
            {
                attempts++;
                if (attempts == 1)
                {
                    throw new FakeTransientException();
                }

                return Task.CompletedTask;
            }
        );

        Assert.Equal(2, attempts);
    }

    [Fact]
    public async Task Non_transient_error_is_not_retried_and_propagates()
    {
        using var f = new SiteFactory();
        var db = new MySqlDb(f.Services.GetRequiredService<DbOptions>(), ex => ex is FakeTransientException);
        var attempts = 0;

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            db.InTransactionAsync(
                (_, _) =>
                {
                    attempts++;
                    throw new InvalidOperationException("boom");
                }
            )
        );

        Assert.Equal(1, attempts);
    }

    [Fact]
    public void Default_transient_check_ignores_unrelated_exceptions()
    {
        Assert.False(MySqlDb.IsDeadlockOrLockWait(new InvalidOperationException()));
    }
}
