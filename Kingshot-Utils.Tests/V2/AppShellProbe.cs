using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.V2;

/// <summary>
/// Test-only pages for the two v2 layouts (views in V2/Views, compiled into the test assembly): one on _AppLayout, and one on
/// _AdminLayout (open to anyone, like the sign-in page that adopts it, with options for the flash, status chip and section).
/// </summary>
public sealed class ShellProbeController : Controller
{
    [HttpGet("/__test/k/app-shell")]
    public IActionResult App() => View("~/V2/Views/ShellProbeApp.cshtml");

    [AllowAnonymous]
    [HttpGet("/admin/__probe/{**rest}")]
    public IActionResult Admin(string? rest) => View("~/V2/Views/ShellProbeAdmin.cshtml");

    [AllowAnonymous]
    [HttpGet("/admin/users/__probe")]
    public IActionResult AdminUsers() => View("~/V2/Views/ShellProbeAdmin.cshtml");
}

/// <summary>Registers the probe controller and the Razor views compiled into the test assembly.</summary>
public static class ShellProbes
{
    public static IServiceCollection AddShellProbes(this IServiceCollection services)
    {
        var assembly = typeof(ShellProbeController).Assembly;
        services.AddControllersWithViews().AddApplicationPart(assembly).ConfigureApplicationPartManager(m => m.ApplicationParts.Add(new CompiledRazorAssemblyPart(assembly)));
        return services;
    }
}
