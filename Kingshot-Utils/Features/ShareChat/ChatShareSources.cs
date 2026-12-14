using System.Globalization;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.BearHunt;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Features.GiftCodes;
using Kingshot_Utils.Features.Schedule;
using Kingshot_Utils.Settings;
using Microsoft.Extensions.Localization;

namespace Kingshot_Utils.Features.ShareChat;

/// <summary>One kind of "Copy for chat" message, in the feature that owns its data.</summary>
public interface IChatShareSource
{
    string Kind { get; }

    /// <summary>The feature whose audience decides who may copy this kind. An anonymous visitor gets it only when the audience is everyone.</summary>
    string FeatureKey { get; }

    /// <summary>The message for a key, or null when there is nothing to copy (unknown, ended or malformed key).</summary>
    Task<ChatDoc?> BuildAsync(string key, ChatContext context, CancellationToken ct);
}

/// <summary>The feature key of "Copy for chat" itself; every kind also needs its source's own feature.</summary>
public static class ChatShareFeatures
{
    public const string Share = "share.chat";
}

/// <summary>A code the reader can still use: active, and not past its expiry. The background expiry check may lag behind the clock.</summary>
public static class ChatCodes
{
    public static bool IsLive(GiftCode code, DateTime nowUtc) =>
        code.Status == GiftCodeStatus.Active && (code.ExpiresUtc is not { } expires || expires > nowUtc);
}

/// <summary>The public list of active codes.</summary>
public sealed class GiftCodesChatSource(GiftCodeStore codes, IStringLocalizer<SharedResource> l) : IChatShareSource
{
    public string Kind => "giftcodes";

    public string FeatureKey => GiftCodeFeatures.List;

    public async Task<ChatDoc?> BuildAsync(string key, ChatContext context, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var active = (await codes.ActiveAsync(ct)).Where(code => ChatCodes.IsLive(code, now)).ToList();
        var block =
            active.Count == 0
                ? new ChatBlock(ChatBlockKind.Text, null, [l["ChatShare.NoCodes"].Value])
                : new ChatBlock(ChatBlockKind.Code, null, active.Select(c => c.Code).ToList());
        return new ChatDoc(l["ChatShare.Doc.GiftCodes"].Value, [block], PageUrl(context, "gift-codes"));
    }

    private static string PageUrl(ChatContext context, string path) => $"{context.BaseUrl.TrimEnd('/')}/{path}";
}

/// <summary>One active code, with its expiry when it has one.</summary>
public sealed class GiftCodeChatSource(GiftCodeStore codes, IStringLocalizer<SharedResource> l) : IChatShareSource
{
    public string Kind => "giftcode";

    public string FeatureKey => GiftCodeFeatures.List;

    public async Task<ChatDoc?> BuildAsync(string key, ChatContext context, CancellationToken ct)
    {
        var code = await codes.FindAsync(key, ct);
        if (code is null || !ChatCodes.IsLive(code, DateTime.UtcNow))
            return null;

        var blocks = new List<ChatBlock> { new(ChatBlockKind.Code, null, [code.Code]) };
        if (code.ExpiresUtc is { } expires)
            blocks.Add(new ChatBlock(ChatBlockKind.TimeLine, l["ChatShare.Expires"].Value, []) { AtUtc = expires });
        return new ChatDoc(l["ChatShare.Doc.GiftCode"].Value, blocks, $"{context.BaseUrl.TrimEnd('/')}/gift-codes");
    }
}

/// <summary>One line of the merged schedule, by its stable key.</summary>
public sealed class ScheduleItemChatSource(IScheduleService schedule, BrowseOtherGate browse, IStringLocalizer<SharedResource> l) : IChatShareSource
{
    public string Kind => "schedule-item";

    /// <summary>The schedule is shown on the events calendar, so the calendar's audience decides who may copy it.</summary>
    public string FeatureKey => EventFeatures.Calendar;

    public async Task<ChatDoc?> BuildAsync(string key, ChatContext context, CancellationToken ct)
    {
        var item = await schedule.FindAsync(key, ct);
        if (item is null)
            return null;

        // Another kingdom's item is as private as its schedule page: the same kingdom.browse-other rule decides (null is a 404).
        if (item.Kid is { } kid && await browse.BlockedAsync(kid, ct) is not null)
            return null;

        var blocks = new List<ChatBlock> { new(ChatBlockKind.TimeLine, null, []) { AtUtc = item.StartsUtc } };
        return new ChatDoc(item.Title, blocks, context.BaseUrl.TrimEnd('/') + "/");
    }
}

/// <summary>Every schedule item of one UTC day (key <c>yyyy-MM-dd</c>), one time line each.</summary>
public sealed class ScheduleDayChatSource(IScheduleService schedule, ISettings settings, TimeProvider time, IStringLocalizer<SharedResource> l) : IChatShareSource
{
    public string Kind => "schedule-day";

    /// <summary>True when <paramref name="day"/> is within <paramref name="windowDaysMax"/> days of <paramref name="today"/>, either way. Written as day numbers so no date can overflow.</summary>
    public static bool InWindow(DateOnly day, DateOnly today, int windowDaysMax) =>
        Math.Abs((long)day.DayNumber - today.DayNumber) <= windowDaysMax;

    /// <summary>The schedule is shown on the events calendar, so the calendar's audience decides who may copy it.</summary>
    public string FeatureKey => EventFeatures.Calendar;

    public async Task<ChatDoc?> BuildAsync(string key, ChatContext context, CancellationToken ct)
    {
        if (!DateOnly.TryParseExact(key, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
            return null;

        // Only days the schedule can show: a day outside schedule.window_days_max of today runs no query (and 9999-12-31 has no next day).
        var windowDays = await settings.GetAsync(ScheduleSettings.WindowDaysMax, ct);
        if (!InWindow(day, DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime), windowDays))
            return null;

        var from = day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var result = await schedule.GetAsync(new ScheduleQuery(from, from.AddDays(1)), ct);
        var blocks = result.Items.Select(item => new ChatBlock(ChatBlockKind.TimeLine, item.Title, []) { AtUtc = item.StartsUtc }).ToList();
        if (blocks.Count == 0)
            blocks.Add(new ChatBlock(ChatBlockKind.Text, null, [l["ChatShare.NoItems"].Value]));

        var title = l["ChatShare.Doc.ScheduleDay", day.ToString("ddd d MMM", CultureInfo.InvariantCulture)].Value;
        return new ChatDoc(title, blocks, context.BaseUrl.TrimEnd('/') + "/");
    }
}

/// <summary>The numbers of one bear hunt: the latest one (key <c>latest</c>) or one by its id.</summary>
public sealed class BearResultsChatSource(BearHuntService bear, IStringLocalizer<SharedResource> l) : IChatShareSource
{
    public string Kind => "bear-results";

    public string FeatureKey => BearHuntFeatures.View;

    public async Task<ChatDoc?> BuildAsync(string key, ChatContext context, CancellationToken ct)
    {
        var summary = await SummaryAsync(key, ct);
        if (summary is null)
            return null;

        var lines = new List<string>
        {
            l["ChatShare.Bear.Joined", summary.Joined, summary.Expected].Value,
            l["ChatShare.Bear.Marked", summary.Marked].Value,
        };
        if (summary.TotalDamage is { } damage)
            lines.Add(l["ChatShare.Bear.Damage", damage.ToString("N0", CultureInfo.InvariantCulture)].Value);

        var blocks = new List<ChatBlock>
        {
            new(ChatBlockKind.TimeLine, l["ChatShare.Bear.Hunt"].Value, []) { AtUtc = summary.Hunt.HuntUtc },
            new(ChatBlockKind.List, null, lines),
        };
        return new ChatDoc(l["ChatShare.Doc.BearResults"].Value, blocks, $"{context.BaseUrl.TrimEnd('/')}/bear-hunt");
    }

    private async Task<HuntSummary?> SummaryAsync(string key, CancellationToken ct)
    {
        if (string.Equals(key, "latest", StringComparison.Ordinal))
        {
            var (report, _) = await bear.ReportAsync(ct);
            return report.Hunts.OrderByDescending(h => h.Hunt.HuntUtc).FirstOrDefault();
        }

        if (!long.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out var id))
            return null;
        var found = await bear.HuntAsync(id, ct);
        return found?.Summary;
    }
}
