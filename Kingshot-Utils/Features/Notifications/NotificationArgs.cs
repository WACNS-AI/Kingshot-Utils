using Kingshot_Utils.Features.Events;

namespace Kingshot_Utils.Features.Notifications;

/// <summary>
/// Conventions for the arguments a handler puts on an intent or a delivery. Arguments are culture-neutral text; these three rules let one
/// message read differently per recipient and channel without the handler knowing either.
/// </summary>
public static class NotifyArgs
{
    /// <summary>Picks the body variant (<c>BodyKey.&lt;variant&gt;</c>); the type's plain body when the variant has no text.</summary>
    public const string Variant = "variant";

    /// <summary>The variant a channel other than the inbox uses instead of <see cref="Variant"/> (a value with no text gives the plain body).</summary>
    public const string PushVariant = "push_variant";

    /// <summary>An argument whose name starts with this exists only in the inbox: push, Discord and every other channel never see it.</summary>
    public const string InboxOnlyPrefix = "inbox_";

    /// <summary>
    /// The arguments as one channel may see them. The inbox keeps everything except the push variant; every other channel swaps in the push
    /// variant and loses the inbox-only arguments (an owner's free-text note belongs on the user's own page, not on a lock screen).
    /// </summary>
    public static Dictionary<string, string> ForChannel(string channelKey, IReadOnlyDictionary<string, string> args)
    {
        var result = new Dictionary<string, string>(args, StringComparer.Ordinal);
        var push = result.GetValueOrDefault(PushVariant);
        result.Remove(PushVariant);
        if (channelKey == ChannelKeys.InApp)
            return result;
        if (push is not null)
        {
            if (push.Length == 0)
                result.Remove(Variant);
            else
                result[Variant] = push;
        }

        foreach (var key in result.Keys.Where(k => k.StartsWith(InboxOnlyPrefix, StringComparison.Ordinal)).ToList())
            result.Remove(key);
        return result;
    }

    /// <summary>
    /// A name the owner wrote per language, as arguments: <paramref name="key"/> in the default language and <c>key.&lt;lang&gt;</c> for
    /// each other one, so each recipient reads the name in their own language (the renderer prefers <c>key.&lt;lang&gt;</c>).
    /// </summary>
    public static void AddLocalized(IDictionary<string, object?> args, string key, IReadOnlyDictionary<string, string> texts, string fallback)
    {
        var plain = LocalizedText.Pick(texts, System.Globalization.CultureInfo.GetCultureInfo(LocalizedText.Fallback));
        args[key] = string.IsNullOrWhiteSpace(plain) ? fallback : plain;
        foreach (var (lang, text) in texts)
            if (!string.IsNullOrWhiteSpace(text) && lang.Length >= 2)
                args[key + "." + lang.Split('-')[0].ToLowerInvariant()] = text.Trim();
    }

    /// <summary>The name of an event type as arguments (<c>name</c> and <c>name.&lt;lang&gt;</c>); the slug when the type is gone.</summary>
    public static Dictionary<string, object?> ForEventType(EventType? type, string slugFallback)
    {
        var args = new Dictionary<string, object?>(StringComparer.Ordinal);
        AddLocalized(args, "name", type?.Names ?? new Dictionary<string, string>(), type?.Slug ?? slugFallback);
        return args;
    }
}
