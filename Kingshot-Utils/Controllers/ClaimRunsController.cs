using Kingshot_Utils.Access;
using Kingshot_Utils.Accounts;
using Kingshot_Utils.GiftCodes.Runs;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Kingshot_Utils.Controllers;

/// <summary>A claim run as the page's script reads it while a run is going.</summary>
public sealed record ClaimRunStatusDto(string Status, string Stop, int Redeemed, int Already, int Attention, IReadOnlyList<ClaimRunCodeDto> Codes);

/// <param name="Result">Null while the code waits, then a redeem outcome name or <c>Skipped</c>.</param>
public sealed record ClaimRunCodeDto(string Code, string? Result);

public class ClaimRunsController(ClaimRunStore runs, CurrentVisitor visitor) : Controller
{
    /// <summary>
    /// The state of a claim run, for its owner only: anyone else, and an unknown id, get the same 404, so ids cannot be probed.
    /// Never cached.
    /// </summary>
    [HttpGet("/claims/run/{id:long}")]
    [ResponseCache(NoStore = true)]
    [EnableRateLimiting(LiveApiRateLimiting.StatusPolicyName)] // the status polls' own allowance (StatusPollPermitsPerMinute), not the search suggestions'
    public async Task<IActionResult> Status(long id, CancellationToken ct)
    {
        if (visitor.UserId is not { } userId)
            return Unauthorized();

        if (await runs.GetAsync(id, ct) is not { } run || run.UserId != userId)
            return NotFound();

        var totals = run.Totals;
        return Json(
            new ClaimRunStatusDto(
                run.Status,
                totals.Stop.ToString(),
                totals.Redeemed,
                totals.Already,
                totals.Attention,
                run.Codes.Select(c => new ClaimRunCodeDto(c.Code, c.Result)).ToList()
            )
        );
    }
}
