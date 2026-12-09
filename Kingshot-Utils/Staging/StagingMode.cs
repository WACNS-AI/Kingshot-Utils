namespace Kingshot_Utils.Staging;

/// <summary>
/// Whether this node is the staging copy of the site (<c>Staging:Enabled</c>, in Docker <c>Staging__Enabled=true</c>). It is an
/// environment switch on purpose, never an admin setting: the staging database is a copy of live, so any switch stored in the
/// data would arrive switched on. When on, nothing leaves the server as the live site would: no outward HTTP (MightPulse, the
/// game's gift-code pages, push, Discord, images), no background jobs, and every page carries a "STAGING" strip.
/// <c>Staging:AllowedHosts</c> (comma-separated host names, also environment only) lets chosen hosts through.
/// </summary>
public sealed class StagingMode
{
    public const string EnabledKey = "Staging:Enabled";
    public const string AllowedHostsKey = "Staging:AllowedHosts";

    public static readonly StagingMode Off = new(false, []);

    private readonly HashSet<string> _allowedHosts;

    public StagingMode(bool enabled, IEnumerable<string> allowedHosts)
    {
        Enabled = enabled;
        _allowedHosts = new HashSet<string>(
            allowedHosts.Select(h => h.Trim().TrimEnd('.')).Where(h => h.Length > 0),
            StringComparer.OrdinalIgnoreCase
        );
    }

    public bool Enabled { get; }

    public IReadOnlyCollection<string> AllowedHosts => _allowedHosts;

    public static bool IsOn(IConfiguration configuration) => configuration.GetValue(EnabledKey, false);

    public static StagingMode FromConfiguration(IConfiguration configuration) =>
        new(IsOn(configuration), (configuration[AllowedHostsKey] ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries));

    /// <summary>
    /// True when a request to <paramref name="uri"/> may leave: always on live; on staging only to this machine (loopback)
    /// or to a host named in <see cref="AllowedHostsKey"/>. A relative or missing address is refused on staging.
    /// </summary>
    public bool AllowsRequestTo(Uri? uri)
    {
        if (!Enabled)
            return true;
        if (uri is null || !uri.IsAbsoluteUri)
            return false;
        if (uri.IsLoopback)
            return true;
        return _allowedHosts.Contains(uri.IdnHost.TrimEnd('.'));
    }
}
