namespace Kingshot_Utils.Settings;

public interface ISiteSettingsService
{
    Task<SiteSettings> GetAsync(CancellationToken ct = default);
    Task SaveAsync(SiteSettings settings, CancellationToken ct = default);

    /// <summary>The last settings loaded, even when expired; null when none has been loaded. Never reads the database.</summary>
    SiteSettings? Peek() => null;
}
