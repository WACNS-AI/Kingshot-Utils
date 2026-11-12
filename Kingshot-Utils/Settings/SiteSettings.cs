namespace Kingshot_Utils.Settings;

public sealed record SiteSettings
{
    public int? HomeKingdomId { get; init; } = null;
    public string? HomeAllianceTag { get; init; } = null;
    public string SiteName { get; init; } = "Kingshot Utils";
    public string? Banner { get; init; } = null;
    public IReadOnlyList<string> EnabledCultures { get; init; } = ["en", "ar"];
    public string DefaultCulture { get; init; } = "en";
    public int InteractiveDailyReserve { get; init; } = 3000;
    public int PerIpPermitsPerMinute { get; init; } = 30;
    public bool CachedOnlyMode { get; init; } = false;
}
