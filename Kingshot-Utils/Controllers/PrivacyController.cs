using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Controllers;

/// <summary>The privacy policy and data-deletion instructions that Google and Facebook require sign-in apps to publish.</summary>
[AllowAnonymous]
public sealed class PrivacyController : Controller
{
    [HttpGet("privacy")]
    public IActionResult Index() => View();

    [HttpGet("privacy/delete-data")]
    public IActionResult DeleteData() => View();
}
