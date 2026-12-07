using System.Text.RegularExpressions;
using Kingshot_Utils.Admin;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Razor.TagHelpers;

namespace Kingshot_Utils.TagHelpers;

/// <summary>
/// Shapes the admin pages for someone who may look but not change: a manager while managers are read-only. Applies only on /admin
/// paths and only to staff (an anonymous visitor or a plain account on the sign-in or claim page is left alone):
/// <list type="bullet">
/// <item>Any element marked <c>k-owner-only</c> (a form, link or button for an owner-only action or page) is removed for a manager,
/// whether or not managers may change things.</item>
/// <item>A <c>&lt;form method="post"&gt;</c> is removed when the viewer cannot change anything and the form has no visible field (pure
/// action buttons: pause, run now, remove, delete all). A form that has visible fields (a settings form) stays so its values can be read:
/// its content goes inside <c>&lt;fieldset disabled&gt;</c> and its submit buttons are dropped. A <c>k-owner-only</c> form with fields is shown
/// the same way for a manager even when changes are allowed, as it posts to an owner-only action.</item>
/// </list>
/// The owner (owner role or break-glass cookie) always sees everything. The server still refuses every forbidden request; this only
/// keeps controls that cannot work out of sight.
/// </summary>
[HtmlTargetElement("form")]
[HtmlTargetElement(Attributes = OwnerOnlyAttribute)]
public sealed partial class AdminReadOnlyTagHelper(IAuthorizationService authorization) : TagHelper
{
    public const string OwnerOnlyAttribute = "k-owner-only";

    /// <summary>
    /// Marks a post form whose buttons also show saved state (attendance: the pressed button is the recorded value). For someone who cannot
    /// change things it stays, buttons and all, inside a disabled fieldset instead of being removed.
    /// </summary>
    public const string ShowStateAttribute = "k-readonly-show";
    private const string ItemsKey = "k-admin-access";

    private sealed record Access(bool Staff, bool Owner, bool CanChange);

    [HtmlAttributeNotBound]
    [ViewContext]
    public ViewContext ViewContext { get; set; } = null!;

    /// <summary>Runs after the other helpers (the form helper adds the antiforgery token, k-button builds its tag).</summary>
    public override int Order => 10_000;

    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        // A bare marker attribute (not bound to a property, which Razor would refuse without a value); it never reaches the page.
        var ownerOnly = context.AllAttributes.ContainsName(OwnerOnlyAttribute);
        output.Attributes.RemoveAll(OwnerOnlyAttribute);
        var showState = context.AllAttributes.ContainsName(ShowStateAttribute);
        output.Attributes.RemoveAll(ShowStateAttribute);

        var http = ViewContext.HttpContext;
        if (!http.Request.Path.StartsWithSegments("/admin", StringComparison.OrdinalIgnoreCase))
            return;

        var isForm = string.Equals(output.TagName, "form", StringComparison.OrdinalIgnoreCase);
        var post = isForm && string.Equals(context.AllAttributes["method"]?.Value?.ToString(), "post", StringComparison.OrdinalIgnoreCase);
        if (!ownerOnly && !post)
            return;

        // The shell's own forms (language, theme, sign out) post elsewhere and work for everyone; only forms that act on /admin count.
        if (isForm && output.Attributes["action"]?.Value?.ToString() is { Length: > 0 } action && !action.StartsWith("/admin", StringComparison.OrdinalIgnoreCase))
            return;

        var access = await GetAccessAsync(http);
        if (!access.Staff || access.Owner)
            return;

        if (ownerOnly && !isForm)
        {
            output.SuppressOutput();
            return;
        }

        if (!ownerOnly && access.CanChange)
            return;

        var content = (await output.GetChildContentAsync()).GetContent();
        if (showState && !ownerOnly)
        {
            output.Attributes.SetAttribute("data-readonly", "true");
            output.Content.SetHtmlContent(new HtmlString("<fieldset disabled class=\"k-readonly\">" + content + "</fieldset>"));
            return;
        }

        if (!HasVisibleField(content))
        {
            output.SuppressOutput();
            return;
        }

        output.Attributes.SetAttribute("data-readonly", "true");
        output.Content.SetHtmlContent(new HtmlString("<fieldset disabled class=\"k-readonly\">" + StripSubmits(content) + "</fieldset>"));
    }

    private async Task<Access> GetAccessAsync(HttpContext http)
    {
        if (http.Items[ItemsKey] is Access cached)
            return cached;

        var owner = (await authorization.AuthorizeAsync(http.User, AdminAuth.OwnerPolicy)).Succeeded;
        var staff = owner || (await authorization.AuthorizeAsync(http.User, AdminAuth.StaffPolicy)).Succeeded;
        var canChange = owner || (staff && (await authorization.AuthorizeAsync(http.User, AdminAuth.StaffChangePolicy)).Succeeded);
        var access = new Access(staff, owner, canChange);
        http.Items[ItemsKey] = access;
        return access;
    }

    private static bool HasVisibleField(string html)
    {
        foreach (Match m in FieldRegex().Matches(html))
        {
            if (!m.Value.StartsWith("<input", StringComparison.OrdinalIgnoreCase))
                return true;
            var type = TypeRegex().Match(m.Value);
            if (!type.Success || type.Groups[1].Value.ToLowerInvariant() is not ("hidden" or "submit" or "button" or "image" or "reset"))
                return true;
        }
        return false;
    }

    private static string StripSubmits(string html)
    {
        html = ButtonRegex().Replace(html, m => TypeRegex().Match(m.Groups[1].Value) is { Success: true } t && t.Groups[1].Value.ToLowerInvariant() is "button" or "reset" ? m.Value : "");
        return SubmitInputRegex().Replace(html, "");
    }

    [GeneratedRegex(@"<(?:input|select|textarea)\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex FieldRegex();

    [GeneratedRegex(@"\btype\s*=\s*[""']?(\w+)", RegexOptions.IgnoreCase)]
    private static partial Regex TypeRegex();

    [GeneratedRegex(@"<button\b([^>]*)>.*?</button>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex ButtonRegex();

    [GeneratedRegex(@"<input\b[^>]*\btype\s*=\s*[""']?(?:submit|image)\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex SubmitInputRegex();
}
