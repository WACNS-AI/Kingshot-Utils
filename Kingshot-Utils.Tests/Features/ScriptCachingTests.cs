using System.Net;
using System.Text.RegularExpressions;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Features;

/// <summary>
/// Pages version the scripts they name (core.js?v=hash, cached for a year). Modules import each other without a version, because Razor
/// cannot add one inside a script, so those imported files must be re-checked on every load: otherwise a deploy could serve a new
/// module that imports a helper the browser still holds from last week.
/// </summary>
public class ScriptCachingTests
{
    private static HttpClient Client(SiteFactory f) => f.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    [Fact]
    public async Task Imported_files_are_revalidated_on_every_load_and_named_scripts_are_cached_for_a_year()
    {
        using var f = new SiteFactory().ConfigureTestServices(s => s.AddSingleton<IMightPulseClient>(new FakeMightPulseClient()));
        var client = Client(f);
        var html = await client.GetStringAsync("/players");
        var core = Regex.Match(html, @"src=""(/js/k/core\.js\?v=[A-Za-z0-9_-]+)""").Groups[1].Value;
        Assert.NotEmpty(core);

        var named = await client.GetAsync(core);
        Assert.Equal(Kingshot_Utils.Security.VersionedAssetCaching.Immutable, named.Headers.CacheControl?.ToString());

        // What core.js imports, as the browser asks for it: no ?v=.
        foreach (var url in new[] { "/js/shared/pending.js", "/js/shared/swap.js", "/js/shared/poll.js" })
        {
            var res = await client.GetAsync(url);
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
            Assert.Equal("text/javascript", res.Content.Headers.ContentType?.MediaType);
            Assert.Equal("no-cache", res.Headers.CacheControl?.ToString());
            Assert.NotNull(res.Headers.ETag);

            // Asked again with its tag, the file is not sent again.
            using var again = new HttpRequestMessage(HttpMethod.Get, url);
            again.Headers.IfNoneMatch.Add(res.Headers.ETag!);
            Assert.Equal(HttpStatusCode.NotModified, (await client.SendAsync(again)).StatusCode);
        }
    }
}
