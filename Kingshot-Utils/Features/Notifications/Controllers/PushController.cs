using System.Globalization;
using System.Text.Json.Serialization;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.Notifications.Push;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;

namespace Kingshot_Utils.Features.Notifications.Controllers;

/// <summary>What a browser sends: the shape of <c>PushSubscription.toJSON()</c>.</summary>
public sealed class PushSubscriptionBody
{
    [JsonPropertyName("endpoint")]
    public string? Endpoint { get; set; }

    [JsonPropertyName("keys")]
    public PushKeysBody? Keys { get; set; }
}

public sealed class PushKeysBody
{
    [JsonPropertyName("p256dh")]
    public string? P256dh { get; set; }

    [JsonPropertyName("auth")]
    public string? Auth { get; set; }
}

public sealed class PushUnsubscribeBody
{
    [JsonPropertyName("endpoint")]
    public string? Endpoint { get; set; }
}

public sealed class PushRenewBody
{
    [JsonPropertyName("oldEndpoint")]
    public string? OldEndpoint { get; set; }

    [JsonPropertyName("subscription")]
    public PushSubscriptionBody? Subscription { get; set; }
}

/// <summary>
/// Device management for web push (spec 6.8). <c>subscribe</c>, <c>unsubscribe</c>, <c>test</c> and <c>remove</c> are signed-in posts guarded
/// by the antiforgery token (a header from the page script). <c>renew</c> is called by the service worker, which has no page and no token:
/// it is authorised by the old endpoint itself, a capability secret, and ignores cookies.
/// </summary>
[Route("notifications/push")]
public sealed class PushController(
    PushSubscriptionStore store,
    PushKeyService keys,
    PushChannel channel,
    NotificationRouting routing,
    PushRateGate gate,
    ISettings settings,
    CurrentVisitor visitor,
    IStringLocalizer<SharedResource> l
) : Controller
{
    public const string AntiforgeryHeader = "RequestVerificationToken";

    /// <summary>What the page script needs: whether push can work at all, and the key to subscribe with.</summary>
    [HttpGet("config")]
    [Authorize(AuthenticationSchemes = AuthSchemes.User)]
    [RequireFeature(NotifyFeatures.Push)]
    public async Task<IActionResult> Config(CancellationToken ct)
    {
        PushKeyService.RememberOrigin($"{Request.Scheme}://{Request.Host}");
        var switches = await routing.SettingsAsync(ct);
        var vapid = keys.Current();
        var enabled = IsOn(switches) && vapid is not null;
        Response.Headers.CacheControl = "no-store";
        return Json(new { enabled, publicKey = enabled ? vapid!.PublicKey : null });
    }

    [HttpPost("subscribe")]
    [Authorize(AuthenticationSchemes = AuthSchemes.User)]
    [RequireFeature(NotifyFeatures.Push)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Subscribe([FromBody] PushSubscriptionBody? body, CancellationToken ct)
    {
        if (visitor.UserId is not { } userId)
            return Unauthorized();
        if (!IsOn(await routing.SettingsAsync(ct)))
            return Problem("push is off", statusCode: StatusCodes.Status503ServiceUnavailable);
        if (!await TakeAsync("subscribe|" + RateKeys.For(HttpContext).Value, ct))
            return StatusCode(StatusCodes.Status429TooManyRequests);
        if (keys.Current() is null)
            return Problem("push is not set up", statusCode: StatusCodes.Status503ServiceUnavailable);
        if (await ValidateAsync(body, ct) is not { } valid)
            return BadRequest(new { error = "invalid" });

        var max = await settings.GetAsync(NotifySettings.PushMaxPerUser, ct);
        await store.UpsertAsync(userId, valid.Endpoint, valid.P256dh, valid.Auth, PushEndpointRules.Label(Request.Headers.UserAgent.ToString()), max, ct);
        return Json(new { ok = true, devices = await store.CountForUserAsync(userId, ct) });
    }

    [HttpPost("unsubscribe")]
    [Authorize(AuthenticationSchemes = AuthSchemes.User)]
    [RequireFeature(NotifyFeatures.Push)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Unsubscribe([FromBody] PushUnsubscribeBody? body, CancellationToken ct)
    {
        if (visitor.UserId is not { } userId)
            return Unauthorized();
        if (!string.IsNullOrEmpty(body?.Endpoint))
            await store.RemoveByEndpointAsync(userId, body.Endpoint, ct);
        return Json(new { ok = true, devices = await store.CountForUserAsync(userId, ct) });
    }

    /// <summary>A real push to the user's devices, at most once per <c>notify.push.test_cooldown_seconds</c>.</summary>
    [HttpPost("test")]
    [Authorize(AuthenticationSchemes = AuthSchemes.User)]
    [RequireFeature(NotifyFeatures.Push)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Test(CancellationToken ct)
    {
        if (visitor.UserId is not { } userId)
            return Unauthorized();
        if (!IsOn(await routing.SettingsAsync(ct)))
            return Problem("push is off", statusCode: StatusCodes.Status503ServiceUnavailable);
        var cooldown = await settings.GetAsync(NotifySettings.PushTestCooldownSeconds, ct);
        if (!gate.TryTake(TestGateKey(userId), 1, TimeSpan.FromSeconds(cooldown)))
            return StatusCode(StatusCodes.Status429TooManyRequests, new { error = "wait", seconds = cooldown });

        var message = TestMessage(l);
        var (_, accepted, devices) = await channel.SendToUserAsync(userId, message, ct);
        return Json(new { ok = accepted > 0, accepted, devices });
    }

    /// <summary>The "Remove" button of the device list: a plain form post.</summary>
    [HttpPost("remove")]
    [Authorize(AuthenticationSchemes = AuthSchemes.User)]
    [RequireFeature(NotifyFeatures.Push)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Remove([FromForm] long id, CancellationToken ct)
    {
        if (visitor.UserId is not { } userId)
            return LocalRedirect("/signin");
        await store.RemoveAsync(userId, id, ct);
        return LocalRedirect("/notifications/settings?saved=true");
    }

    /// <summary>
    /// The service worker's <c>pushsubscriptionchange</c>: the browser made a new subscription. The row with the old endpoint takes the new one.
    /// Cookies are not read. Unknown old endpoint: 404 with nothing else (no way to probe which endpoints exist).
    /// </summary>
    [HttpPost("renew")]
    [AllowAnonymous]
    [IgnoreAntiforgeryToken]
    public async Task<IActionResult> Renew([FromBody] PushRenewBody? body, CancellationToken ct)
    {
        if (!await TakeAsync("renew|" + HttpContext.Connection.RemoteIpAddress, ct))
            return StatusCode(StatusCodes.Status429TooManyRequests);
        if (string.IsNullOrEmpty(body?.OldEndpoint) || await ValidateAsync(body.Subscription, ct) is not { } valid)
            return NotFound();
        return await store.RenewAsync(body.OldEndpoint, valid.Endpoint, valid.P256dh, valid.Auth, ct) ? Json(new { ok = true }) : NotFound();
    }

    /// <summary>The cooldown key of the test push; the admin page's "Send test to me" shares it.</summary>
    public static string TestGateKey(long userId) => "test|" + userId.ToString(CultureInfo.InvariantCulture);

    /// <summary>The test push in the reader's language. It goes straight to the user's devices, not through the inbox or the send log.</summary>
    public static RenderedMessage TestMessage(IStringLocalizer<SharedResource> l)
    {
        var culture = CultureInfo.CurrentUICulture;
        return new RenderedMessage(
            "push.test",
            l["Notify.Push.Test.Title"].Value,
            l["Notify.Push.Test.Body"].Value,
            "/notifications/settings",
            culture.TwoLetterISOLanguageName,
            culture.TextInfo.IsRightToLeft,
            "push-test",
            null,
            1
        );
    }

    /// <summary>Push can work only while the master switch and the push channel switch are both on (Config, Subscribe and Test agree).</summary>
    private bool IsOn(NotifyChannelSettings switches) => switches.MasterEnabled && channel.IsAvailable(switches);

    private async Task<bool> TakeAsync(string key, CancellationToken ct)
    {
        if (RateKeys.IsExempt(HttpContext))
            return true;
        var perHour = await settings.GetAsync(NotifySettings.PushSubscribePerHour, ct);
        return gate.TryTake(key, perHour, TimeSpan.FromHours(1));
    }

    private sealed record Valid(string Endpoint, string P256dh, string Auth);

    private async Task<Valid?> ValidateAsync(PushSubscriptionBody? body, CancellationToken ct)
    {
        if (body?.Keys is null)
            return null;
        var hosts = await settings.GetAsync(NotifySettings.PushAllowedHosts, ct);
        PushEndpointRules.SyncRedaction(hosts);
        var maxLength = await settings.GetAsync(NotifySettings.PushMaxEndpointLength, ct);
        if (PushEndpointRules.Accept(body.Endpoint, hosts, maxLength) is null || !PushEndpointRules.KeysAreValid(body.Keys.P256dh, body.Keys.Auth))
            return null;
        return new Valid(body.Endpoint!, body.Keys.P256dh!, body.Keys.Auth!);
    }
}
