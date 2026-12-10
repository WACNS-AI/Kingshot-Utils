using System.Diagnostics;
using Kingshot_Utils.Audit;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.GiftCodes;
using Kingshot_Utils.Features.Me;
using Kingshot_Utils.Models;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Kingshot_Utils.Features.Home.Controllers;

public class HomeController(IMyCommand command, HomeClaimService claim, GovernorLinkFlow linkFlow, IAccessService access, ISettings settings, CurrentVisitor visitor) : Controller
{
    /// <summary>The results a first-run submit may come back with (a fixed set; anything else in the query string is ignored).</summary>
    private static readonly string[] LinkFlags = ["empty", "notfound", "held", "pick", "noname", "invalid"];

    // No endpoint limiter here (S9 section 4.1): the global limiter, keyed per user, applies. Home reads stored data only.
    public async Task<IActionResult> Index(
        [FromQuery(Name = "claim")] string? flag,
        [FromQuery(Name = "link")] string? link,
        [FromQuery(Name = "q")] string? q,
        [FromQuery(Name = "linked")] string? linked,
        [FromQuery(Name = "check")] string? check,
        [FromQuery(Name = "id")] string? id,
        CancellationToken ct
    )
    {
        var request = new HomeRequest(
            link is not null && LinkFlags.Contains(link, StringComparer.Ordinal) ? link : null,
            q is { Length: > 0 } ? q.Trim()[..Math.Min(q.Trim().Length, FirstRunQueryMax)] : null,
            linked == "1",
            linked == "1" && check == "later",
            id is { Length: > 0 and <= 12 } && id.All(char.IsAsciiDigit) ? id : null
        );
        var vm = await command.BuildAsync(request, ct);
        // A press that started no run comes back with ?claim=none or ?claim=not-eligible (a fixed pair; anything else is ignored).
        ClaimAllResult? notice = flag switch
        {
            "none" => new ClaimAllResult(0, 0, 0, ClaimStop.None),
            "not-eligible" => new ClaimAllResult(0, 0, 0, ClaimStop.NotEligible),
            _ => null,
        };
        if (notice is not null)
            vm = vm with { Frame = vm.Frame with { ClaimNotice = notice } };
        // A page with a person's data on it (or a claim run's progress) must never come from a browser or proxy cache.
        if (vm.Me.IsSignedIn || vm.Gift.Model?.Run is not null)
            Response.Headers.CacheControl = "private, no-store";
        return View(vm);
    }

    /// <summary>The longest name or ID the first-run field takes (the field's own maxlength).</summary>
    public const int FirstRunQueryMax = 100;

    /// <summary>
    /// First run: one field sets the player (and through it the alliance and the kingdom). An ID links at once through the one flow Account
    /// uses; a name never links on its own (names are not unique): it goes back to Home, which lists the stored matches to pick from.
    /// </summary>
    [HttpPost("/home/link")]
    [Audit("home.link")]
    [Authorize(AuthenticationSchemes = AuthSchemes.User)]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting(LiveApiRateLimiting.PolicyName)]
    public async Task<IActionResult> Link(string? q, CancellationToken ct)
    {
        if (visitor.UserId is not { } userId)
            return Redirect("/signin?returnUrl=" + Uri.EscapeDataString("/"));
        // The same gate as the page: a visitor who is shown the first run (the dashboard is open, or only asks for a player link) may use it.
        if (await access.GateAsync(MeFeatures.Dashboard, ct) is not (FeatureGate.Allowed or FeatureGate.NeedsLink))
            return Redirect("/");
        if (!await settings.GetAsync(HomeSettings.FirstRunEnabled, ct))
            return Redirect("/");

        var text = (q ?? string.Empty).Trim();
        if (text.Length == 0)
            return Redirect("/?link=empty");
        if (text.Length > FirstRunQueryMax)
            text = text[..FirstRunQueryMax];

        // Digits (and the spaces people type between them) are an ID; anything else is a name to look up.
        if (!text.Any(char.IsLetter))
        {
            var outcome = await linkFlow.LinkAsync(userId, text, ct);
            return Redirect(
                outcome switch
                {
                    LinkOutcome.Linked => "/?linked=1",
                    LinkOutcome.LinkedUnchecked => "/?linked=1&check=later",
                    LinkOutcome.NotFound => "/?link=notfound&id=" + DigitsOf(text),
                    LinkOutcome.HeldByOther => "/?link=held&id=" + DigitsOf(text),
                    _ => "/?link=invalid",
                }
            );
        }

        return Redirect("/?link=pick&q=" + Uri.EscapeDataString(text));
    }

    /// <summary>The ID as the shared parser reads it (Arabic-Indic digits and spaces included), so the redirect keeps it; else the ASCII digits typed.</summary>
    private static string DigitsOf(string text) =>
        Kingshot_Utils.Features.Input.IdParsing.TryParseGovernorId(text, out var id) && id.Length <= 12 && id.All(char.IsAsciiDigit)
            ? id
            : new(text.Where(char.IsAsciiDigit).Take(12).ToArray());

    /// <summary>
    /// Starts a claim run for the codes an approved governor has not redeemed yet and answers at once; the Home card then
    /// shows the run's progress. The server decides eligibility, so an ineligible POST starts nothing.
    /// </summary>
    [HttpPost("/home/claim")]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting(LiveApiRateLimiting.PolicyName)]
    [RequireFeature(GiftCodeFeatures.Redeem)]
    public async Task<IActionResult> Claim(CancellationToken ct)
    {
        if (visitor.UserId is not { } userId)
            return Redirect("/signin?returnUrl=" + Uri.EscapeDataString("/"));

        var start = await claim.StartAsync(userId, ct);
        return Redirect(
            start switch
            {
                { RunId: not null } or { Refused: ClaimStop.Busy } => "/#gift-card", // started, or one is already going: the card shows its progress
                { Refused: ClaimStop.NotEligible } => "/?claim=not-eligible#gift-card",
                _ => "/?claim=none#gift-card",
            }
        );
    }

    [AllowAnonymous]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
    {
        return View(ErrorViewModel.For(HttpContext));
    }
}
