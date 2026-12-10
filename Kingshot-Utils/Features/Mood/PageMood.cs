namespace Kingshot_Utils.Features.Mood;

/// <summary>
/// The mood one response sets for its own page (spec S5-b2: a KvK war room whose kingdom is in prep or battle lights its page even when
/// the site's home kingdom is calm). It lives on the request, so it never reaches another visitor or the cached site mood.
/// </summary>
public static class PageMood
{
    private const string ItemKey = "mood.page";

    public static void Set(HttpContext ctx, MoodId mood) => ctx.Items[ItemKey] = mood;

    /// <summary>The mood the response set for itself; null when it set none (the site's mood applies).</summary>
    public static MoodId? Get(HttpContext ctx) => ctx.Items.TryGetValue(ItemKey, out var value) && value is MoodId mood ? mood : null;
}
