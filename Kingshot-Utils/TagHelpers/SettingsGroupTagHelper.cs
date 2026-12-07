using Microsoft.AspNetCore.Mvc.TagHelpers;
using System.Globalization;
using System.Text.Json;
using Kingshot_Utils.Admin;
using Kingshot_Utils.Features.AdminSite.Controllers;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Razor.TagHelpers;
using Microsoft.Extensions.Localization;

namespace Kingshot_Utils.TagHelpers;

/// <summary>
/// The generic settings form: <code>&lt;settings-group group="insights" return-url="/admin/insights" /&gt;</code> renders one field per catalog setting of
/// the group (label, help, unit, default, a "modified" mark), posts them all to one endpoint, and shows every error at once. For someone who is
/// not the owner the fields are shown disabled with no Save button. A <c>Sensitive</c> field never shows its value.
/// </summary>
[HtmlTargetElement("settings-group", TagStructure = TagStructure.WithoutEndTag)]
public sealed class SettingsGroupTagHelper(
    ISettings settings,
    IStringLocalizer<SharedResource> l,
    IAntiforgery antiforgery,
    IAuthorizationService authorization
) : TagHelper
{
    [HtmlAttributeName("group")]
    public string Group { get; set; } = "";

    [HtmlAttributeName("return-url")]
    public string? ReturnUrl { get; set; }

    /// <summary>Comma separated keys: show only these settings of the group (the All settings page after a search). Empty shows the whole group.</summary>
    [HtmlAttributeName("keys")]
    public string? Keys { get; set; }

    /// <summary>The All settings layout: the key under the label, a reset link for a changed setting, and who changed it when.</summary>
    [HtmlAttributeName("detail")]
    public bool Detail { get; set; }

    [HtmlAttributeNotBound]
    [ViewContext]
    public ViewContext ViewContext { get; set; } = null!;

    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        var http = ViewContext.HttpContext;
        var canChange = (await authorization.AuthorizeAsync(http.User, AdminAuth.OwnerPolicy)).Succeeded;
        var states = await settings.ListAsync(Group, null, http.RequestAborted);
        if (!string.IsNullOrWhiteSpace(Keys))
        {
            var wanted = Keys.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.Ordinal);
            states = states.Where(s => wanted.Contains(s.Def.Key)).ToList();
        }
        var errors = Read<Dictionary<string, string[]>>(Group + ":" + AdminSettingsGroupController.ErrorsKey) ?? [];
        var posted = Read<Dictionary<string, string>>(Group + ":" + AdminSettingsGroupController.PostedKey) ?? [];
        var saved = ViewContext.TempData[Group + ":" + AdminSettingsGroupController.SavedKey] as string;

        output.TagName = "form";
        output.TagMode = TagMode.StartTagAndEndTag;
        output.Attributes.SetAttribute("method", "post");
        output.Attributes.SetAttribute("action", "/admin/settings/group/" + Uri.EscapeDataString(Group));
        output.AddClass("k-settings-group", System.Text.Encodings.Web.HtmlEncoder.Default);
        if (!canChange)
            output.Attributes.SetAttribute("data-readonly", "true");
        output.Attributes.SetAttribute("data-settings-group", Group);
        if (!canChange)
            output.Attributes.SetAttribute("data-readonly", "true"); // the same marker the read-only admin forms carry

        var html = new System.Text.StringBuilder();
        var resetForms = new System.Text.StringBuilder();
        var enc = System.Text.Encodings.Web.HtmlEncoder.Default;
        html.Append(antiforgery.GetHtml(http).ToHtml());
        html.Append($"<input type=\"hidden\" name=\"returnUrl\" value=\"{enc.Encode(ReturnUrl ?? "")}\" />");
        if (saved is not null)
            html.Append($"<p class=\"k-notice k-notice--ok\" role=\"status\">{enc.Encode(l["Settings.Group.Saved"].Value)}</p>");
        if (errors.Count > 0)
            html.Append($"<p class=\"k-notice k-notice--error\" role=\"alert\">{enc.Encode(l["Settings.Group.Errors"].Value)}</p>");

        html.Append(canChange ? "<div class=\"k-settings-fields\">" : "<fieldset disabled class=\"k-readonly k-settings-fields\">");
        foreach (var s in states)
        {
            var def = s.Def;
            var name = SettingsGroupService.FieldPrefix + def.Key;
            var id = "setting-" + def.Key.Replace('.', '-').Replace('_', '-');
            var current = posted.TryGetValue(def.Key, out var p) ? p : s.Value is null ? "" : SettingFormCodec.ToField(def, s.Value);
            errors.TryGetValue(def.Key, out var err);
            var label = enc.Encode(l[def.LabelKey].Value);
            html.Append($"<div class=\"k-field{(err is null ? "" : " is-invalid")}\" data-setting=\"{enc.Encode(def.Key)}\">");
            html.Append($"<label class=\"k-field-label\" for=\"{id}\"><span class=\"k-field-name\">{label}</span>");
            if (def.Unit is { } unit)
                html.Append($" <span class=\"k-field-unit\">({enc.Encode(unit)})</span>");
            if (s.Modified)
                html.Append($" <span class=\"k-badge\">{enc.Encode(l["Settings.Field.Modified"].Value)}</span>");
            html.Append("</label>");
            if (Detail)
                html.Append($"<code class=\"k-code-chip\" dir=\"ltr\">{enc.Encode(def.Key)}</code>");
            html.Append(Control(def, name, id, current, s.Modified && def.Sensitive, enc, err is not null));
            if (err is { Length: > 0 })
            {
                var text = string.Format(CultureInfo.CurrentCulture, l[err[0]].Value, err.Skip(1).Cast<object>().ToArray());
                html.Append($"<p class=\"k-field-error\" id=\"{id}-error\">{enc.Encode(text)}</p>");
            }

            html.Append($"<p class=\"k-field-hint\" id=\"{id}-hint\">{enc.Encode(l[def.HelpKey].Value)}");
            if (!def.Sensitive)
                html.Append($" {enc.Encode(string.Format(CultureInfo.CurrentCulture, l["Settings.Field.Default"].Value, SettingFormCodec.ToField(def, def.Default)))}");
            html.Append("</p>");
            if (Detail && s.Modified)
            {
                if (s.UpdatedBy is not null || s.UpdatedUtc is not null)
                {
                    var when = s.UpdatedUtc is { } t ? t.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " UTC" : "";
                    html.Append($"<p class=\"k-field-hint\">{enc.Encode(string.Format(CultureInfo.CurrentCulture, l["Settings.Field.ChangedBy"].Value, s.UpdatedBy ?? "", when))}</p>");
                }

                if (canChange)
                {
                    // A separate form after the group form, so Enter in a field submits Save and never a Reset.
                    html.Append($"<button type=\"submit\" form=\"reset-{id}\" class=\"k-btn k-btn--plain k-btn--sm\" formnovalidate>{enc.Encode(l["Settings.Field.Reset"].Value)}</button>");
                    resetForms.Append($"<form id=\"reset-{id}\" method=\"post\" action=\"/admin/settings/group/{Uri.EscapeDataString(Group)}/reset/{Uri.EscapeDataString(def.Key)}\">{antiforgery.GetHtml(http).ToHtml()}<input type=\"hidden\" name=\"returnUrl\" value=\"{enc.Encode(ReturnUrl ?? "")}\" /></form>");
                }
            }

            html.Append("</div>");
        }

        html.Append(canChange ? "</div>" : "</fieldset>");
        if (canChange && states.Count > 0)
            html.Append($"<button type=\"submit\" class=\"k-btn k-btn--filled\">{enc.Encode(l["Settings.Group.Save"].Value)}</button>");
        output.Content.SetHtmlContent(html.ToString());
        if (resetForms.Length > 0)
            output.PostElement.AppendHtml(resetForms.ToString());
    }

    private T? Read<T>(string key)
    {
        try
        {
            return ViewContext.TempData[key] is string json ? JsonSerializer.Deserialize<T>(json) : default;
        }
        catch (JsonException)
        {
            return default;
        }
    }

    private string Control(SettingDef def, string name, string id, string value, bool hasSecret, System.Text.Encodings.Web.HtmlEncoder enc, bool invalid)
    {
        var aria = $" aria-describedby=\"{id}-hint\"{(invalid ? $" aria-invalid=\"true\"" : "")}";
        var v = enc.Encode(value);
        var n = enc.Encode(name);
        switch (def.Type)
        {
            case SettingType.Bool:
                return $"<input type=\"hidden\" name=\"{n}\" value=\"false\" /><input type=\"checkbox\" role=\"switch\" class=\"k-check-input\" id=\"{id}\" name=\"{n}\" value=\"true\"{(value == "true" ? " checked" : "")}{aria} />";
            case SettingType.Enum:
                var options = string.Concat((def.Allowed ?? []).Select(a => $"<option value=\"{enc.Encode(a)}\"{(a == value ? " selected" : "")}>{enc.Encode(a)}</option>"));
                return $"<select class=\"k-select\" id=\"{id}\" name=\"{n}\"{aria}>{options}</select>";
            case SettingType.TextList:
            case SettingType.Json:
                return $"<textarea class=\"k-input\" id=\"{id}\" name=\"{n}\" rows=\"4\"{aria}>{v}</textarea>";
            case SettingType.TimeOfDay:
                return $"<input class=\"k-input\" type=\"time\" id=\"{id}\" name=\"{n}\" value=\"{v}\"{aria} />";
            case SettingType.Int:
            case SettingType.Decimal:
                var step = def.Type == SettingType.Int ? "1" : "any";
                var min = def.Min is { } lo ? $" min=\"{lo.ToString(CultureInfo.InvariantCulture)}\"" : "";
                var max = def.Max is { } hi ? $" max=\"{hi.ToString(CultureInfo.InvariantCulture)}\"" : "";
                return $"<input class=\"k-input\" type=\"number\" step=\"{step}\"{min}{max} id=\"{id}\" name=\"{n}\" value=\"{v}\"{aria} />";
            default:
                return def.Sensitive
                    ? $"<input class=\"k-input\" type=\"password\" autocomplete=\"off\" id=\"{id}\" name=\"{n}\" value=\"\"{aria} placeholder=\"{enc.Encode(hasSecret ? l["Settings.Field.SecretSet"].Value : "")}\" />"
                    : $"<input class=\"k-input\" type=\"text\" id=\"{id}\" name=\"{n}\" value=\"{v}\"{aria} />";
        }
    }
}

internal static class HtmlContentText
{
    public static string ToHtml(this Microsoft.AspNetCore.Html.IHtmlContent content)
    {
        using var w = new StringWriter();
        content.WriteTo(w, System.Text.Encodings.Web.HtmlEncoder.Default);
        return w.ToString();
    }
}
