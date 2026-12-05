using Kingshot_Utils.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Features.ShareCards;

/// <summary>
/// The 1200x630 link-preview images of a player and of an alliance. Data comes from the stored copies and the search index
/// only. An unknown or removed entity, a feature an anonymous visitor may not open, or a bad id gets the site's default
/// image (still a 200), so a link preview never breaks and a card never shows what its page would hide.
/// </summary>
[AllowAnonymous]
public sealed class ShareCardController(
    IShareCardSource source,
    IShareCardGate gate,
    ShareCardRenderer renderer,
    ShareCardCache cache,
    SafeSiteSettings settings,
    IWebHostEnvironment env
) : Controller
{
    private const string CacheControl = "public, max-age=3600";
    private static readonly SemaphoreSlim RenderSlots = new(2, 2);

    [HttpGet("/og/player/{id}.png")]
    public async Task<IActionResult> Player(string id, CancellationToken ct)
    {
        if (!await gate.AnonymousAllowedAsync("player.lookup", ct))
            return Default();
        return await CardAsync("player", id, await source.PlayerAsync(id, ct), ct);
    }

    [HttpGet("/og/alliance/{kid:int}/{tag}.png")]
    public async Task<IActionResult> Alliance(int kid, string tag, CancellationToken ct)
    {
        if (!await gate.AnonymousAllowedAsync("alliance.lookup", ct))
            return Default();
        return await CardAsync("alliance", $"{kid}/{tag}", await source.AllianceAsync(kid, tag, ct), ct);
    }

    private async Task<IActionResult> CardAsync(string kind, string id, ShareCardFields? fields, CancellationToken ct)
    {
        if (fields is null)
            return Default();
        var s = await settings.GetAsync(ct);
        var key = ShareCardCache.Key(kind, id, fields);
        var png = cache.TryGet(key, TimeSpan.FromHours(s.ShareCardMaxAgeHours));
        if (png is null)
        {
            await RenderSlots.WaitAsync(ct);
            try
            {
                png = renderer.Render(fields);
            }
            finally
            {
                RenderSlots.Release();
            }

            cache.Put(key, png, s.ShareCardCacheMb * 1024L * 1024L);
        }

        return Png(png);
    }

    private IActionResult Default()
    {
        var path = Path.Combine(env.WebRootPath ?? Path.Combine(env.ContentRootPath, "wwwroot"), "img", "k", "og-default.png");
        return Png(System.IO.File.ReadAllBytes(path));
    }

    private IActionResult Png(byte[] bytes)
    {
        Response.Headers.CacheControl = CacheControl;
        return File(bytes, "image/png");
    }
}
