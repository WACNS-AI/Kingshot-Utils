using System.Text.Encodings.Web;

using Kingshot_Utils.Features.Shell;

namespace Kingshot_Utils.Features.Access;

/// <summary>The self-contained 403 page for a blocked address. Inline CSS only: no scripts, fonts or other files.</summary>
public static class BlockedPage
{
    private static readonly string Css =
        ("html{background:@night;color-scheme:dark}"
        + "body{margin:0;min-height:100vh;display:grid;place-items:center;padding:16px;box-sizing:border-box;"
        + "font-family:system-ui,-apple-system,'Segoe UI',sans-serif;color:@day;background:@night;"
        + "background-image:radial-gradient(60rem 30rem at 50% -10%,#111116,@night 60%)}"
        + ".blocked-panel{box-sizing:border-box;width:100%;max-width:28rem;padding:24px;border-radius:16px;"
        + "border:1px solid #7b5bff;background:#111116;display:grid;gap:16px;justify-items:center;text-align:center}"
        + ".blocked-crest{display:block}"
        + ".blocked-code{margin:0;font-family:ui-monospace,SFMono-Regular,Menlo,Consolas,monospace;font-size:4rem;"
        + "font-weight:700;line-height:1;color:#00d4ff}"
        + ".blocked-rule{width:100%;border:0;border-top:1px solid #2a2a31;margin:0}"
        + ".blocked-message{display:grid;gap:12px;margin:0;font-size:1rem;line-height:1.6;color:#8e8e96;"
        + "overflow-wrap:anywhere}"
        + ".blocked-message p{margin:0}"
        + ".blocked-message p[dir=rtl]{color:@day}").Replace("@night", ThemeColors.Night).Replace("@day", ThemeColors.Day);

    private const string Crest =
        "<svg class=\"blocked-crest\" viewBox=\"0 0 48 48\" width=\"48\" height=\"48\" aria-hidden=\"true\" focusable=\"false\">"
        + "<path d=\"M24 4 40 10v12c0 11-7 19-16 22C15 41 8 33 8 22V10z\" fill=\"none\" stroke=\"#00d4ff\" stroke-width=\"2.5\" stroke-linejoin=\"round\"/>"
        + "</svg>";

    /// <summary>Full HTML document. A non-empty custom message is HTML-encoded; otherwise the bilingual default is shown.</summary>
    public static string Render(string? customMessage)
    {
        var message = string.IsNullOrEmpty(customMessage)
            ? $"<p>{IpBlockMiddleware.DefaultMessage}</p><p dir=\"rtl\" lang=\"ar\">{IpBlockMiddleware.DefaultMessageAr}</p>"
            : $"<p dir=\"auto\">{HtmlEncoder.Default.Encode(customMessage)}</p>";

        return "<!doctype html>\n"
            + "<html lang=\"en\">\n<head>\n"
            + "<meta charset=\"utf-8\">\n"
            + "<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n"
            + "<meta name=\"color-scheme\" content=\"dark\">\n"
            + "<title>403</title>\n"
            + "<style>" + Css + "</style>\n"
            + "</head>\n"
            + "<body data-ip-blocked>\n"
            + "<main class=\"blocked-panel\">\n"
            + Crest + "\n"
            + "<h1 class=\"blocked-code\">403</h1>\n"
            + "<hr class=\"blocked-rule\">\n"
            + "<div class=\"blocked-message\">" + message + "</div>\n"
            + "</main>\n"
            + "</body>\n</html>";
    }
}
