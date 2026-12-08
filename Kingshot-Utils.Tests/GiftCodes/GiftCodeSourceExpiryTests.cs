using Kingshot_Utils.Features.GiftCodes;

namespace Kingshot_Utils.Tests.GiftCodes;

/// <summary>
/// A source that reports an expiry for a code the site already knows updates it: a specific date replaces none or a
/// different one, a source's "no expiry" never clears a known date, an expiry the owner typed is never overridden, and
/// only a source allowed to publish may change a listed code (an untrusted one may change only a queued code).
/// </summary>
public class GiftCodeSourceExpiryTests
{
    private static readonly DateTime T0 = GiftCodeEnv.T0.UtcDateTime;

    [Fact]
    public async Task A_publishing_source_fills_and_then_replaces_a_listed_codes_expiry_but_a_null_never_clears_it()
    {
        using var env = new GiftCodeEnv();
        await env.Codes.RecordFoundAsync("VIP777", null, "Kingshot.net", null, publish: true);

        // None known: the source's date fills it.
        Assert.Equal(SourceSighting.Duplicate, await env.Codes.RecordFoundAsync("VIP777", T0.AddDays(10), "API", null, publish: true));
        Assert.Equal(T0.AddDays(10), (await env.Codes.FindAsync("VIP777"))!.ExpiresUtc);

        // A different day: the newer report replaces it.
        await env.Codes.RecordFoundAsync("VIP777", T0.AddDays(20), "API", null, publish: true);
        Assert.Equal(T0.AddDays(20), (await env.Codes.FindAsync("VIP777"))!.ExpiresUtc);

        // A source without a date never clears the known one.
        await env.Codes.RecordFoundAsync("VIP777", null, "Kingshot.net", null, publish: true);
        var code = (await env.Codes.FindAsync("VIP777"))!;
        Assert.Equal((GiftCodeStatus.Active, T0.AddDays(20)), (code.Status, code.ExpiresUtc));
        Assert.Single(env.Published); // an expiry change never publishes the code again
    }

    [Fact]
    public async Task Two_sources_giving_the_same_day_settle_on_the_earlier_time_instead_of_flip_flopping()
    {
        using var env = new GiftCodeEnv();
        var endOfDay = new DateTime(2026, 12, 31, 23, 59, 59, DateTimeKind.Utc); // a page that only names the day
        var exact = new DateTime(2026, 12, 31, 0, 0, 0, DateTimeKind.Utc); // an API with the exact time
        await env.Codes.RecordFoundAsync("VIP777", endOfDay, "Kingshot.net", null, publish: true);

        await env.Codes.RecordFoundAsync("VIP777", exact, "API", null, publish: true);
        Assert.Equal(exact, (await env.Codes.FindAsync("VIP777"))!.ExpiresUtc);
        await env.Codes.RecordFoundAsync("VIP777", endOfDay, "Kingshot.net", null, publish: true);
        Assert.Equal(exact, (await env.Codes.FindAsync("VIP777"))!.ExpiresUtc);
    }

    [Fact]
    public async Task An_expiry_the_owner_typed_is_never_changed_by_a_source_but_an_owner_code_without_one_learns_it()
    {
        using var env = new GiftCodeEnv();
        await env.Codes.AddByOwnerAsync("OWNED01", T0.AddDays(5));
        await env.Codes.AddByOwnerAsync("OWNED02", null);

        await env.Codes.RecordFoundAsync("OWNED01", T0.AddDays(30), "API", null, publish: true);
        await env.Codes.RecordFoundAsync("OWNED01", T0.AddDays(-1), "API", null, publish: true);
        await env.Codes.RecordFoundAsync("OWNED02", T0.AddDays(30), "API", null, publish: true);
        await env.Codes.ExpireDueAsync();

        var owned = (await env.Codes.FindAsync("OWNED01"))!;
        Assert.Equal((GiftCodeStatus.Active, T0.AddDays(5)), (owned.Status, owned.ExpiresUtc));
        Assert.Equal(T0.AddDays(30), (await env.Codes.FindAsync("OWNED02"))!.ExpiresUtc);
    }

    [Fact]
    public async Task A_past_expiry_from_a_publishing_source_expires_a_listed_code_and_an_unknown_past_code_is_ignored()
    {
        using var env = new GiftCodeEnv();
        await env.Codes.RecordFoundAsync("GONE01", null, "Kingshot.net", null, publish: true);

        Assert.Equal(SourceSighting.Duplicate, await env.Codes.RecordFoundAsync("GONE01", T0.AddDays(-2), "API", null, publish: true));
        Assert.Equal(1, await env.Codes.ExpireDueAsync());
        Assert.Equal(GiftCodeStatus.Expired, (await env.Codes.FindAsync("GONE01"))!.Status);

        // Never seen and already over: nothing is stored (the same as before this source existed).
        Assert.Equal(SourceSighting.Ignored, await env.Codes.RecordFoundAsync("OLDXMAS", T0.AddDays(-30), "API", null, publish: true));
        Assert.Null(await env.Codes.FindAsync("OLDXMAS"));
    }

    [Fact]
    public async Task A_past_expiry_never_publishes_a_queued_code()
    {
        using var env = new GiftCodeEnv();
        await env.Codes.RecordFoundAsync("QUEUED01", null, "Beebom", null, publish: false);

        await env.Codes.RecordFoundAsync("QUEUED01", T0.AddDays(-1), "API", null, publish: true);
        await env.Codes.ExpireDueAsync();

        Assert.Equal(GiftCodeStatus.Expired, (await env.Codes.FindAsync("QUEUED01"))!.Status);
        Assert.Empty(env.Published);
    }

    [Fact]
    public async Task An_untrusted_source_changes_only_a_queued_codes_expiry_never_a_listed_one()
    {
        using var env = new GiftCodeEnv();
        await env.Codes.RecordFoundAsync("LISTED01", null, "Kingshot.net", null, publish: true);
        await env.Codes.RecordFoundAsync("LISTED02", T0.AddDays(10), "Kingshot.net", null, publish: true);
        await env.Codes.RecordFoundAsync("QUEUED01", T0.AddDays(10), "Beebom", null, publish: false);

        await env.Codes.RecordFoundAsync("LISTED01", T0.AddDays(-1), "API", null, publish: false);
        await env.Codes.RecordFoundAsync("LISTED02", T0.AddDays(3), "API", null, publish: false);
        await env.Codes.RecordFoundAsync("QUEUED01", T0.AddDays(3), "API", null, publish: false);
        await env.Codes.ExpireDueAsync();

        var listed1 = (await env.Codes.FindAsync("LISTED01"))!;
        Assert.Equal((GiftCodeStatus.Active, (DateTime?)null), (listed1.Status, listed1.ExpiresUtc));
        Assert.Equal(T0.AddDays(10), (await env.Codes.FindAsync("LISTED02"))!.ExpiresUtc);
        var queued = (await env.Codes.FindAsync("QUEUED01"))!;
        Assert.Equal((GiftCodeStatus.Pending, T0.AddDays(3)), (queued.Status, queued.ExpiresUtc));
        Assert.Equal("Kingshot.net, API", listed1.FoundBy); // it still learns who lists it
    }

    [Fact]
    public async Task Ended_rejected_and_expired_codes_keep_their_expiry()
    {
        using var env = new GiftCodeEnv();
        await env.Codes.RecordFoundAsync("ENDED01", T0.AddDays(10), "Kingshot.net", null, publish: true);
        await env.Codes.EndAsync((await env.Codes.FindAsync("ENDED01"))!.Id);

        await env.Codes.RecordFoundAsync("ENDED01", T0.AddDays(20), "API", null, publish: true);

        var ended = (await env.Codes.FindAsync("ENDED01"))!;
        Assert.Equal((GiftCodeStatus.Ended, T0.AddDays(10)), (ended.Status, ended.ExpiresUtc));
    }
}
