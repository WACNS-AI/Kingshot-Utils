using Kingshot_Utils.Features.GiftCodes;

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

    [Fact]
    public async Task ActiveHead_counts_all_but_returns_only_limit()
    {
        using var env = new GiftCodeEnv();
        for (var i = 1; i <= 12; i++)
        {
            await env.Codes.AddByOwnerAsync($"ACT{i:D2}", null);
            env.Clock.Advance(TimeSpan.FromMinutes(1));
        }
        await env.Codes.AddByOwnerAsync("SOONGO", GiftCodeEnv.T0.UtcDateTime.AddHours(1));
        env.Clock.Advance(TimeSpan.FromHours(2)); // SOONGO is now past its expiry
        await env.Codes.RecordFoundAsync("PENDING1", null, "Beebom", null, publish: false);

        var (total, newest) = await env.Codes.ActiveHeadAsync(3);

        Assert.Equal(12, total);
        Assert.Equal(["ACT12", "ACT11", "ACT10"], newest.Select(c => c.Code));
    }

    [Fact]
    public async Task ActiveHead_limit_zero_returns_no_rows_but_the_count()
    {
        using var env = new GiftCodeEnv();
        await env.Codes.AddByOwnerAsync("ZERO01", null);
        await env.Codes.AddByOwnerAsync("ZERO02", null);

        var (total, newest) = await env.Codes.ActiveHeadAsync(0);

        Assert.Equal(2, total);
        Assert.Empty(newest);
    }

    [Fact]
    public async Task ActiveUnredeemed_skips_success_and_already_and_respects_limit()
    {
        using var env = new GiftCodeEnv();
        for (var i = 1; i <= 5; i++)
        {
            await env.Codes.AddByOwnerAsync($"UNR0{i}", null);
            env.Clock.Advance(TimeSpan.FromMinutes(1));
        }
        var idOf = async (string code) => (await env.Codes.FindAsync(code))!.Id;
        const string gid = "555001";
        await RedemptionAsync(env, await idOf("UNR01"), gid, "success");
        await RedemptionAsync(env, await idOf("UNR02"), gid, "already");
        await RedemptionAsync(env, await idOf("UNR03"), gid, "queued");
        await RedemptionAsync(env, await idOf("UNR04"), "555002", "success"); // another player's result does not count

        Assert.Equal(["UNR03", "UNR04", "UNR05"], (await env.Codes.ActiveUnredeemedAsync(gid, 10)).Select(c => c.Code));
        Assert.Equal(["UNR03", "UNR04"], (await env.Codes.ActiveUnredeemedAsync(gid, 2)).Select(c => c.Code));
    }

    [Fact]
    public async Task ActiveUnredeemed_leaves_out_codes_the_game_settled_against_the_player_so_newer_ones_are_not_starved()
    {
        using var env = new GiftCodeEnv();
        foreach (var code in new[] { "OLD1", "OLD2", "OLD3", "MAN1", "FAIL1", "QUE1", "NEW1" })
        {
            await env.Codes.AddByOwnerAsync(code, null);
            env.Clock.Advance(TimeSpan.FromMinutes(1));
        }
        var idOf = async (string code) => (await env.Codes.FindAsync(code))!.Id;
        const string gid = "555001";
        await RedemptionAsync(env, await idOf("OLD1"), gid, "rejected");
        await RedemptionAsync(env, await idOf("OLD2"), gid, "rejected");
        await RedemptionAsync(env, await idOf("OLD3"), gid, "rejected");
        await RedemptionAsync(env, await idOf("MAN1"), gid, "manual");
        await RedemptionAsync(env, await idOf("FAIL1"), gid, "failed");
        await RedemptionAsync(env, await idOf("QUE1"), gid, "queued");

        Assert.Equal(["QUE1", "NEW1"], (await env.Codes.ActiveUnredeemedAsync(gid, 2)).Select(c => c.Code));
        Assert.Equal(["QUE1"], (await env.Codes.ActiveUnredeemedAsync(gid, 1)).Select(c => c.Code));
    }

    private static Task RedemptionAsync(GiftCodeEnv env, long codeId, string governorId, string status) =>
        env.Db.ExecuteAsync(
            "INSERT INTO gift_code_redemptions (code_id, governor_id, status, attempts, next_attempt_utc, updated_utc) "
                + "VALUES (@codeId, @governorId, @status, 0, UTC_TIMESTAMP(6), UTC_TIMESTAMP(6))",
            new
            {
                codeId,
                governorId,
                status,
            }
        );
}
