using MySqlConnector;

namespace Kingshot_Utils.Data;

public sealed class DbOptions
{
    public const int CommandTimeoutSeconds = 120;

    public required string ConnectionString { get; init; }
    public string? ReadOnlyConnectionString { get; init; }

    /// <summary>
    /// Binds ConnectionStrings:Default and ConnectionStrings:ReadOnly (falls back to Default).
    /// Both are normalized to utf8mb4 with user variables allowed.
    /// </summary>
    public static DbOptions FromConfiguration(IConfiguration configuration)
    {
        var def = configuration["ConnectionStrings:Default"];
        if (string.IsNullOrWhiteSpace(def))
        {
            throw new InvalidOperationException(
                "ConnectionStrings:Default is not configured. Set it with user-secrets in development "
                    + "(dotnet user-secrets set \"ConnectionStrings:Default\" \"Server=...;Database=...;User ID=...;Password=...\") "
                    + "or the environment variable ConnectionStrings__Default in production."
            );
        }

        var ro = configuration["ConnectionStrings:ReadOnly"];
        return new DbOptions
        {
            ConnectionString = Normalize(def),
            ReadOnlyConnectionString = Normalize(string.IsNullOrWhiteSpace(ro) ? def : ro),
        };
    }

    private static string Normalize(string connectionString)
    {
        var builder = new MySqlConnectionStringBuilder(connectionString)
        {
            CharacterSet = "utf8mb4",
            AllowUserVariables = true,
            DateTimeKind = MySqlDateTimeKind.Utc, // every DATETIME is stored as UTC; reads must say so (the "O" format then ends in Z)
            DefaultCommandTimeout = CommandTimeoutSeconds,
        };
        return builder.ConnectionString;
    }
}
