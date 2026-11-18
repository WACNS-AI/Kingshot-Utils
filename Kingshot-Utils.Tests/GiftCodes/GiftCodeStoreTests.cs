using Kingshot_Utils.GiftCodes;

namespace Kingshot_Utils.Tests.GiftCodes;

public class GiftCodeStoreTests
{
    [Fact]
    public async Task Owner_add_publishes_and_raises_event()
    {
        using var env = new GiftCodeEnv();
        var expires = GiftCodeEnv.T0.UtcDateTime.AddDays(3);

        Assert.Equal(AddResult.Added, await env.Codes.AddByOwnerAsync("  VIP777 ", expires));

        var code = Assert.Single(await env.Codes.ActiveAsync());
        Assert.Equal("VIP777", code.Code);
        Assert.Equal("owner", code.Origin);
        Assert.Equal(expires, code.ExpiresUtc);
        var e = Assert.Single(env.Published);
        Assert.Equal(("VIP777", code.Id), (e.Code, e.CodeId));
    }

    [Fact]
    public async Task Duplicate_owner_add_is_reported()
    {
        using var env = new GiftCodeEnv();
        await env.Codes.AddByOwnerAsync("VIP777", null);

        Assert.Equal(AddResult.Duplicate, await env.Codes.AddByOwnerAsync("vip777", null));
        Assert.Equal(AddResult.Invalid, await env.Codes.AddByOwnerAsync("no spaces!", null));
        Assert.Equal(AddResult.Invalid, await env.Codes.AddByOwnerAsync("PAST01", GiftCodeEnv.T0.UtcDateTime.AddDays(-1)));
        Assert.Single(env.Published);
    }

    [Fact]
    public async Task Source_find_from_untrusted_goes_to_review()
    {
        using var env = new GiftCodeEnv();

        Assert.Equal(SourceSighting.New, await env.Codes.RecordFoundAsync("KS1025", null, "Beebom", null, publish: false));

        Assert.Empty(await env.Codes.ActiveAsync());
        var pending = Assert.Single(await env.Codes.PendingAsync());
        Assert.Equal("Beebom", pending.FoundBy);
        Assert.Empty(env.Published);
    }

    [Fact]
    public async Task Approve_publishes_once()
    {
        using var env = new GiftCodeEnv();
        await env.Codes.RecordFoundAsync("KS1025", null, "Beebom", null, publish: false);
        var id = (await env.Codes.PendingAsync())[0].Id;

        Assert.True(await env.Codes.ApproveAsync(id));
        Assert.False(await env.Codes.ApproveAsync(id));

        Assert.Single(await env.Codes.ActiveAsync());
        Assert.Single(env.Published);
    }

    [Fact]
    public async Task Approve_all_publishes_eligible_codes_once_and_expires_old_ones()
    {
        using var env = new GiftCodeEnv();
        await env.Codes.RecordFoundAsync("VALID01", null, "source", null, publish: false);
        await env.Codes.RecordFoundAsync("VALID02", null, "source", null, publish: false);
        await env.Codes.RecordFoundAsync("OLD001", GiftCodeEnv.T0.UtcDateTime.AddMinutes(1), "source", null, publish: false);
        env.Clock.Advance(TimeSpan.FromMinutes(2));

        Assert.Equal(2, await env.Codes.ApproveAllAsync());
        Assert.Equal(0, await env.Codes.ApproveAllAsync());
        Assert.Equal(["VALID01", "VALID02"], env.Published.Select(e => e.Code).Order());
        Assert.Equal(GiftCodeStatus.Expired, (await env.Codes.FindAsync("OLD001"))!.Status);
    }

    [Fact]
    public async Task Trusted_find_promotes_a_queued_code()
    {
        using var env = new GiftCodeEnv();
        await env.Codes.RecordFoundAsync("KS1025", null, "Beebom", null, publish: false);

        Assert.Equal(SourceSighting.Duplicate, await env.Codes.RecordFoundAsync("KS1025", null, "Kingshot.net", null, publish: true));

        var code = Assert.Single(await env.Codes.ActiveAsync());
        Assert.Equal("Beebom, Kingshot.net", code.FoundBy);
        Assert.Single(env.Published);
    }

    [Fact]
    public async Task Reject_and_end_hide_from_list()
    {
        using var env = new GiftCodeEnv();
        await env.Codes.RecordFoundAsync("QUEUED01", null, "Beebom", null, publish: false);
        await env.Codes.AddByOwnerAsync("LISTED01", null);

        Assert.True(await env.Codes.RejectAsync((await env.Codes.PendingAsync())[0].Id));
        Assert.True(await env.Codes.EndAsync((await env.Codes.ActiveAsync())[0].Id));

        Assert.Empty(await env.Codes.ActiveAsync());
        Assert.Empty(await env.Codes.PendingAsync());
        Assert.Equal(2, (await env.Codes.RecentInactiveAsync(10)).Count);
    }

    [Fact]
    public async Task Expired_codes_leave_the_list()
    {
        using var env = new GiftCodeEnv();
        await env.Codes.AddByOwnerAsync("SOON01", GiftCodeEnv.T0.UtcDateTime.AddHours(1));

        env.Clock.Advance(TimeSpan.FromHours(2));

        Assert.Empty(await env.Codes.ActiveAsync());
        Assert.Equal(1, await env.Codes.ExpireDueAsync());
        Assert.Equal(GiftCodeStatus.Expired, (await env.Codes.FindAsync("SOON01"))!.Status);
    }

    [Fact]
    public async Task Case_variants_are_one_code()
    {
        using var env = new GiftCodeEnv();

        Assert.Equal(SourceSighting.New, await env.Codes.RecordFoundAsync("VIP777", null, "A", null, publish: true));
        Assert.Equal(SourceSighting.Duplicate, await env.Codes.RecordFoundAsync("vip777", null, "B", null, publish: true));

        var code = Assert.Single(await env.Codes.ActiveAsync());
        Assert.Equal("VIP777", code.Code); // first spelling kept
        Assert.Single(env.Published);
    }

    [Fact]
    public async Task Owner_can_bring_back_an_ended_code()
    {
        using var env = new GiftCodeEnv();
        await env.Codes.AddByOwnerAsync("BACK01", null);
        await env.Codes.EndAsync((await env.Codes.ActiveAsync())[0].Id);

        Assert.Equal(AddResult.Added, await env.Codes.AddByOwnerAsync("BACK01", null));

        Assert.Single(await env.Codes.ActiveAsync());
        Assert.Equal(2, env.Published.Count);
    }
}
