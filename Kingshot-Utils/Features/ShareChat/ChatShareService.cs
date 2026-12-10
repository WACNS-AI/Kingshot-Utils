using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Settings;
using Microsoft.Extensions.Localization;

namespace Kingshot_Utils.Features.ShareChat;

/// <summary>Builds one "Copy for chat" text: the source's document, formatted for one app with the limits and zones from settings.</summary>
public sealed class ChatShareService(
    IEnumerable<IChatShareSource> sources,
    ISettings settings,
    ISiteSettingsService site,
    IAccessService access,
    IStringLocalizer<SharedResource> l
)
{
    public IChatShareSource? SourceFor(string kind) =>
        sources.FirstOrDefault(source => string.Equals(source.Kind, kind, StringComparison.Ordinal));

    /// <summary>
    /// True when the reader may copy this kind: the <c>share.chat</c> switch and the source's feature must both be allowed for them.
    /// The text endpoint and the button use the same answer, so a kind the reader may not copy shows no button and returns 404.
    /// </summary>
    public async Task<bool> MayCopyAsync(string kind, CancellationToken ct)
    {
        var source = SourceFor(kind);
        if (source is null)
            return false;
        return await access.GateAsync(ChatShareFeatures.Share, ct) is FeatureGate.Allowed
            && await access.GateAsync(source.FeatureKey, ct) is FeatureGate.Allowed;
    }

    /// <summary>The text, or null when the kind is unknown or the key has nothing to copy. Reads stored data only.</summary>
    /// <param name="senderZone">The signed-in reader's IANA zone, added to the time lines; null for an anonymous visitor.</param>
    public async Task<ChatShareText?> RenderAsync(
        string kind,
        string key,
        ChatFormat format,
        string? senderZone,
        string baseUrl,
        string cultureName,
        CancellationToken ct
    )
    {
        var source = SourceFor(kind);
        if (source is null)
            return null;

        var zones = (await settings.GetAsync(ChatShareSettings.TimeZones, ct)).ToList();
        if (senderZone is not null)
            zones.Add(senderZone);
        var siteName = (await site.GetAsync(ct)).NameFor(cultureName);
        var context = new ChatContext(cultureName, zones, siteName, baseUrl);

        var doc = await source.BuildAsync(key, context, ct);
        if (doc is null)
            return null;

        var options = new ChatFormatOptions(
            await settings.GetAsync(ChatShareSettings.MaxLength(format), ct),
            await settings.GetAsync(ChatShareSettings.DiscordSuppressEmbed, ct),
            l["ChatShare.More"].Value
        );
        var text = ChatFormatter.Render(doc, format, context, options);
        return new ChatShareText(text, text.Length);
    }
}
