using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Features.GiftCodes;
using Kingshot_Utils.Jobs;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Notifications;

/// <summary>
/// Every <c>notify.code_expiring.tick_minutes</c>, on the node that holds the job lock: raises <see cref="GiftCodeExpiringSoon"/> for each
/// active code that is within one of the owner's lead times (<c>notify.code_expiring.lead_hours</c>) of its end and has no reminder for that
/// lead yet. "Has no reminder" is read from the notifier's own messages, so a restart or a second node never raises one twice, and a lost event is
/// raised again at the next tick. Nothing is raised while the type is switched off. The job never pauses itself.
/// </summary>
public sealed class GiftCodeExpiryReminderJob(
    NotificationStore store,
    IDomainEventPublisher publisher,
    NotifyTypeSettings typeSettings,
    ISettings settings,
    TimeProvider time,
    ILogger<GiftCodeExpiryReminderJob> logger,
    IJobLeadership? leadership = null,
    JobStatus? jobStatus = null
) : NotifyJob(settings, time, leadership, jobStatus, logger)
{
    /// <summary>Codes raised per lead in one pass, so a backlog cannot make one tick long.</summary>
    public const int PerLeadPerPass = 100;

    private readonly TimeProvider _time = time;

    public override string Name => "notify-code-expiring";

    protected override SettingKey<bool> EnabledKey => NotifySettings.CodeExpiringJobEnabled;

    protected override TimeSpan Interval => TimeSpan.FromMinutes(Settings.Current(NotifySettings.CodeExpiringTickMinutes));

    protected override async Task<long> PassAsync(CancellationToken ct)
    {
        if (!(await typeSettings.GetAsync(NotifyTypes.GiftCodeExpiring, ct).ConfigureAwait(false)).Enabled)
            return 0;
        var now = _time.GetUtcNow().UtcDateTime;
        var leads = Windows(await Settings.GetAsync(NotifySettings.CodeExpiringLeadHours, ct).ConfigureAwait(false));
        long raised = 0;
        foreach (var (lead, fromHours) in leads)
        {
            foreach (var code in await store.CodesExpiringWithoutMessageAsync(now.AddHours(fromHours), now.AddHours(lead), lead, PerLeadPerPass, ct).ConfigureAwait(false))
            {
                if (code.ExpiresUtc is not { } expires)
                    continue;
                await publisher.PublishAsync(new GiftCodeExpiringSoon(code.CodeId, code.Code, DateTime.SpecifyKind(expires, DateTimeKind.Utc), lead, now), ct).ConfigureAwait(false);
                raised++;
            }
        }

        return raised;
    }

    /// <summary>
    /// The lead times, smallest first, each with where its window starts (the next smaller lead; the first starts at now). A code is in the
    /// window of the smallest lead that covers it, so with leads 24 and 6 a code ending in 5 hours gets one reminder, not two.
    /// </summary>
    public static IReadOnlyList<(int Lead, int FromHours)> Windows(IReadOnlyList<int> leadHours)
    {
        var sorted = leadHours.Where(h => h > 0).Distinct().OrderBy(h => h).ToList();
        var result = new List<(int, int)>();
        var previous = 0;
        foreach (var lead in sorted)
        {
            result.Add((lead, previous));
            previous = lead;
        }

        return result;
    }
}
