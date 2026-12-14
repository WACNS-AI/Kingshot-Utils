using Kingshot_Utils.Admin;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Features.Feedback.Controllers;

/// <summary>The "Was this useful?" report (votes, useful share, advice) and the notes members sent, with the settings (owner only).</summary>
public sealed record AdminFeedbackVm(
    IReadOnlyList<VerdictFeedbackRow> Rows,
    IReadOnlyList<FeedbackSuggestion> Suggestions,
    IReadOnlyList<FeedbackNote> Notes,
    int NotesTotal,
    int NotesOpen,
    bool OpenOnly,
    FeedbackOptions Options
);

[Route("admin/feedback")]
[Authorize(Policy = AdminAuth.OwnerPolicy)]
public sealed class AdminFeedbackController(FeedbackService feedback, UserFeedbackStore notes, ISettings settings, TimeProvider time) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(bool all, CancellationToken ct)
    {
        var options = FeedbackOptions.From(settings);
        var rows = await feedback.ReportAsync(ct);
        var suggestions = await feedback.SuggestionsAsync(rows, ct);
        var list = await notes.ListAsync(!all, options.NotesShown, ct);
        return View(new AdminFeedbackVm(rows, suggestions, list, await notes.CountAllAsync(ct), await notes.CountOpenAsync(ct), !all, options));
    }

    [HttpPost("{id:long}/handled")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Handled(long id, [FromForm] bool handled, CancellationToken ct)
    {
        await notes.SetHandledAsync(id, handled ? time.GetUtcNow().UtcDateTime : null, ct);
        return Redirect("/admin/feedback#notes");
    }

    [HttpPost("{id:long}/delete")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(long id, CancellationToken ct)
    {
        await notes.DeleteAsync(id, ct);
        return Redirect("/admin/feedback#notes");
    }
}
