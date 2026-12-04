using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Mvc.TagHelpers;
using Microsoft.AspNetCore.Razor.TagHelpers;

namespace Kingshot_Utils.TagHelpers;

/// <summary>
/// The button component: <c>&lt;button kc-button="secondary" kc-size="sm"&gt;</c> (also on <c>a</c> and <c>summary</c>) writes
/// the <c>kc-btn</c> classes. Variants: primary (gold), secondary, ghost, danger; the value is always written out
/// (<c>kc-button="primary"</c>). Size: sm. <c>kc-disabled="true"</c> disables a button, and turns a link into a disabled link
/// (no href, <c>aria-disabled</c>), since links have no disabled state. An unknown variant or size throws, so a typo shows up
/// the first time the page renders.
/// </summary>
[HtmlTargetElement("button", Attributes = VariantAttribute)]
[HtmlTargetElement("a", Attributes = VariantAttribute)]
[HtmlTargetElement("summary", Attributes = VariantAttribute)]
public sealed class KcButtonTagHelper : TagHelper
{
    private const string VariantAttribute = "kc-button";

    [HtmlAttributeName(VariantAttribute)]
    public string? Variant { get; set; }

    [HtmlAttributeName("kc-size")]
    public string? Size { get; set; }

    [HtmlAttributeName("kc-disabled")]
    public bool Disabled { get; set; }

    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        foreach (var name in Classes(Variant, Size))
            output.AddClass(name, HtmlEncoder.Default);

        if (!Disabled)
            return;

        if (output.TagName == "button")
        {
            output.Attributes.SetAttribute("disabled", "disabled");
            return;
        }

        // A summary opens its details whatever its attributes say, so a "disabled" one would still toggle: refuse it. A
        // confirm or fold that cannot be used is left out of the page instead.
        if (output.TagName == "summary")
            throw new InvalidOperationException("kc-disabled cannot disable a summary: leave the confirm or fold out instead.");

        output.Attributes.RemoveAll("href");
        output.Attributes.SetAttribute("aria-disabled", "true");
        output.Attributes.SetAttribute("role", "link");
    }

    /// <summary>The classes for a variant and a size: <c>kc-btn</c>, then the modifiers.</summary>
    internal static IEnumerable<string> Classes(string? variant, string? size)
    {
        yield return "kc-btn";
        var modifier = (variant ?? "").Trim() switch
        {
            "" or "primary" => null,
            "secondary" => "kc-btn--secondary",
            "ghost" => "kc-btn--ghost",
            "danger" => "kc-btn--danger",
            var other => throw new InvalidOperationException(
                $"kc-button=\"{other}\" is not a button variant (primary, secondary, ghost, danger)."
            ),
        };
        if (modifier is not null)
            yield return modifier;
        switch ((size ?? "").Trim())
        {
            case "":
                break;
            case "sm":
                yield return "kc-btn--sm";
                break;
            default:
                throw new InvalidOperationException($"kc-size=\"{size}\" is not a button size (sm).");
        }
    }
}
