using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Notifications;

/// <summary>Which channels exist and are on, and which of them a user has on for a type.</summary>
public sealed class NotificationRouting(IEnumerable<INotificationChannel> channels, ISettings settings, NotificationStore store)
{
    private readonly IReadOnlyList<INotificationChannel> _channels = channels.ToList();

    public IReadOnlyList<INotificationChannel> Channels => _channels;

    public INotificationChannel? Find(string key) => _channels.FirstOrDefault(c => string.Equals(c.Key, key, StringComparison.Ordinal));

    /// <summary>The owner's switches right now: the master switch and each registered channel's own.</summary>
    public async Task<NotifyChannelSettings> SettingsAsync(CancellationToken ct)
    {
        var map = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var c in _channels)
        {
            var key = NotifySettings.ChannelSwitch(c.Key);
            map[c.Key] = SettingsCatalog.TryFind(key) is null || await settings.GetAsync(new SettingKey<bool>(key), ct).ConfigureAwait(false);
        }

        return new NotifyChannelSettings(await settings.GetAsync(NotifySettings.Enabled, ct).ConfigureAwait(false), map);
    }

    /// <summary>The user channels that are on and ready (in-app, push), in registration order.</summary>
    public IReadOnlyList<INotificationChannel> AvailableUserChannels(NotifyChannelSettings s) =>
        _channels.Where(c => c.Kind == ChannelKind.User && c.IsAvailable(s)).ToList();

    /// <summary>
    /// For each user, the channels they have on for the type: their own row where they set one (types that are not user-selectable
    /// ignore it), else the type's admin default.
    /// </summary>
    public async Task<IReadOnlyDictionary<long, List<INotificationChannel>>> ChannelsForAsync(
        NotificationType type,
        TypeConfig cfg,
        IReadOnlyList<INotificationChannel> available,
        IReadOnlyCollection<long> userIds,
        CancellationToken ct
    )
    {
        var prefs = type.UserSelectable ? await store.PrefsAsync(type.Key, userIds, ct).ConfigureAwait(false) : new Dictionary<(long, string), bool>();
        var result = new Dictionary<long, List<INotificationChannel>>();
        foreach (var id in userIds)
        {
            var on = new List<INotificationChannel>();
            foreach (var c in available)
            {
                var enabled = prefs.TryGetValue((id, c.Key), out var mine) ? mine : cfg.DefaultFor(c.Key);
                if (enabled)
                    on.Add(c);
            }

            result[id] = on;
        }

        return result;
    }
}
