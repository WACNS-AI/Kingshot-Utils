using System.Net;
using System.Security.Claims;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.Transfers;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Keys;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.Feeds;

/// <summary>A test site with a fake game API, a fake clock and one key, plus a request to run feed reads in.</summary>
internal sealed class FeedTestSite : IDisposable
{
    public static readonly DateTimeOffset T0 = new(2026, 11, 12, 10, 0, 0, TimeSpan.Zero);

    public FakeMightPulseClient Fake { get; } = new();
    public FakeTimeProvider Clock { get; } = new(T0);
    public SiteFactory Site { get; }

    public FeedTestSite(bool withKey = true)
    {
        var keys = new FakeApiKeyStore();
        if (withKey)
            keys.Add(1);
        Site = new SiteFactory().ConfigureTestServices(s =>
        {
            s.AddSingleton<IMightPulseClientFactory>(new FakeMightPulseClientFactory(Fake));
            s.AddSingleton<IApiKeyStore>(keys);
            s.AddSingleton<TimeProvider>(Clock);
        });
    }

    public T Get<T>()
        where T : notnull => Site.Services.GetRequiredService<T>();

    public VisitorFetchLane Lane => Get<VisitorFetchLane>();

    public async Task SetSiteAsync(Func<SiteSettings, SiteSettings> change)
    {
        var site = Get<ISiteSettingsService>();
        await site.SaveAsync(change(await site.GetAsync()));
    }

    public async Task SetAsync(string key, string json) => Assert.True((await Get<ISettings>().SetAsync(key, json, "test")).Ok, key);

    public Task TransfersOnAsync() => SetAsync(TransferSettings.Enabled.Key, "true");

    /// <summary>
    /// Runs <paramref name="work"/> inside a request of its own, as a page would: the ambient <see cref="HttpContext"/> and its
    /// request services.
    /// </summary>
    public async Task<T> InRequestAsync<T>(
        Func<IServiceProvider, HttpContext, Task<T>> work,
        string ip = "10.0.0.1",
        string? userAgent = null,
        bool owner = false
    )
    {
        await using var scope = Site.Services.CreateAsyncScope();
        var http = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        http.Connection.RemoteIpAddress = IPAddress.Parse(ip);
        if (userAgent is not null)
            http.Request.Headers.UserAgent = userAgent;
        if (owner)
            http.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Role, Roles.Owner)], "test"));
        Get<IHttpContextAccessor>().HttpContext = http;
        return await work(scope.ServiceProvider, http);
    }

    public static TaskCompletionSource Gate() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    public void Dispose() => Site.Dispose();
}
