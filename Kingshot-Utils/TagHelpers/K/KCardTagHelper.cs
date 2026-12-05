using Microsoft.AspNetCore.Razor.TagHelpers;

namespace Kingshot_Utils.TagHelpers;

/// <summary>
/// The card: <c>&lt;k-card kind="glass"&gt;…&lt;/k-card&gt;</c> becomes a div with the card classes. Kinds: solid (the default),
/// glass (frosted where the browser can blur, opaque elsewhere) and hero (the big feature card with an aurora wash). An
/// unknown kind throws, so a typo shows up the first time the page renders.
/// </summary>
[HtmlTargetElement("k-card")]
public sealed class KCardTagHelper : TagHelper
{
    [HtmlAttributeName("kind")]
    public string? Kind { get; set; }

    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        output.TagName = "div";
        var modifier = (Kind ?? "").Trim() switch
        {
            "" or "solid" => null,
            "glass" => "k-card--glass",
            "hero" => "k-card--hero",
            var other => throw new InvalidOperationException($"<k-card kind=\"{other}\"> is not a card kind (solid, glass, hero)."),
        };
        var classes = modifier is null ? "k-card" : "k-card " + modifier;
        var existing = output.Attributes["class"]?.Value?.ToString();
        output.Attributes.SetAttribute("class", string.IsNullOrWhiteSpace(existing) ? classes : classes + " " + existing);
    }
}
