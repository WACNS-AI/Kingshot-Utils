using System.Globalization;
using Kingshot_Utils.Features.Access;

namespace Kingshot_Utils.Features.Notifications;

/// <summary>One switch of the "Choose your alerts" matrix.</summary>
public sealed record PrefCell(string Channel, bool On);

/// <summary>One row of the matrix: a type the reader may choose, and its switch for each channel that is on.</summary>
public sealed record PrefRow(NotificationType Type, IReadOnlyList<PrefCell> Cells, bool ShowScope);

public sealed record PrefGroup(string Group, IReadOnlyList<PrefRow> Rows);

/// <summary>What the settings tab shows: the channel columns that are on, the rows the reader may use, and their own quiet-hours and privacy choices.</summary>
public sealed record PrefsView(IReadOnlyList<string> Channels, IReadOnlyList<PrefGroup> Groups, UserNotifySettings Settings, bool AlertsOff);

/// <summary>
/// The user's per-type, per-channel choices (spec 4.2). A column shows only when its channel is switched on in admin; a row shows only when the
/// type is on in admin and the reader passes the type's feature gate. The table stays sparse: a switch left at the admin default stores nothing.
/// </summary>
public sealed class NotifyPreferences(InboxStore store, NotificationRouting routing, NotifyTypeSettings typeSettings, IAccessService access, TimeProvider time)
{
    /// <summary>The types whose rows carry the "Scope" choice (they share one setting).</summary>
    public static readonly IReadOnlySet<string> ScopedTypes = new HashSet<string>(StringComparer.Ordinal) { NotifyTypes.ScheduleStarting, NotifyTypes.EventNew };

    public static string FieldName(string typeKey, string channel) => $"pref.{typeKey}.{channel}";

    /// <summary>The cells the reader may set right now, with the admin default of each: the same set drives the page and the save.</summary>
    private async Task<(IReadOnlyList<string> Channels, List<(NotificationType Type, TypeConfig Config)> Types, bool Off)> VisibleAsync(CancellationToken ct)
    {
        var channelSettings = await routing.SettingsAsync(ct).ConfigureAwait(false);
        var channels = channelSettings.MasterEnabled ? routing.AvailableUserChannels(channelSettings).Select(c => c.Key).ToList() : [];
        var types = new List<(NotificationType, TypeConfig)>();
        foreach (var type in NotificationCatalog.All.Where(t => t.UserSelectable))
        {
            var cfg = await typeSettings.GetAsync(type.Key, ct).ConfigureAwait(false);
            if (!cfg.Enabled)
                continue;
            if (type.FeatureKey is not null && !await access.CanAsync(type.FeatureKey, ct).ConfigureAwait(false))
                continue;
            types.Add((type, cfg));
        }

        return (channels, types, channels.Count == 0);
    }

    public async Task<PrefsView> BuildAsync(long userId, CancellationToken ct)
    {
        var (channels, types, off) = await VisibleAsync(ct).ConfigureAwait(false);
        var mine = await store.PrefsAsync(userId, ct).ConfigureAwait(false);
        var settings = await store.SettingsAsync(userId, ct).ConfigureAwait(false);
        var groups = new List<PrefGroup>();
        var scopeShown = false;
        foreach (var byGroup in types.GroupBy(t => t.Type.Group))
        {
            var rows = new List<PrefRow>();
            foreach (var (type, cfg) in byGroup)
            {
                var cells = channels.Select(ch => new PrefCell(ch, mine.TryGetValue((type.Key, ch), out var own) ? own : cfg.DefaultFor(ch))).ToList();
                var showScope = !scopeShown && ScopedTypes.Contains(type.Key);
                scopeShown |= showScope;
                rows.Add(new PrefRow(type, cells, showScope));
            }

            groups.Add(new PrefGroup(byGroup.Key, rows));
        }

        return new PrefsView(channels, groups, settings, off);
    }

    /// <summary>Saves the switches the page showed, read from the posted field names, and the user's other choices.</summary>
    public async Task SaveAsync(long userId, IReadOnlySet<string> postedOn, UserNotifySettings settings, int? quietStartMin, int? quietEndMin, int defaultStartMin, int defaultEndMin, CancellationToken ct)
    {
        var (channels, types, _) = await VisibleAsync(ct).ConfigureAwait(false);
        var cells = new List<(string, string, bool, bool)>();
        foreach (var (type, cfg) in types)
            foreach (var ch in channels)
            {
                var on = postedOn.Contains(FieldName(type.Key, ch));
                cells.Add((type.Key, ch, on, on == cfg.DefaultFor(ch)));
            }

        // A choice the page did not post (no scope row was shown; quiet times left blank while switched off) keeps what is stored.
        // Everything is read first and then written in one transaction, so a failed save changes nothing.
        var stored = await store.SettingsAsync(userId, ct).ConfigureAwait(false);
        var scope = UserNotifySettings.Scopes.Contains(settings.ScheduleScope) ? settings.ScheduleScope : stored.ScheduleScope;
        await store
            .SaveAsync(
                userId,
                cells,
                settings with { ScheduleScope = scope },
                quietStartMin ?? stored.QuietStartMin ?? defaultStartMin,
                quietEndMin ?? stored.QuietEndMin ?? defaultEndMin,
                time.GetUtcNow().UtcDateTime,
                ct
            )
            .ConfigureAwait(false);
    }

    /// <summary>Reads <c>HH:mm</c> as minutes after midnight; null for anything else.</summary>
    public static int? ParseMinutes(string? text) =>
        TimeOnly.TryParseExact(text?.Trim(), ["HH:mm", "H:mm", "HH:mm:ss"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t.Hour * 60 + t.Minute : null;

    public static string FormatMinutes(int minutes) =>
        new TimeOnly(Math.Clamp(minutes, 0, 1439) / 60, Math.Clamp(minutes, 0, 1439) % 60).ToString("HH:mm", CultureInfo.InvariantCulture);
}
