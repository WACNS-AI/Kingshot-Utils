using System.Text;
using System.Text.RegularExpressions;
using Kingshot_Utils.Admin;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.WebUtilities;

namespace Kingshot_Utils.Audit;

/// <summary>Records the action in the audit log under <paramref name="name"/>, whatever its method or policy.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class AuditAttribute(string name) : Attribute
{
    public string Name { get; } = name;
}

/// <summary>
/// Global MVC filter. Writes one audit row for every POST to an owner-only action (named <c>admin.{area}.{action}</c>)
/// and for every action marked <see cref="AuditAttribute"/>. The row holds the route target, the posted form with
/// secrets masked, and the outcome: the redirect's <c>done</c>/<c>error</c>/<c>r</c> code, "view" when the form is
/// shown again, the status code, or what the action set through <see cref="AuditLog.Annotate"/>.
/// </summary>
public sealed partial class AuditFilter(AuditLog audit) : IAsyncActionFilter
{
    private static readonly string[] OutcomeParams = ["done", "error", "r"];
    private static readonly HashSet<string> SkippedFields = new(StringComparer.OrdinalIgnoreCase) { "__RequestVerificationToken" };

    // pushEndpoint: the sign-out form carries the browser's push endpoint, which works as a secret send address.
    [GeneratedRegex("(?i)pass|secret|token|^key$|apikey|api_key|^current$|^next$|credential|^pushendpoint$")]
    private static partial Regex SecretField();

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var name = AuditName(context);
        if (name is null)
        {
            await next();
            return;
        }

        var http = context.HttpContext;
        var details = await FormDetailsAsync(http.Request);
        var target = string.Join(
            ' ',
            context
                .RouteData.Values.Where(v => v.Key is not ("controller" or "action") && v.Value is not null)
                .Select(v => $"{v.Key}={(SecretField().IsMatch(v.Key) ? "***" : v.Value)}")
        );

        var executed = await next();
        var outcome = executed.Exception is not null && !executed.ExceptionHandled ? "exception" : Outcome(executed.Result, http);
        await audit.WriteAsync(http, name, target.Length == 0 ? null : target, details, outcome);
    }

    /// <summary>The audit name for this action, or null when it is not audited.</summary>
    internal static string? AuditName(ActionExecutingContext context)
    {
        var metadata = context.ActionDescriptor.EndpointMetadata;
        if (metadata.OfType<AuditAttribute>().LastOrDefault() is { } explicitName)
            return explicitName.Name;
        if (!HttpMethods.IsPost(context.HttpContext.Request.Method))
            return null;
        if (metadata.OfType<IAllowAnonymous>().Any())
            return null;
        if (!metadata.OfType<AuthorizeAttribute>().Any(a => a.Policy == AdminAuth.OwnerPolicy || AdminAuth.IsStaffAreaPolicy(a.Policy)))
            return null;

        var descriptor = context.ActionDescriptor as ControllerActionDescriptor;
        var controller = descriptor?.ControllerName ?? "admin";
        var area = controller.StartsWith("Admin", StringComparison.Ordinal) && controller.Length > 5 ? controller[5..] : "";
        var action = descriptor?.ActionName ?? "post";
        return area.Length == 0 ? $"admin.{Kebab(action)}" : $"admin.{Kebab(area)}.{Kebab(action)}";
    }

    private static string Kebab(string s)
    {
        var sb = new StringBuilder(s.Length + 4);
        for (var i = 0; i < s.Length; i++)
        {
            if (char.IsUpper(s[i]) && i > 0)
                sb.Append('-');
            sb.Append(char.ToLowerInvariant(s[i]));
        }

        return sb.ToString();
    }

    private static async Task<string?> FormDetailsAsync(HttpRequest request)
    {
        if (!request.HasFormContentType)
            return null;
        var form = await request.ReadFormAsync();
        var parts = form.Where(f => !SkippedFields.Contains(f.Key))
            .Select(f => $"{f.Key}={(SecretField().IsMatch(f.Key) ? (string.IsNullOrEmpty(f.Value) ? "" : "***") : (string?)f.Value)}")
            .ToList();
        return parts.Count == 0 ? null : string.Join("; ", parts);
    }

    private static string? Outcome(IActionResult? result, HttpContext http)
    {
        string? location = result switch
        {
            RedirectResult r => r.Url,
            LocalRedirectResult r => r.Url,
            RedirectToActionResult => "redirect",
            _ => null,
        };
        if (location is not null)
        {
            var q = location.IndexOf('?');
            if (q >= 0)
            {
                var query = QueryHelpers.ParseQuery(location[q..]);
                foreach (var p in OutcomeParams)
                {
                    if (query.TryGetValue(p, out var v) && v.Count > 0)
                        return $"{p}:{v[0]}";
                }
            }

            return "ok";
        }

        return result switch
        {
            ViewResult => "view",
            FileResult => "file",
            StatusCodeResult s => s.StatusCode.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ObjectResult { StatusCode: { } code } => code.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ChallengeResult => "challenge",
            _ => http.Response.StatusCode.ToString(System.Globalization.CultureInfo.InvariantCulture),
        };
    }
}
