using MySqlConnector;

namespace Kingshot_Utils.Data;

public sealed class DbOptions
{
    public const int DefaultWebPoolSize = 40;
    public const int DefaultBackgroundPoolSize = 30;
    public const int DefaultWebCommandTimeoutSeconds = 30;
    public const int DefaultBackgroundCommandTimeoutSeconds = 120;

    public required string ConnectionString { get; init; }
    public string? ReadOnlyConnectionString { get; init; }

    /// <summary>
    /// The pool and command timeout background work uses. Null means background work shares <see cref="ConnectionString"/>
    /// (set only when building options by hand; <see cref="FromConfiguration"/> always sets it).
    /// </summary>
    public string? BackgroundConnectionString { get; init; }

    /// <summary>The background pool's maximum size; the crawler reads it to leave room for the other background connections.</summary>
    public int BackgroundPoolSize { get; init; } = DefaultBackgroundPoolSize;

    /// <summary>
    /// Binds ConnectionStrings:Default and ConnectionStrings:ReadOnly (falls back to Default). Pages and read-only reads get
    /// the web pool (Db:WebPoolSize, Db:WebCommandTimeoutSeconds); background work gets its own pool of the same server
    /// (Db:BackgroundPoolSize, Db:BackgroundCommandTimeoutSeconds). All are normalized to utf8mb4 with user variables allowed.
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

        var webPool = configuration.GetValue("Db:WebPoolSize", DefaultWebPoolSize);
        var backgroundPool = configuration.GetValue("Db:BackgroundPoolSize", DefaultBackgroundPoolSize);
        var webTimeout = configuration.GetValue("Db:WebCommandTimeoutSeconds", DefaultWebCommandTimeoutSeconds);
        var backgroundTimeout = configuration.GetValue("Db:BackgroundCommandTimeoutSeconds", DefaultBackgroundCommandTimeoutSeconds);

        var ro = configuration["ConnectionStrings:ReadOnly"];
        return new DbOptions
        {
            ConnectionString = Normalize(def, webPool, webTimeout),
            ReadOnlyConnectionString = Normalize(string.IsNullOrWhiteSpace(ro) ? def : ro, webPool, webTimeout),
            BackgroundConnectionString = Normalize(def, backgroundPool, backgroundTimeout),
            BackgroundPoolSize = backgroundPool,
        };
    }

    private static string Normalize(string connectionString, int poolSize, int commandTimeoutSeconds)
    {
        var builder = new MySqlConnectionStringBuilder(connectionString)
        {
            CharacterSet = "utf8mb4",
            AllowUserVariables = true,
            DateTimeKind = MySqlDateTimeKind.Utc, // every DATETIME is stored as UTC; reads must say so (the "O" format then ends in Z)
            DefaultCommandTimeout = (uint)commandTimeoutSeconds,
            MaximumPoolSize = (uint)poolSize,
        };
        return builder.ConnectionString;
    }
}
