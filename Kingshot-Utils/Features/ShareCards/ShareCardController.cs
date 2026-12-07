using System.Collections.Concurrent;
using Kingshot_Utils.Localization;
using Microsoft.AspNetCore.Authorization;
using Kingshot_Utils.Features.Access;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Kingshot_Utils.Features.ShareCards;

/// <summary>
/// The 1200x630 link-preview images of a player and of an alliance. Data comes from the stored copies and the search index
/// only. An unknown or removed entity, a feature an anonymous visitor may not open, a bad id, or a failing store gets the
/// site's default image (still a 200), so a link preview never breaks and a card never shows what its page would hide.
/// </summary>
[AllowAnonymous]
[EnableRateLimiting(LiveApiRateLimiting.ImagesPolicyName)]
public sealed class ShareCardController(
    IShareCardSource source,
    IShareCardGate gate,
    ShareCardProducer producer,
    SafeSiteSettings settings,
    IWebHostEnvironment env,
    ILogger<ShareCardController>? logger = null
) : Controller
{
    private const string CacheControl = "public, max-age=3600";
    private static readonly ConcurrentDictionary<string, byte[]> DefaultImages = new(StringComparer.Ordinal);

    [HttpGet("/og/player/{id}.png")]
    public Task<IActionResult> Player(string id, CancellationToken ct) =>
        SafeAsync("player.lookup", () => source.PlayerAsync(id, ct), ct);

    [HttpGet("/og/alliance/{kid:int}/{tag}.png")]
    public Task<IActionResult> Alliance(int kid, string tag, CancellationToken ct) =>
        SafeAsync("alliance.lookup", () => source.AllianceAsync(kid, tag, ct), ct);

    private async Task<IActionResult> SafeAsync(string feature, Func<Task<ShareCardFields?>> find, CancellationToken ct)
    {
        try
        {
            var s = await settings.GetAsync(ct);
            // [AllowAnonymous] skips the site-wide sign-in policy, so the switch is honoured here: no data leaves a hidden site.
            // Behind the wall only a feature at the preview level serves its card: the preview page shows it, and unfurl bots are anonymous.
            if (!await gate.AnonymousAllowedAsync(feature, ct) || (s.RequireSignIn && !await gate.IsPreviewAsync(feature, ct)))
                return Default();
            if (await find() is not { } fields)
                return Default();
            var png = await producer.GetAsync(
                fields with { SiteName = s.SiteName },
                TimeSpan.FromHours(s.ShareCardMaxAgeHours),
                s.ShareCardCacheMb * 1024L * 1024L,
                s.ShareCardRenderSlots,
                ct,
                TimeSpan.FromSeconds(s.LiveWaitSeconds)
            );
            return Png(png);
        }
        catch (TimeoutException)
        {
            // No drawing slot freed up in time: a busy site still answers the preview, and the drawing finishes for the cache.
            return Default();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // A link preview must not turn into a 500 because the store or the gate had a bad moment.
            logger?.LogWarning(ex, "Share card for {Feature} failed; serving the default image", feature);
            return Default();
        }
    }

    private IActionResult Default()
    {
        var path = Path.Combine(env.WebRootPath ?? Path.Combine(env.ContentRootPath, "wwwroot"), "img", "k", "og-default.png");
        return Png(DefaultImages.GetOrAdd(path, System.IO.File.ReadAllBytes));
    }

    private IActionResult Png(byte[] bytes)
    {
        Response.Headers.CacheControl = CacheControl;
        return File(bytes, "image/png");
    }
}
