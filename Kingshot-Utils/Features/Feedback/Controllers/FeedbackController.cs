using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Accounts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Kingshot_Utils.Features.Feedback.Controllers;

/// <summary>What the "Feedback" page shows: the limit, where the member came from (a path the page may only use to find the catalog page key) and the result of the last try.</summary>
public sealed record FeedbackFormVm(int MaxLength, string? From, string? Result, string Message, bool Sent);

/// <summary>
/// Two small ways to tell the owner what helps. <c>POST /feedback/verdict</c> is the "Was this useful?" tap under a verdict line: a counter by
/// day, page kind, verdict kind and language, with no account, address or id. <c>/feedback</c> is the footer link: a signed-in member writes a
/// short note that is kept with the account for the owner's page. Each is its own feature (<c>insights.feedback</c>, <c>feedback.send</c>), so the
/// owner switches either off or opens it to another audience.
/// </summary>
[Route("feedback")]
public sealed class FeedbackController(FeedbackService feedback, CurrentVisitor visitor, Settings.ISettings settings) : Controller
{
    private const string FetchHeader = "X-Requested-With";

    [HttpGet("")]
    [Authorize(AuthenticationSchemes = AuthSchemes.User)]
    [RequireFeature(FeedbackFeatures.Send)]
    public IActionResult Index(string? from, string? done)
    {
        Response.Headers.CacheControl = "private, no-store";
        return View(new FeedbackFormVm(settings.Current(FeedbackSettings.NotesMaxLength), LocalPath(from), null, "", done == "sent"));
    }

    [HttpPost("")]
    [ValidateAntiForgeryToken]
    [Authorize(AuthenticationSchemes = AuthSchemes.User)]
    [RequireFeature(FeedbackFeatures.Send)]
    public async Task<IActionResult> Send([FromForm] string? message, [FromForm] string? from, CancellationToken ct)
    {
        Response.Headers.CacheControl = "private, no-store";
        var result = await feedback.SubmitNoteAsync(visitor.UserId, message, from, ct);
        if (result == NoteResult.Saved)
            return Redirect("/feedback?done=sent" + (LocalPath(from) is { } path ? "&from=" + Uri.EscapeDataString(path) : ""));
        var max = settings.Current(FeedbackSettings.NotesMaxLength);
        Response.StatusCode = result == NoteResult.LimitReached ? StatusCodes.Status429TooManyRequests : StatusCodes.Status400BadRequest;
        if (result == NoteResult.LimitReached)
            Response.Headers.RetryAfter = "3600";
        return View("Index", new FeedbackFormVm(max, LocalPath(from), result.ToString(), Echo(message, max), false));
    }

    /// <summary>
    /// One tap under a verdict line. Fields: <c>surface</c>, <c>key</c> and <c>answer</c> (<c>yes</c> or <c>no</c>); nothing about the
    /// visitor is read. 204 to a script, a redirect back to a local page without one, 400 for anything outside the closed lists.
    /// </summary>
    [HttpPost("verdict")]
    [ValidateAntiForgeryToken]
    [RequireFeature(FeedbackFeatures.Verdicts)]
    [EnableRateLimiting(LiveApiRateLimiting.SuggestionsPolicyName)]
    public async Task<IActionResult> Verdict([FromForm] string? surface, [FromForm] string? key, [FromForm] string? answer, [FromForm] string? returnUrl, CancellationToken ct)
    {
        Response.Headers.CacheControl = "private, no-store";
        var useful = answer == "yes";
        if ((answer != "yes" && answer != "no") || !await feedback.SubmitVerdictAsync(surface, key, useful, ct))
            return BadRequest();
        if (Request.Headers[FetchHeader] == "fetch")
            return NoContent();
        Response.Headers.Location = LocalPath(returnUrl) ?? "/";
        return StatusCode(StatusCodes.Status303SeeOther);
    }

    /// <summary>The text typed so far, cut to what the field can hold, so a refused note is not lost and a huge post is not echoed.</summary>
    private static string Echo(string? message, int max) => message is null ? "" : message[..Math.Min(message.Length, max * 4)];

    /// <summary>The address when it is a path on this site (one slash, not <c>//host</c> or <c>/\host</c>), else null.</summary>
    private string? LocalPath(string? url) =>
        !string.IsNullOrEmpty(url) && url.Length <= 2000 && Url.IsLocalUrl(url) ? url : null;
}
