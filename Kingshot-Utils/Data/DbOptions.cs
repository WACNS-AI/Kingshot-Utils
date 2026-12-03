using MySqlConnector;

namespace Kingshot_Utils.Data;

public sealed class DbOptions
{
    public const int DefaultWebPoolSize = 40;
    public const int DefaultBackgroundPoolSize = 30;
    public const int DefaultWebCommandTimeoutSeconds = 30;
    public const int DefaultBackgroundCommandTimeoutSeconds = 120;

    /// <summary>
    /// The smallest background pool. The job leader keeps one connection for the whole run (the lock), so a pool of one
    /// would leave every other background query waiting for a connection that is never released.
    /// </summary>
    public const int MinBackgroundPoolSize = 4;

    /// <summary>
    /// Pools are keyed by the exact connection string, so each lane's string carries its own application name. Two lanes
    /// configured with the same size and timeout would otherwise produce identical strings and share one pool.
    /// The name also appears on the server as the program_name connection attribute.
    /// </summary>
    public const string WebApplicationName = "Kingshot-Utils web";
    public const string BackgroundApplicationName = "Kingshot-Utils background";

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
    /// (Db:BackgroundPoolSize, at least <see cref="MinBackgroundPoolSize"/>, and Db:BackgroundCommandTimeoutSeconds). All are
    /// normalized to utf8mb4 with user variables allowed.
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

        var webPool = ReadAtLeast(configuration, "Db:WebPoolSize", DefaultWebPoolSize, 1);
        var backgroundPool = ReadAtLeast(configuration, "Db:BackgroundPoolSize", DefaultBackgroundPoolSize, MinBackgroundPoolSize);
        var webTimeout = ReadAtLeast(configuration, "Db:WebCommandTimeoutSeconds", DefaultWebCommandTimeoutSeconds, 1);
        var backgroundTimeout = ReadAtLeast(configuration, "Db:BackgroundCommandTimeoutSeconds", DefaultBackgroundCommandTimeoutSeconds, 1);

        var ro = configuration["ConnectionStrings:ReadOnly"];
        return new DbOptions
        {
            ConnectionString = Normalize(def, webPool, webTimeout, WebApplicationName),
            ReadOnlyConnectionString = Normalize(string.IsNullOrWhiteSpace(ro) ? def : ro, webPool, webTimeout, WebApplicationName),
            BackgroundConnectionString = Normalize(def, backgroundPool, backgroundTimeout, BackgroundApplicationName),
            BackgroundPoolSize = backgroundPool,
        };
    }

    /// <summary>Reads a pool size or timeout that must be at least <paramref name="minimum"/>; anything smaller fails fast with the key named.</summary>
    private static int ReadAtLeast(IConfiguration configuration, string key, int fallback, int minimum)
    {
        var value = configuration.GetValue(key, fallback);
        return value >= minimum ? value : throw new InvalidOperationException($"{key} must be at least {minimum} (it is {value}).");
    }

    private static string Normalize(string connectionString, int poolSize, int commandTimeoutSeconds, string applicationName)
    {
        var builder = new MySqlConnectionStringBuilder(connectionString)
        {
            CharacterSet = "utf8mb4",
            AllowUserVariables = true,
            DateTimeKind = MySqlDateTimeKind.Utc, // every DATETIME is stored as UTC; reads must say so (the "O" format then ends in Z)
            DefaultCommandTimeout = (uint)commandTimeoutSeconds,
            MaximumPoolSize = (uint)poolSize,
            ApplicationName = applicationName,
        };
        return builder.ConnectionString;
    }
}
