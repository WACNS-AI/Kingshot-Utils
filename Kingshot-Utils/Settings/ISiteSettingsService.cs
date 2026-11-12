namespace Kingshot_Utils.Settings;

public interface ISiteSettingsService
{
    Task<SiteSettings> GetAsync(CancellationToken ct = default);
    Task SaveAsync(SiteSettings settings, CancellationToken ct = default);
}
