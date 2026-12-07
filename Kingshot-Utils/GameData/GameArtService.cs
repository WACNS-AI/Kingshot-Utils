using System.Collections.Concurrent;
using Kingshot_Utils.Components;
using Kingshot_Utils.Features.Images;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.GameData;

/// <summary>Decides, on the server, what a hero or gear piece looks like: stored art or a monogram. Never a broken image and never a remote link.</summary>
public interface IGameArt
{
    /// <summary>
    /// A hero portrait. <paramref name="sourceUrl"/> is the link the player data carries (source 1); the <c>heroes</c> table's
    /// <c>portrait_url</c> for <paramref name="heroKey"/> is source 2; neither stored yet gives a monogram.
    /// </summary>
    Task<GameArtVm> HeroAsync(string? name, string? heroKey, int? quality, int size, string? sourceUrl = null, CancellationToken ct = default);

    /// <summary>A gear icon from the <c>gear-icons</c> table row <c>{slot}:{quality}</c>, or the slot glyph.</summary>
    Task<GameArtVm> GearAsync(string? name, string? slot, int? quality, int size, CancellationToken ct = default);
}

public sealed class GameArtService(IGameData data, ImageStore images, ISettings settings, ILogger<GameArtService>? logger = null) : IGameArt
{
    // Hashes known to hold bytes now (a positive answer never goes stale: a cleared image is refetched at its next view) and fetches in flight.
    private readonly ConcurrentDictionary<string, bool> _stored = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, bool> _fetching = new(StringComparer.Ordinal);

    public async Task<GameArtVm> HeroAsync(string? name, string? heroKey, int? quality, int size, string? sourceUrl = null, CancellationToken ct = default)
    {
        if (!settings.Current(GameArtSettings.Enabled))
            return new(KGameArtKind.Hero, name, null, quality, size);

        GameRow? row = null;
        if (!string.IsNullOrWhiteSpace(heroKey))
            row = await data.RowAsync(GameArtTables.Heroes, heroKey.Trim().ToLowerInvariant(), ct);
        var url = sourceUrl is { Length: > 0 } ? sourceUrl : row?.Text(GameArtTables.PortraitUrl);
        return new(KGameArtKind.Hero, name, await HashAsync(url, ct), quality ?? row?.Int(GameArtTables.Quality), size);
    }

    public async Task<GameArtVm> GearAsync(string? name, string? slot, int? quality, int size, CancellationToken ct = default)
    {
        if (!settings.Current(GameArtSettings.Enabled))
            return new(KGameArtKind.Gear, name, null, quality, size, slot);

        string? url = null;
        if (!string.IsNullOrWhiteSpace(slot) && quality is >= GameArtVm.MinQuality and <= GameArtVm.MaxQuality)
            url = (await data.RowAsync(GameArtTables.GearIcons, GameArtTables.GearRowKey(slot.Trim().ToLowerInvariant(), quality.Value), ct))?.Text(GameArtTables.IconUrl);
        return new(KGameArtKind.Gear, name, await HashAsync(url, ct), quality, size, slot);
    }

    /// <summary>
    /// The image-store hash when the picture is already stored; otherwise null (a monogram now) and, when the owner allows fetching,
    /// the fetch starts in the background so the next view has the art.
    /// </summary>
    private async Task<string?> HashAsync(string? url, CancellationToken ct)
    {
        if (!settings.Current(GameArtSettings.RemoteFetchEnabled) || images.Local(url) is not { } link)
            return null;
        var hash = link[ImageStore.PathPrefix.Length..];
        if (_stored.ContainsKey(hash))
            return hash;
        if (await images.IsStoredAsync(hash, ct))
        {
            _stored[hash] = true;
            return hash;
        }

        if (_fetching.TryAdd(hash, true))
            _ = FetchAsync(hash);
        return null;
    }

    private async Task FetchAsync(string hash)
    {
        try
        {
            if (await images.GetAsync(hash, CancellationToken.None) is not null)
                _stored[hash] = true;
        }
        catch (Exception ex)
        {
            logger?.LogInformation(ex, "Fetching game art {Hash} failed", hash);
        }
        finally
        {
            _fetching.TryRemove(hash, out _);
        }
    }
}
