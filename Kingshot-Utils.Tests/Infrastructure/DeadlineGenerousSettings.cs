using Kingshot_Utils.Settings;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Infrastructure;

/// <summary>
/// A slow shared database (CI stalls for many seconds) must not turn a test's page into the 503 "taking too long" page. A
/// test site therefore reads each request deadline as its maximum whenever the stored value is still the product default;
/// a test that sets a deadline to anything else gets exactly that. The product has no switch for this: the real service
/// does all the work and only the value it hands out is raised. <see cref="SiteFactory.WithRealDeadlines"/> turns it off.
/// </summary>
internal sealed class DeadlineGenerousSettings(ISiteSettingsService inner) : ISiteSettingsService
{
    public static void Install(IServiceCollection services)
    {
        var original = services.Last(d => d.ServiceType == typeof(ISiteSettingsService));
        services.Remove(original);
        services.AddSingleton<ISiteSettingsService>(sp =>
            new DeadlineGenerousSettings(
                (ISiteSettingsService)(
                    original.ImplementationFactory?.Invoke(sp)
                    ?? ActivatorUtilities.CreateInstance(sp, original.ImplementationType!)
                )
            )
        );
    }

    public async Task<SiteSettings> GetAsync(CancellationToken ct = default) => Raise(await inner.GetAsync(ct));

    public SiteSettings? Peek() => inner.Peek() is { } s ? Raise(s) : null;

    public Task SaveAsync(SiteSettings settings, CancellationToken ct = default) => inner.SaveAsync(settings, ct);

    private static SiteSettings Raise(SiteSettings s)
    {
        var defaults = new SiteSettings();
        return s with
        {
            RequestDeadlinePublicSeconds =
                s.RequestDeadlinePublicSeconds == defaults.RequestDeadlinePublicSeconds
                    ? SiteSettings.MaxRequestDeadlinePublicSeconds
                    : s.RequestDeadlinePublicSeconds,
            RequestDeadlineAdminSeconds =
                s.RequestDeadlineAdminSeconds == defaults.RequestDeadlineAdminSeconds
                    ? SiteSettings.MaxRequestDeadlineAdminSeconds
                    : s.RequestDeadlineAdminSeconds,
            RequestDeadlineLongSeconds =
                s.RequestDeadlineLongSeconds == defaults.RequestDeadlineLongSeconds
                    ? SiteSettings.MaxRequestDeadlineLongSeconds
                    : s.RequestDeadlineLongSeconds,
        };
    }
}
