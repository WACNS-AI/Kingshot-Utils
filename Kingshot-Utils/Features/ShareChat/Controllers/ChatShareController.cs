using System.Globalization;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.Me;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Kingshot_Utils.Features.ShareChat.Controllers;

/// <summary>
/// "Copy for chat": the text of one kind and key in one format (JSON <c>{text, length}</c>), and the signed-in reader's saved format.
/// Reads stored data only (no MightPulse call). A kind the reader may not open is a 404, the same as an unknown one.
/// </summary>
[Route("share/chat")]
[EnableRateLimiting(LiveApiRateLimiting.ChatSharePolicyName)]
public sealed class ChatShareController(ChatShareService service, IChatFormatStore formats, ISettings settings, IMeAccessor me) : Controller
{
    /// <summary>The longest key the endpoint accepts (a gift code or a schedule key is far shorter).</summary>
    private const int MaxKeyLength = 200;

    [HttpGet("{kind}/{key}")]
    public async Task<IActionResult> Text(string kind, string key, string? format, CancellationToken ct)
    {
        if (!await settings.GetAsync(ChatShareSettings.Enabled, ct) || key.Length == 0 || key.Length > MaxKeyLength)
            return NotFound();

        if (!await service.MayCopyAsync(kind, ct))
            return NotFound();

        if (!ChatFormats.TryParse(format, out var parsed))
            return BadRequest(new { error = "format" });
        var offered = await settings.GetAsync(ChatShareSettings.Formats, ct);
        if (!offered.Contains(ChatFormats.Token(parsed), StringComparer.OrdinalIgnoreCase))
            return NotFound();

        string? senderZone = null;
        if (new CurrentVisitor(User).UserId is { } userId)
            senderZone = (await me.ForUserAsync(userId, ct)).TimeZoneId;

        var baseUrl = $"{Request.Scheme}://{Request.Host}{Request.PathBase}";
        var culture = CultureInfo.CurrentUICulture.Name;
        // The spec's "no MightPulse call": every look-up a source makes answers from the stored copy only.
        ChatShareText? text;
        using (StoredOnly.Use())
            text = await service.RenderAsync(kind, key, parsed, senderZone, baseUrl, culture, ct);
        if (text is null)
            return NotFound();

        Response.Headers.CacheControl = "no-store";
        return Json(new { text = text.Text, length = text.Length });
    }

    /// <summary>The signed-in reader's saved format: a null format when none is saved or the visitor is anonymous.</summary>
    [HttpGet("format")]
    public async Task<IActionResult> SavedFormat(CancellationToken ct)
    {
        // An anonymous visitor has nothing saved: the same answer as a signed-in reader with no choice yet.
        if (new CurrentVisitor(User).UserId is not { } userId)
            return Json(new { format = (string?)null });

        var saved = await formats.GetAsync(userId, ct);
        return Json(new { format = saved is { } format ? ChatFormats.Token(format) : null });
    }

    [HttpPost("format")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveFormat([FromForm] string? format, CancellationToken ct)
    {
        if (new CurrentVisitor(User).UserId is not { } userId)
            return Unauthorized();
        if (!ChatFormats.TryParse(format, out var parsed))
            return BadRequest(new { error = "format" });

        await formats.SetAsync(userId, parsed, ct);
        return NoContent();
    }
}
