using System.Net;
using System.Text.RegularExpressions;

namespace Kingshot_Utils.Tests.Admin;

/// <summary>
/// One form as the page renders it: its action, method, and every named control with the value a browser would send if the
/// owner pressed the button without typing. Tests use it to post a form the way a browser does, so a renamed or dropped
/// field fails the test instead of silently saving nothing.
/// </summary>
internal sealed class RenderedForm
{
    private const string Token = "__RequestVerificationToken";

    private RenderedForm(string action, string method, List<Control> controls)
    {
        Action = action;
        Method = method;
        Controls = controls;
    }

    public string Action { get; }
    public string Method { get; }

    private List<Control> Controls { get; }

    /// <summary>Every named control, sent or not (an unticked box, a disabled box), once per name, sorted.</summary>
    public IReadOnlyList<string> Names => Controls.Select(c => c.Name).Distinct().Order(StringComparer.Ordinal).ToList();

    /// <summary>Changes for <see cref="SubmitAsync"/> written as pairs; a null value takes the control out, as unticking does.</summary>
    public static Dictionary<string, string?> Changes(params (string Name, string? Value)[] pairs) =>
        pairs.ToDictionary(p => p.Name, p => p.Value);

    /// <summary>The names the page offers for the owner to change: <see cref="Names"/> without the antiforgery token.</summary>
    public IReadOnlyList<string> Offered => Names.Where(n => n != Token).ToList();

    /// <summary>Everything a browser would send for this form right now, in page order.</summary>
    public IReadOnlyList<KeyValuePair<string, string>> Fields => Sent();

    public bool HasAntiforgeryToken => Controls.Any(c => c.Name == Token);

    /// <summary>The value a browser would send for <paramref name="name"/>, or null when it would send nothing.</summary>
    public string? ValueOf(string name) => Sent().FirstOrDefault(p => p.Key == name).Value;

    /// <summary>All forms on the page, in page order.</summary>
    public static List<RenderedForm> All(string html) =>
        Regex
            .Matches(html, @"<form\b([^>]*)>(.*?)</form>", RegexOptions.Singleline)
            .Select(m =>
            {
                var formAttributes = Attributes(m.Groups[1].Value);
                var form = Parse(formAttributes, m.Groups[2].Value);
                // Controls outside the tag that name this form with form="id" (a table row's inputs) belong to it too.
                if (formAttributes.TryGetValue("id", out var formId))
                    form.Controls.AddRange(Parse(formAttributes, html.Remove(m.Index, m.Length), formId).Controls);
                // Inside a confirm when the nearest confirm opened before this form has not been closed yet.
                var before = html[..m.Index];
                // A v2 page asks inside a closed fold (details.k-fold) the same way.
                var open = Regex.Matches(before, @"<details[^>]*class=""(?:kc-confirm|k-fold)").Select(d => d.Index).DefaultIfEmpty(-1).Max();
                form.InsideConfirm = open >= 0 && !before[open..].Contains("</details>", StringComparison.Ordinal);
                return form;
            })
            .ToList();

    /// <summary>The inside of every <c>details.kc-confirm</c> on the page, closed or open, in page order (a confirm that holds the
    /// typed word and the submit button of a form that encloses it).</summary>
    public static List<string> Confirms(string html) =>
        Regex.Matches(html, "<details class=\"kc-confirm[^\"]*\"[^>]*>(.*?)</details>", RegexOptions.Singleline).Select(m => m.Groups[1].Value).ToList();

    /// <summary>True when the form sits inside a <c>details.kc-confirm</c>, so the button asks before it acts.</summary>
    public bool InsideConfirm { get; private set; }

    /// <summary>The forms whose action is exactly <paramref name="action"/> (the page may repeat one per row).</summary>
    public static List<RenderedForm> With(string html, string action) => All(html).Where(f => f.Action == action).ToList();

    /// <summary>The one form with this action; fails when the page has none or several.</summary>
    public static RenderedForm One(string html, string action)
    {
        var found = With(html, action);
        Assert.True(found.Count == 1, $"expected one form with action {action}, found {found.Count}");
        return found[0];
    }

    /// <summary>
    /// Posts the form from <paramref name="pageUrl"/> as a browser would: every control it sends, then <paramref name="changes"/>
    /// on top (a null value takes the control out, as unticking a box does). The antiforgery token is the session's own.
    /// </summary>
    public Task<HttpResponseMessage> SubmitAsync(
        AdminSession owner,
        string pageUrl,
        IDictionary<string, string?>? changes = null,
        string? action = null,
        IEnumerable<KeyValuePair<string, string>>? pressed = null
    )
    {
        Assert.Equal("post", Method);
        Assert.True(HasAntiforgeryToken, $"form {Action} has no antiforgery token");
        var fields = Sent().Where(p => p.Key != Token).ToList();
        foreach (var (name, value) in changes ?? new Dictionary<string, string?>())
        {
            Assert.True(Controls.Any(c => c.Name == name), $"form {Action} has no control named {name}");
            fields.RemoveAll(p => p.Key == name);
            if (value is not null)
                fields.Add(new(name, value));
        }

        // A submit button sends its own name and value when it is the one pressed (and a button with a formaction posts there).
        fields.AddRange(pressed ?? []);
        return owner.PostFormPairsAsync(pageUrl, action ?? Action, fields);
    }

    private List<KeyValuePair<string, string>> Sent() =>
        Controls
            .Where(c => !c.Disabled && (c.Kind is not ("checkbox" or "radio") || c.Checked))
            .Select(c => new KeyValuePair<string, string>(c.Name, c.Value))
            .ToList();

    private static RenderedForm Parse(Dictionary<string, string> form, string inner, string? onlyFor = null)
    {
        var controls = new List<Control>();
        foreach (Match m in Regex.Matches(inner, @"<(input|select|textarea)\b([^>]*)>(?:(.*?)</\1>)?", RegexOptions.Singleline))
        {
            var attributes = Attributes(m.Groups[2].Value);
            // Inside the form tag a control that names another form belongs to that one; outside it only controls naming this one count.
            if (onlyFor is null ? attributes.ContainsKey("form") : attributes.GetValueOrDefault("form") != onlyFor)
                continue;
            if (!attributes.TryGetValue("name", out var name) || name.Length == 0)
                continue;
            var disabled = attributes.ContainsKey("disabled");
            switch (m.Groups[1].Value)
            {
                case "input":
                    var kind = attributes.GetValueOrDefault("type", "text");
                    if (kind is "submit" or "button")
                        break;
                    controls.Add(
                        new Control(
                            name,
                            kind,
                            attributes.GetValueOrDefault("value", kind is "checkbox" or "radio" ? "on" : ""),
                            attributes.ContainsKey("checked"),
                            disabled
                        )
                    );
                    break;
                case "select":
                    var options = Regex
                        .Matches(m.Groups[3].Value, @"<option\b([^>]*)>(.*?)</option>", RegexOptions.Singleline)
                        .Select(o => (Attributes: Attributes(o.Groups[1].Value), Text: WebUtility.HtmlDecode(o.Groups[2].Value)))
                        .ToList();
                    var chosen = options.FirstOrDefault(o => o.Attributes.ContainsKey("selected"));
                    if (chosen.Attributes is null && options.Count > 0)
                        chosen = options[0];
                    controls.Add(
                        new Control(name, "select", chosen.Attributes?.GetValueOrDefault("value", chosen.Text) ?? "", false, disabled)
                    );
                    break;
                default:
                    controls.Add(new Control(name, "textarea", WebUtility.HtmlDecode(m.Groups[3].Value), false, disabled));
                    break;
            }
        }

        return new RenderedForm(form.GetValueOrDefault("action", ""), form.GetValueOrDefault("method", "get").ToLowerInvariant(), controls);
    }

    private static Dictionary<string, string> Attributes(string tag) =>
        Regex
            .Matches(tag, "([\\w:-]+)(?:=\"([^\"]*)\")?")
            .GroupBy(a => a.Groups[1].Value)
            .ToDictionary(g => g.Key, g => WebUtility.HtmlDecode(g.First().Groups[2].Value));

    private sealed record Control(string Name, string Kind, string Value, bool Checked, bool Disabled);
}
