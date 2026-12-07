namespace Kingshot_Utils.Features.Search;

/// <summary>Markup for a search line: the text encoded, with each [TAG] set in its own left-to-right isolate so the brackets do not mirror in right-to-left text.</summary>
public static class SpotlightText
{
    private static readonly System.Text.RegularExpressions.Regex Tag = new(@"\[[^\]]*\]", System.Text.RegularExpressions.RegexOptions.Compiled, TimeSpan.FromMilliseconds(100));

    public static Microsoft.AspNetCore.Html.IHtmlContent Isolate(string? text) =>
        new Microsoft.AspNetCore.Html.HtmlString(Tag.Replace(System.Net.WebUtility.HtmlEncode(text ?? ""), m => "<bdi dir=\"ltr\">" + m.Value + "</bdi>"));

    /// <summary>"[TAG]" in its own isolate, for a title that carries an alliance tag.</summary>
    public static Microsoft.AspNetCore.Html.IHtmlContent TagOf(string tag) => Isolate("[" + tag + "]");
}
