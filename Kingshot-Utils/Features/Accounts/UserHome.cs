using Kingshot_Utils.Data;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Accounts;

/// <summary>The kingdom (and optional alliance tag) a page treats as home. <see cref="Personal"/>: the player chose it. <see cref="Remembered"/>: this device viewed it last (the header chip only).</summary>
public sealed record HomeChoice(int Kid, string? Tag, bool Personal, bool Remembered = false);

/// <summary>A signed-in player's own home kingdom, saved on their account row.</summary>
public sealed class UserHomeStore(IMySqlDb db)
{
    public async Task<(int Kid, string? Tag)?> GetAsync(long userId, CancellationToken ct = default)
    {
        var row = await db.QuerySingleOrDefaultAsync<Row>(
            "SELECT home_kingdom_id AS Kid, home_alliance_tag AS Tag FROM users WHERE id = @userId",
            new { userId },
            readOnly: true,
            ct: ct
        );
        return row?.Kid is > 0 and var kid ? (kid, string.IsNullOrWhiteSpace(row.Tag) ? null : row.Tag) : null;
    }

    public Task SetAsync(long userId, int kid, string? tag, CancellationToken ct = default) =>
        db.ExecuteAsync(
            "UPDATE users SET home_kingdom_id = @kid, home_alliance_tag = @tag WHERE id = @userId",
            new
            {
                userId,
                kid,
                tag,
            },
            ct
        );

    public Task ClearAsync(long userId, CancellationToken ct = default) =>
        db.ExecuteAsync("UPDATE users SET home_kingdom_id = NULL, home_alliance_tag = NULL WHERE id = @userId", new { userId }, ct);

    private sealed record Row(int? Kid, string? Tag);
}

/// <summary>
/// Which home this request uses: the signed-in player's own home when they set one, otherwise the site's home
/// (owner settings, 2585 by default). Background jobs keep using the site's home directly.
/// The site's home is read without a fallback: when the settings cannot be read the page that needs its own home fails
/// (and the error page shows), instead of rendering as if no home were configured. Only the layout's chip swallows it.
/// </summary>
public sealed class HomeKingdomResolver(ISiteSettingsService settings, CurrentVisitor visitor, UserHomeStore store)
{
    private Task<HomeChoice?>? _resolved;
    private Task<(int Kid, string? Tag)?>? _personal;

    /// <summary>The home for this request, or null when neither the player nor the site has one.</summary>
    public Task<HomeChoice?> ResolveAsync(CancellationToken ct = default) => _resolved ??= ResolveCoreAsync(ct);

    /// <summary>The signed-in player's own home, or null.</summary>
    public Task<(int Kid, string? Tag)?> PersonalAsync(CancellationToken ct = default) =>
        _personal ??= visitor.UserId is { } id ? store.GetAsync(id, ct) : Task.FromResult<(int, string?)?>(null);

    private async Task<HomeChoice?> ResolveCoreAsync(CancellationToken ct)
    {
        if (await PersonalAsync(ct) is { } mine)
            return new HomeChoice(mine.Kid, mine.Tag, Personal: true);

        var site = await settings.GetAsync(ct);
        if (site.HomeKingdomId is not (> 0 and var kid))
            return null;
        return new HomeChoice(kid, string.IsNullOrWhiteSpace(site.HomeAllianceTag) ? null : site.HomeAllianceTag.Trim(), Personal: false);
    }
}
