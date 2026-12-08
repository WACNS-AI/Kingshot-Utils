using System.Globalization;
using System.Resources;
using System.Text.RegularExpressions;
using Kingshot_Utils.Settings;
using Microsoft.Extensions.Caching.Memory;

namespace Kingshot_Utils.Features.Notifications;

/// <summary>Everything the renderer needs to turn a stored message into text for one recipient and channel.</summary>
/// <param name="Args">Message arguments overlaid with the delivery's own (text values).</param>
/// <param name="Items">The items of a merged batch (codes), all of them; the renderer lists the first few.</param>
/// <param name="HideDetails">Push only: the generic "You have a new alert" text replaces the real one (the inbox keeps the real text).</param>
public sealed record RenderRequest(
    string TypeKey,
    string DedupeKey,
    IReadOnlyDictionary<string, string> Args,
    IReadOnlyList<string> Items,
    int Count,
    string? Url,
    DateTime? EventUtc,
    string Culture,
    string TimeZoneId,
    ChannelLimits Limits,
    bool HideDetails,
    string SiteName
);

public interface INotificationRenderer
{
    /// <summary>
    /// Title and body in the recipient's culture: the owner's template for (type, culture) when it is not empty, else the resource text.
    /// Placeholders come from the arguments; an unknown one is left out, never shown raw. A render error falls back to the type's plain
    /// title: a delivery is never lost to a template mistake.
    /// </summary>
    Task<RenderedMessage> RenderAsync(RenderRequest r, CancellationToken ct);
}

public sealed partial class NotificationRenderer(
    INotificationCatalog catalog,
    NotificationStore store,
    ISettings settings,
    IMemoryCache cache,
    ILogger<NotificationRenderer>? logger = null
) : INotificationRenderer
{
    private static readonly ResourceManager Strings = new("Kingshot_Utils.Resources.SharedResource", typeof(NotificationRenderer).Assembly);
    private static readonly TimeSpan TemplateCache = TimeSpan.FromSeconds(30);
    public const string HideDetailsBodyKey = "Notify.HideDetails.Body";
    public const string MoreKey = "Notify.Batch.More";
    public const string NoTimeSuffix = ".NoTime";

    /// <summary>The cache key of the owner's template overrides (30 seconds); the Templates page drops it after a save.</summary>
    public const string TemplateCacheKey = "notify:templates";

    [GeneratedRegex(@"\{(\w+)\}", RegexOptions.CultureInvariant, 250)]
    private static partial Regex Placeholder();

    public async Task<RenderedMessage> RenderAsync(RenderRequest r, CancellationToken ct)
    {
        var culture = SafeCulture(r.Culture);
        var type = catalog.Find(r.TypeKey);
        string title,
            body;
        try
        {
            if (type is null)
                throw new InvalidOperationException("unknown type");
            var template = await TemplateAsync(type.Key, culture.TwoLetterISOLanguageName, ct).ConfigureAwait(false);
            var many = r.Count > 1 && type.ManyBodyKey is not null;
            var maxItems = Math.Clamp(await settings.GetAsync(NotifySettings.BatchMaxItems, ct).ConfigureAwait(false), 1, 20);
            var values = new Dictionary<string, string>(r.Args, StringComparer.Ordinal)
            {
                ["when"] = r.EventUtc is { } t ? FormatWhen(t, r.TimeZoneId, culture) : "",
                ["count"] = r.Count.ToString(culture),
                ["items"] = string.Join(", ", r.Items.Take(maxItems)),
                ["more"] = r.Items.Count > maxItems ? " " + Fill(Text(MoreKey, culture), new Dictionary<string, string> { ["n"] = (r.Items.Count - maxItems).ToString(culture) }) : "",
                ["site"] = r.SiteName,
            };

            // An argument written per language ("name.ar") wins over the plain one for a reader of that language.
            var langSuffix = "." + culture.TwoLetterISOLanguageName;
            foreach (var (k, v) in r.Args)
                if (k.Length > langSuffix.Length && k.EndsWith(langSuffix, StringComparison.Ordinal))
                    values[k[..^langSuffix.Length]] = v;

            title = !string.IsNullOrWhiteSpace(template?.Title) ? template.Title : Text(type.TitleKey, culture);
            if (many)
                body = Text(type.ManyBodyKey!, culture);
            else if (!string.IsNullOrWhiteSpace(template?.Body))
                body = template.Body;
            else
                body = SingleBody(type, r, culture);
            title = Fill(title, values);
            body = Fill(body, values);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning(ex, "Rendering notification type {TypeKey} failed; its plain title is used", r.TypeKey);
            title = type is null ? r.SiteName : Text(type.TitleKey, culture);
            body = "";
        }

        if (r.HideDetails)
        {
            title = r.SiteName;
            body = Text(HideDetailsBodyKey, culture);
        }

        return new RenderedMessage(
            r.TypeKey,
            Cut(title, r.Limits.MaxTitle),
            Cut(body, r.Limits.MaxBody),
            r.Url,
            culture.Name,
            culture.TextInfo.IsRightToLeft,
            r.DedupeKey,
            r.EventUtc,
            r.Count
        );
    }

    /// <summary>The single-message body: the argument's variant (<c>BodyKey.variant</c>), the no-time form when there is no time, else the plain body.</summary>
    private static string SingleBody(NotificationType type, RenderRequest r, CultureInfo culture)
    {
        if (r.Args.TryGetValue("variant", out var variant) && TryText($"{type.BodyKey}.{variant}", culture) is { } v)
            return v;
        if (r.EventUtc is null && TryText(type.BodyKey + NoTimeSuffix, culture) is { } noTime)
            return noTime;
        return Text(type.BodyKey, culture);
    }

    private async Task<TemplateRow?> TemplateAsync(string typeKey, string language, CancellationToken ct)
    {
        var all = await cache
            .GetOrCreateAsync(
                TemplateCacheKey,
                async entry =>
                {
                    entry.AbsoluteExpirationRelativeToNow = TemplateCache;
                    return await store.TemplatesAsync(ct).ConfigureAwait(false);
                }
            )
            .ConfigureAwait(false);
        return all?.FirstOrDefault(t => t.TypeKey == typeKey && string.Equals(t.Culture, language, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The resource text of a key in a culture (English when that language has none); the key itself only if both are missing.</summary>
    public static string Text(string key, CultureInfo culture) => TryText(key, culture) ?? key;

    private static string? TryText(string key, CultureInfo culture) =>
        Strings.GetString(key, culture) ?? Strings.GetString(key, CultureInfo.GetCultureInfo("en"));

    /// <summary>Replaces <c>{name}</c> from the values; a name with no value becomes empty.</summary>
    public static string Fill(string text, IReadOnlyDictionary<string, string> values)
    {
        var filled = Placeholder().Replace(text, m => values.TryGetValue(m.Groups[1].Value, out var v) ? v : "");
        return Regex.Replace(filled, @"[ \t]{2,}", " ").Trim();
    }

    public static string FormatWhen(DateTime utc, string timeZoneId, CultureInfo culture)
    {
        var zone = QuietHours.Zone(timeZoneId) ?? TimeZoneInfo.Utc;
        var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone);
        return local.ToString("ddd d MMM, HH:mm", culture);
    }

    /// <summary>Cuts at a word boundary and adds an ellipsis when the text is longer than the limit (0 = no limit).</summary>
    public static string Cut(string text, int max)
    {
        if (max <= 0 || text.Length <= max)
            return text;
        var room = max - 1;
        var space = text.LastIndexOf(' ', room);
        var end = space > room / 2 ? space : room;
        return text[..end].TrimEnd(' ', ',', '.', ';', ':', '-') + "…";
    }

    private static CultureInfo SafeCulture(string name)
    {
        try
        {
            return CultureInfo.GetCultureInfo(string.IsNullOrWhiteSpace(name) ? "en" : name);
        }
        catch (CultureNotFoundException)
        {
            return CultureInfo.GetCultureInfo("en");
        }
    }
}
