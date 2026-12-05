using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Features.StyleGuide.ShellProbe
{
    /// <summary>
    /// Test-only controller: a page on _AppLayout. The owner pages (the style guide included) use _AdminLayout now, so the style guide
    /// view is rendered here (the controller is named like the real one, inside the StyleGuide feature namespace, so the view's partials are found) with the layout asked for through ViewData["KLayout"].
    /// </summary>
    public sealed class AdminStyleGuideController : Controller
    {
        [HttpGet("/__test/k/app-shell")]
        public IActionResult Page()
        {
            ViewData["KLayout"] = "_AppLayout";
            var none = Kingshot_Utils.Paging.Paged<string>.Of([], 0, Kingshot_Utils.Paging.PageRequest.From(1, 25));
            return View("~/Features/StyleGuide/Views/AdminStyleGuide/Index.cshtml", new Kingshot_Utils.Features.StyleGuide.Controllers.StyleGuideSamples(none, none));
        }
    }
}
