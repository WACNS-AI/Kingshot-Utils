using Kingshot_Utils.Admin;
using Kingshot_Utils.Paging;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Features.StyleGuide.Controllers;

/// <summary>Owner-only style guide: every v2 component in all five themes (a panel each), in the visitor's language, for checking the design system by eye.</summary>
[Route("admin/style")]
[Authorize(Policy = AdminAuth.OwnerPolicy)]
public sealed class AdminStyleGuideController : Controller
{
    private const int SampleSize = 25;

    [HttpGet("")]
    public IActionResult Index([FromQuery] int? sgpage, [FromQuery] int? sgother)
    {
        return View(new StyleGuideSamples(SamplePage(sgpage, 312), SamplePage(sgother, 40)));
    }

    /// <summary>Fake rows only: a page of <paramref name="total"/> sample items, clamped the way a real list is.</summary>
    private static Paged<string> SamplePage(int? page, long total)
    {
        var request = PageRequest.From(page, SampleSize).ClampTo(total);
        var take = (int)Math.Clamp(total - request.Offset, 0, request.Size);
        var items = Enumerable.Range(request.Offset + 1, take).Select(n => $"Sample row {n}").ToList();
        return Paged<string>.Of(items, total, request);
    }
}

/// <summary>The two fixed sample pages the style guide shows, each paged by its own query parameter.</summary>
public sealed record StyleGuideSamples(Paged<string> SamplePager, Paged<string> OtherPager);
