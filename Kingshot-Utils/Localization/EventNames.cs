using System.Text;
using Microsoft.Extensions.Localization;

namespace Kingshot_Utils.Localization;

/// <summary>
/// Event and event-category names from the API are English. Known names have a translation under
/// <c>Event.&lt;slug&gt;</c>; anything else shows the API name unchanged.
/// </summary>
public static class EventNames
{
    public const string KeyPrefix = "Event.";

    /// <summary>"Champion's Way" becomes "champions-way": lowercase ASCII letters and digits, words joined by "-".</summary>
    public static string Slug(string name)
    {
        var sb = new StringBuilder(name.Length);
        var pendingDash = false;
        foreach (var ch in name.Trim().ToLowerInvariant())
        {
            if (ch is '\'' or '’')
                continue;
            if (ch is >= 'a' and <= 'z' or >= '0' and <= '9')
            {
                if (pendingDash && sb.Length > 0)
                    sb.Append('-');
                pendingDash = false;
                sb.Append(ch);
            }
            else
            {
                pendingDash = true;
            }
        }

        return sb.ToString();
    }

    /// <summary>The localized name of <paramref name="name"/>, or the name itself when no translation is known.</summary>
    public static string Display(IStringLocalizer l, string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return name ?? "";
        var slug = Slug(name);
        if (slug.Length == 0)
            return name;
        var text = l[KeyPrefix + slug];
        return text.ResourceNotFound || string.IsNullOrWhiteSpace(text.Value) ? name : text.Value;
    }
}
