using Kingshot_Utils.Features.GiftCodes;
using Kingshot_Utils.Features.GiftCodes.Redeem;
using Kingshot_Utils.Paging;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Tests.GiftCodes;

public class GiftCodePagingTests
{
    /// <summary>Adds CODE{from}..CODE{to}, one minute apart, so the newest-first order is deterministic.</summary>
    private static async Task AddRange(GiftCodeEnv env, int from, int to)
    {
        for (var i = from; i <= to; i++)
        {
            env.Clock.Advance(TimeSpan.FromMinutes(1));
            await env.Codes.AddByOwnerAsync($"CODE{i:000}", null);
        }
    }

    [Fact]
    public async Task Active_page_is_bounded_and_counted()
    {
        using var env = new GiftCodeEnv();
        await AddRange(env, 1, 30);

        var p = await env.Codes.ActivePagedAsync(PageRequest.From(2, 10));

        Assert.Equal(10, p.Items.Count);
        Assert.Equal(30, p.Total);
        Assert.Equal(3, p.Pages);
        Assert.Equal("CODE020", p.Items[0].Code); // newest first: page 1 is 030..021
    }

    [Fact]
    public async Task Page_past_the_end_returns_the_last_page()
    {
        using var env = new GiftCodeEnv();
        await AddRange(env, 1, 12);

        var p = await env.Codes.ActivePagedAsync(PageRequest.From(9, 10));

        Assert.Equal(2, p.Page);
        Assert.Equal(2, p.Items.Count);
        Assert.Equal(12, p.Total);
    }

    [Fact]
    public async Task Summary_reports_total_and_soonest_expiry()
    {
        using var env = new GiftCodeEnv();
        await env.Codes.AddByOwnerAsync("LATE001", new DateTime(2026, 12, 31, 0, 0, 0, DateTimeKind.Utc));
        await env.Codes.AddByOwnerAsync("SOON001", new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc));
        await env.Codes.AddByOwnerAsync("NONE001", null);

        var s = await env.Codes.ActiveSummaryAsync();

        Assert.Equal(3, s.Total);
        Assert.Equal(new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc), s.SoonestExpiryUtc);
    }

    [Fact]
    public async Task Past_page_holds_only_ended_and_expired_newest_first()
    {
        using var env = new GiftCodeEnv();
        await AddRange(env, 1, 3);
        var ended = await env.Codes.FindAsync("CODE001");
        await env.Codes.EndAsync(ended!.Id);
        await env.Codes.AddByOwnerAsync("OLD001", GiftCodeEnv.T0.UtcDateTime.AddHours(1));
        env.Clock.Advance(TimeSpan.FromHours(2));
        Assert.Equal(1, await env.Codes.ExpireDueAsync());
        // A rejected code is neither active nor past in this list.
        await env.Codes.RecordFoundAsync("REJ001", null, "source", null, publish: false);
        Assert.True(await env.Codes.RejectAsync((await env.Codes.FindAsync("REJ001"))!.Id));

        var p = await env.Codes.PastPagedAsync(PageRequest.From(1, 10));

        Assert.Equal(2, p.Total);
        Assert.Equal(["OLD001", "CODE001"], p.Items.Select(c => c.Code));
        Assert.DoesNotContain(p.Items, c => c.Code is "CODE002" or "CODE003" or "REJ001");
    }

    [Fact]
    public async Task Results_for_codes_only_reads_the_given_ids()
    {
        using var env = new RedeemEnv();
        env.KnowPlayer("123456789");
        Assert.Equal(RegisterResult.Registered, (await env.Players.RegisterSelfAsync("123456789")).Result);
        await env.Codes.AddByOwnerAsync("AAAA0001", null);
        await env.Codes.AddByOwnerAsync("BBBB0002", null);
        await env.Codes.AddByOwnerAsync("CCCC0003", null);
        var ids = (await env.Codes.ActiveAsync()).Select(c => c.Id).ToList();
        foreach (var id in ids)
            await env.Db.ExecuteAsync("UPDATE gift_code_redemptions SET status = 'success' WHERE code_id = @id AND governor_id = @gid", new { id, gid = "123456789" });

        var one = await env.Queue.ResultsForAsync("123456789", [ids[0]]);
        var none = await env.Queue.ResultsForAsync("123456789", []);

        Assert.Equal([ids[0]], one.Select(r => r.CodeId));
        Assert.Empty(none);
    }

    [Fact]
    public async Task Claim_progress_counts_claimed_and_total_active_codes()
    {
        using var env = new RedeemEnv();
        env.KnowPlayer("123456789");
        Assert.Equal(RegisterResult.Registered, (await env.Players.RegisterSelfAsync("123456789")).Result);
        await env.Codes.AddByOwnerAsync("AAAA0001", null);
        await env.Codes.AddByOwnerAsync("BBBB0002", null);
        var ids = (await env.Codes.ActiveAsync()).Select(c => c.Id).ToList();
        await env.Db.ExecuteAsync("UPDATE gift_code_redemptions SET status = 'success' WHERE code_id = @id AND governor_id = @gid", new { id = ids[0], gid = "123456789" });
        await env.Db.ExecuteAsync("UPDATE gift_code_redemptions SET status = 'failed' WHERE code_id = @id AND governor_id = @gid", new { id = ids[1], gid = "123456789" });

        var (claimed, total) = await env.Queue.ClaimProgressAsync("123456789");

        Assert.Equal((1, 2), (claimed, total));
    }

    [Fact]
    public async Task Settings_roundtrip_GiftCodesShowPast()
    {
        using var env = new GiftCodeEnv();
        var settings = env.Get<ISiteSettingsService>();
        Assert.True((await settings.GetAsync()).GiftCodesShowPast);

        await env.Configure(s => s with { GiftCodesShowPast = false });

        Assert.False((await settings.GetAsync()).GiftCodesShowPast);
    }
}
