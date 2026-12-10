using System.Collections.Concurrent;
using Kingshot_Utils.Data;
using Kingshot_Utils.Features.Notifications;
using Kingshot_Utils.Jobs;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.Notifications;

/// <summary>A user channel that records what it is asked to send and answers from a script (Sent when the script is empty).</summary>
internal class FakeChannel(string key, ChannelKind kind = ChannelKind.User) : INotificationChannel
{
    public string Key { get; } = key;
    public ChannelKind Kind { get; } = kind;
    public ChannelLimits Limits { get; set; } = new(60, 140);
    public ConcurrentQueue<SendResult> Script { get; } = new();
    public ConcurrentQueue<(RenderedMessage Message, ChannelRecipient To)> Sent { get; } = new();

    /// <summary>A real-time pause before each send answers, so two delivery runs overlap (the claim tests).</summary>
    public TimeSpan SendDelay { get; set; }

    public bool IsAvailable(NotifyChannelSettings s) => s.IsOn(Key);

    public async Task<SendResult> SendAsync(RenderedMessage m, ChannelRecipient r, CancellationToken ct)
    {
        Sent.Enqueue((m, r));
        if (SendDelay > TimeSpan.Zero)
            await Task.Delay(SendDelay, ct).ConfigureAwait(false);
        return Script.TryDequeue(out var next) ? next : SendResult.Sent;
    }
}

/// <summary>A push-like channel: only users listed in <see cref="Devices"/> get rows.</summary>
internal sealed class FakePush() : FakeChannel(ChannelKeys.Push), IDeviceAwareChannel
{
    public HashSet<long> Devices { get; } = [];

    public Task<IReadOnlySet<long>> UsersWithDeviceAsync(IReadOnlyCollection<long> userIds, CancellationToken ct) =>
        Task.FromResult<IReadOnlySet<long>>(userIds.Where(Devices.Contains).ToHashSet());
}

/// <summary>Always the job leader: lets a test run one job pass by hand while every background loop stays idle (Jobs:Enabled=false).</summary>
internal sealed class AlwaysLeader : IJobLeadership
{
    public Task<bool> IsLeaderAsync(CancellationToken ct) => Task.FromResult(true);
}

/// <summary>One site with a fake clock and a fake push channel, plus helpers to seed users and read the notifier's tables.</summary>
internal sealed class NotifyKit : IDisposable
{
    public static readonly DateTimeOffset Start = new(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);

    public FakeTimeProvider Clock { get; } = new(Start);
    public FakePush Push { get; } = new();
    public SiteFactory Factory { get; }

    /// <remarks>
    /// The background jobs stay off (<c>Jobs:Enabled=false</c>): their loops wait on the fake clock, so a test that moves the clock would
    /// otherwise wake the delivery loop and race its own pass. A test that runs one job pass uses <see cref="Job{T}"/>.
    /// </remarks>
    public NotifyKit(Action<IServiceCollection>? more = null)
    {
        Factory = new SiteFactory().WithConfig("Jobs:Enabled", "false").ConfigureTestServices(s =>
        {
            s.AddSingleton<TimeProvider>(Clock);
            // The real push channel (registered by factory) gives way to the fake: both use the key "push".
            foreach (var real in s.Where(d => d.ServiceType == typeof(INotificationChannel) && d.ImplementationFactory is not null).ToList())
                s.Remove(real);
            s.AddSingleton<INotificationChannel>(Push);
            more?.Invoke(s);
        });
    }

    public void Dispose() => Factory.Dispose();

    public T Get<T>()
        where T : notnull => Factory.Services.GetRequiredService<T>();

    /// <summary>A fresh instance of a job that leads, for running one pass by hand (the hosted copy stays idle).</summary>
    public T Job<T>()
        where T : notnull => ActivatorUtilities.CreateInstance<T>(Factory.Services, new AlwaysLeader());

    public IMySqlDb Db => Get<IMySqlDb>();
    public INotifier Notifier => Get<INotifier>();
    public NotificationFanout Fanout => Get<NotificationFanout>();
    public NotificationDelivery Delivery => Get<NotificationDelivery>();
    public ISettings Settings => Get<ISettings>();

    public async Task SetAsync(string key, string json) => Assert.True((await Settings.SetAsync(key, json, "test")).Ok, key);

    public Task PushOnAsync() => SetAsync("notify.channel.push.enabled", "true");

    public async Task<long> UserAsync(string name, DateTime? lastSeen = null, bool banned = false, string? zone = null, string? culture = null)
    {
        _ = Db;
        var id = await Db.ExecuteScalarAsync<long>(
            """
            INSERT INTO users (display_name, security_stamp, created_utc, last_seen_utc, banned_utc)
            VALUES (@name, REPEAT('a', 32), @now, @seen, @banned); SELECT LAST_INSERT_ID();
            """,
            new
            {
                name = "NT " + name,
                now = Start.UtcDateTime,
                seen = lastSeen ?? Start.UtcDateTime,
                banned = banned ? Start.UtcDateTime : (DateTime?)null,
            }
        );
        if (zone is not null || culture is not null)
            await Db.ExecuteAsync(
                "INSERT INTO user_locale (user_id, culture, time_zone_id, updated_utc) VALUES (@id, @culture, @zone, @now)",
                new
                {
                    id,
                    culture,
                    zone,
                    now = Start.UtcDateTime,
                }
            );
        return id;
    }

    public Task QuietAsync(long userId, int startMin, int endMin, bool hide = false) =>
        Db.ExecuteAsync(
            "INSERT INTO notification_user_settings (user_id, quiet_enabled, quiet_start_min, quiet_end_min, hide_details, updated_utc) VALUES (@userId, 1, @startMin, @endMin, @hide, @now)",
            new
            {
                userId,
                startMin,
                endMin,
                hide,
                now = Start.UtcDateTime,
            }
        );

    public Task PrefAsync(long userId, string type, string channel, bool on) =>
        Db.ExecuteAsync(
            "INSERT INTO notification_pref (user_id, type_key, channel, enabled) VALUES (@userId, @type, @channel, @on)",
            new
            {
                userId,
                type,
                channel,
                on,
            }
        );

    public static NotificationIntent Intent(
        string type,
        string key,
        NotifyScope scope = NotifyScope.Users,
        string? scopeRef = null,
        string? governor = null,
        string? item = null,
        DateTime? eventUtc = null,
        DateTime? expires = null
    ) =>
        new(
            type,
            key,
            scope,
            scopeRef,
            new Dictionary<string, object?> { ["code"] = item, ["item"] = item, ["name"] = "Test", ["n"] = 5 },
            "/gift-codes",
            governor,
            eventUtc,
            expires
        );

    public async Task<IReadOnlyList<DeliveryRow>> DeliveriesAsync(string? channel = null, long? userId = null) =>
        await Db.QueryAsync<DeliveryRow>(
            """
            SELECT id, message_id, channel, user_id, status, skip_reason, attempts, last_error, deliver_after_utc, sent_utc, args
            FROM notification_delivery WHERE (@channel IS NULL OR channel = @channel) AND (@userId IS NULL OR user_id = @userId) ORDER BY id
            """,
            new { channel, userId }
        );

    public Task<int> MessageCountAsync() => Db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM notification_message");

    /// <summary>Fan out, move the clock past the longest merge window, and deliver.</summary>
    public async Task RunAllAsync(TimeSpan? advance = null)
    {
        await Fanout.RunOnceAsync(CancellationToken.None);
        Clock.Advance(advance ?? TimeSpan.FromSeconds(125));
        await Delivery.RunOnceAsync(CancellationToken.None);
    }
}

public sealed class DeliveryRow
{
    public long Id { get; set; }
    public long MessageId { get; set; }
    public string Channel { get; set; } = "";
    public long? UserId { get; set; }
    public string Status { get; set; } = "";
    public string? SkipReason { get; set; }
    public int Attempts { get; set; }
    public string? LastError { get; set; }
    public DateTime DeliverAfterUtc { get; set; }
    public DateTime? SentUtc { get; set; }
    public string? Args { get; set; }
}
