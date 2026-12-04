using System.Net;
using System.Text.RegularExpressions;

namespace Kingshot_Utils.Tests.Admin;

/// <summary>
/// A form as the page rendered it, read the way a browser would send it: every named control inside the form (and any control
/// elsewhere that points at the form with <c>form="id"</c>) with the value it shows now. A test changes the values it cares
/// about and posts the rest as rendered, so a field whose name changed in the markup stops saving here, not on the live site.
/// </summary>
public sealed class RenderedForm
{
    private static readonly Regex FormTag = new(@"<form\b([^>]*)>", RegexOptions.IgnoreCase);
    private static readonly Regex ControlTag = new(
        @"<(input|select|textarea)\b([^>]*)>(?:(.*?)</\1>)?",
        RegexOptions.IgnoreCase | RegexOptions.Singleline
    );
    private static readonly Regex Attribute = new(@"([\w:-]+)(?:=""([^""]*)"")?", RegexOptions.Singleline);
    private static readonly Regex OptionTag = new(@"<option\b([^>]*)>(.*?)</option>", RegexOptions.IgnoreCase | RegexOptions.Singleline);

    private readonly List<KeyValuePair<string, string>> _fields;

    private readonly IReadOnlyCollection<string> _offered;

    private RenderedForm(string action, List<KeyValuePair<string, string>> fields, IReadOnlyCollection<string>? offered = null)
    {
        Action = action;
        _fields = fields;
        _offered = offered ?? fields.Select(f => f.Key).ToList();
    }

    public string Action { get; }

    /// <summary>The names the browser would send, in page order (the antiforgery token is left out: the session adds its own).</summary>
    public IReadOnlyList<string> Names => _fields.Select(f => f.Key).Where(n => n != "__RequestVerificationToken").ToList();

    public IReadOnlyList<KeyValuePair<string, string>> Fields => _fields;

    /// <summary>Every name the form offers, including boxes that are not ticked now: the form's contract with its controller, in any order.</summary>
    public IReadOnlyList<string> Offered => _offered.Where(n => n != "__RequestVerificationToken").Distinct().Order(StringComparer.Ordinal).ToList();

    /// <summary>The value the page shows for <paramref name="name"/> (the last one, so a checkbox's ticked value wins over its hidden twin).</summary>
    public string? Value(string name) => _fields.LastOrDefault(f => f.Key == name).Value;

    /// <summary>Finds the form that posts to <paramref name="action"/> (the <paramref name="index"/>th, for repeated rows).</summary>
    public static RenderedForm Find(string html, string action, int index = 0)
    {
        var matches = FormTag
            .Matches(html)
            .Where(m => WebUtility.HtmlDecode(AttributeOf(m.Groups[1].Value, "action") ?? "") == action)
            .ToList();
        Assert.True(matches.Count > index, $"No form posts to {action} (found {matches.Count}).");
        var open = matches[index];
        var close = html.IndexOf("</form>", open.Index, StringComparison.OrdinalIgnoreCase);
        Assert.True(close > 0, "The form is not closed.");
        var inside = html[(open.Index + open.Length)..close];
        var id = AttributeOf(open.Groups[1].Value, "id");

        var fields = new List<KeyValuePair<string, string>>();
        var offered = new List<string>();
        foreach (Match c in ControlTag.Matches(inside))
            Add(fields, offered, c, owned: true);
        if (id is not null)
        {
            // Controls that sit outside the form tag but belong to it (a table row's inputs).
            var outside = html.Remove(open.Index, close - open.Index);
            foreach (Match c in ControlTag.Matches(outside))
                if (AttributeOf(c.Groups[2].Value, "form") == id)
                    Add(fields, offered, c, owned: false);
        }
        return new RenderedForm(action, fields, offered);
    }

    /// <summary>Replaces what the page shows for <paramref name="name"/> (all of it, so a ticked box and its twin become one value).</summary>
    public RenderedForm With(string name, string value)
    {
        // The page must offer the control (a box that is not ticked yet still counts).
        Assert.Contains(name, _offered);
        var copy = _fields.Where(f => f.Key != name).ToList();
        var at = _fields.FindIndex(f => f.Key == name);
        copy.Insert(at < 0 ? copy.Count : Math.Min(at, copy.Count), new(name, value));
        return new RenderedForm(Action, copy, _offered);
    }

    /// <summary>A submit button's own name and value, which a browser sends for the button that was pressed.</summary>
    public RenderedForm Pressing(string name, string value) => new(Action, [.. _fields, new(name, value)], _offered);

    /// <summary>The same fields sent to another address (a second submit button with its own <c>formaction</c>).</summary>
    public RenderedForm PostWith(string action) => new(action, _fields, _offered);

    /// <summary>A browser sends nothing for an unticked box.</summary>
    public RenderedForm Without(string name) => new(Action, _fields.Where(f => f.Key != name).ToList(), _offered);

    /// <summary>Posts the form with the session's antiforgery token, from the page it was read off.</summary>
    public Task<HttpResponseMessage> PostAsync(AdminSession owner, string pageUrl) =>
        owner.PostFormPairsAsync(pageUrl, Action, _fields.Where(f => f.Key != "__RequestVerificationToken"));

    private static void Add(List<KeyValuePair<string, string>> fields, List<string> offered, Match control, bool owned)
    {
        var tag = control.Groups[1].Value.ToLowerInvariant();
        var attrs = control.Groups[2].Value;
        var name = AttributeOf(attrs, "name");
        if (string.IsNullOrEmpty(name) || HasFlag(attrs, "disabled"))
            return;
        // A control inside the form that names another form belongs to that one.
        if (owned && AttributeOf(attrs, "form") is { Length: > 0 })
            return;

        switch (tag)
        {
            case "input":
                var type = (AttributeOf(attrs, "type") ?? "text").ToLowerInvariant();
                if (type is "submit" or "button" or "image" or "reset" or "file")
                    return;
                offered.Add(name);
                var value = WebUtility.HtmlDecode(AttributeOf(attrs, "value") ?? (type is "checkbox" or "radio" ? "on" : ""));
                if (type is "checkbox" or "radio" && !HasFlag(attrs, "checked"))
                    return;
                fields.Add(new(name, value));
                break;
            case "textarea":
                offered.Add(name);
                fields.Add(new(name, WebUtility.HtmlDecode(control.Groups[3].Value).TrimStart('\r', '\n')));
                break;
            case "select":
                offered.Add(name);
                var options = OptionTag.Matches(control.Groups[3].Value).ToList();
                var chosen = options.FirstOrDefault(o => HasFlag(o.Groups[1].Value, "selected")) ?? options.FirstOrDefault();
                if (chosen is not null)
                    fields.Add(new(name, WebUtility.HtmlDecode(AttributeOf(chosen.Groups[1].Value, "value") ?? chosen.Groups[2].Value)));
                break;
        }
    }

    private static string? AttributeOf(string attrs, string name)
    {
        foreach (Match a in Attribute.Matches(attrs))
            if (string.Equals(a.Groups[1].Value, name, StringComparison.OrdinalIgnoreCase))
                return a.Groups[2].Success ? a.Groups[2].Value : "";
        return null;
    }

    private static bool HasFlag(string attrs, string name) => AttributeOf(attrs, name) is not null;
}
