using System.Text.Encodings.Web;
using System.Text.RegularExpressions;
using Kingshot_Utils.TagHelpers;
using Microsoft.AspNetCore.Razor.TagHelpers;

namespace Kingshot_Utils.Tests.V2;

/// <summary>The v2 confirm (k-confirm): the markup the tag helper writes, run directly with no site, and the stylesheet that keeps its button reachable.</summary>
public class ConfirmComponentTests
{
    private static string CssDir => Path.Combine(Features.SiteCssTests.RepoRoot(), "Kingshot-Utils", "wwwroot", "css", "v2", "app");

    private static async Task<string> RenderAsync(KConfirmTagHelper helper, TagHelperAttributeList? attributes = null)
    {
        var context = new TagHelperContext(attributes ?? [], new Dictionary<object, object>(), "id");
        var output = new TagHelperOutput(
            "k-confirm",
            attributes ?? [],
            (_, _) =>
            {
                var content = new DefaultTagHelperContent();
                content.SetHtmlContent("<form action=\"/x\"></form>");
                return Task.FromResult<TagHelperContent>(content);
            }
        );
        await helper.ProcessAsync(context, output);
        using var writer = new StringWriter();
        output.WriteTo(writer, HtmlEncoder.Default);
        return writer.ToString();
    }

    [Fact]
    public async Task Danger_is_the_default_and_asks_above_the_real_action()
    {
        var html = await RenderAsync(new KConfirmTagHelper { Trigger = "Delete", Question = "Sure?" });

        Assert.StartsWith("<details", html);
        Assert.Contains("class=\"k-confirm k-confirm--danger\"", html);
        Assert.Matches("<summary class=\"[^\"]*k-btn[^\"]*k-danger", html);
        Assert.DoesNotContain(" open", html[..html.IndexOf('>')]);
        Assert.True(html.IndexOf("Sure?", StringComparison.Ordinal) < html.IndexOf("<form", StringComparison.Ordinal), "the question comes before the action");
    }

    [Fact]
    public async Task Neutral_variant_has_no_danger_marks()
    {
        var html = await RenderAsync(new KConfirmTagHelper { Trigger = "Go", Question = "Sure?", Variant = "neutral" });

        Assert.Contains("class=\"k-confirm\"", html);
        Assert.DoesNotContain("k-confirm--danger", html);
        Assert.DoesNotContain("k-danger", html);
    }

    [Fact]
    public async Task Trigger_label_open_and_page_classes_are_kept()
    {
        var html = await RenderAsync(
            new KConfirmTagHelper { Trigger = "Remove", TriggerLabel = "Remove Discord", Question = "Sure?", Open = true },
            new TagHelperAttributeList { { "class", "page-extra" } }
        );

        Assert.Contains("aria-label=\"Remove Discord\"", html);
        Assert.Contains("open=\"open\"", html[..html.IndexOf('>')]);
        Assert.Matches("class=\"page-extra k-confirm k-confirm--danger\"", html);
    }

    [Fact]
    public void Confirm_css_is_a_component_and_its_button_is_a_k_btn()
    {
        var css = File.ReadAllText(Path.Combine(CssDir, "24-confirm.css")).Replace("\r\n", "\n");

        Assert.Contains("@layer k-components {", css);
        Assert.Contains(".k-confirm > summary::-webkit-details-marker", css);
        Assert.Contains(".k-btn.k-danger", css);
        // The summary is a k-btn, which owns the 44px target and the focus ring.
        var buttons = File.ReadAllText(Path.Combine(CssDir, "20-buttons.css"));
        Assert.Matches(@"\.k-btn \{[^}]*min-block-size: var\(--k-tap\)", buttons);
        Assert.Matches(@"\.k-btn:focus-visible \{[^}]*outline: var\(--k-focus-width\) solid var\(--k-focus\)", buttons);
        Assert.DoesNotContain(".k-confirm", File.ReadAllText(Path.Combine(CssDir, "60-accounts.css")).Split("@layer k-pages")[1]);
    }
}
