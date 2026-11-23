using Kingshot_Utils.Admin;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Controllers;

/// <summary>Owner-only style guide: every kc- component in English and Arabic, for checking the vocabulary by eye.</summary>
[Route("admin/style")]
[Authorize(Policy = AdminAuth.OwnerPolicy)]
public sealed class AdminStyleGuideController : Controller
{
    [HttpGet("")]
    public IActionResult Index()
    {
        ViewData["Title"] = "Style guide";
        return View();
    }
}
