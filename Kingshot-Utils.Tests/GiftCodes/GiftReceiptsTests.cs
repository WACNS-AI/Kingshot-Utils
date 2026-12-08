using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Features.Eligibility;
using Kingshot_Utils.Features.GiftCodes;
using Kingshot_Utils.Features.GiftCodes.Redeem;
using Kingshot_Utils.Features.SitePages;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.GiftCodes;

/// <summary>"Claimed for you" (S7-i): the queue's results as receipts, the event raised once per transition, and the seen mark.</summary>
public class GiftReceiptsTests
{
    private const string Gid = "183828662";

    private sealed class Recorder : IDomainEventPublisher
    {
        public List<GiftCodeAutoClaimed> Claimed { get; } = [];

        public Task PublishAsync<T>(T e, CancellationToken ct = default)
            where T : IDomainEvent
        {
            if (e is GiftCodeAutoClaimed c)
                Claimed.Add(c);
            return Task.CompletedTask;
        }
    }

    private static GiftRedeemService QueueWith(RedeemEnv env, Recorder rec) =>
        new(
            env.Db,
            env.Get<IGiftCodeRedeemer>(),
            env.Get<IRedeemExits>(),
            env.Codes,
            env.Get<IMightPulseClient>(),
            env.Get<Kingshot_Utils.Features.Privacy.IPlayerPrivacy>(),
            env.Get<IEligibility>(),
            env.Get<ISiteSettingsService>(),
            env.Clock,
            null,
            rec
        );

    private static async Task<RedeemEnv> WithPlayerAsync()
    {
        var env = new RedeemEnv();
        env.KnowPlayer(Gid);
        Assert.Equal(RegisterResult.Registered, (await env.Players.RegisterSelfAsync(Gid)).Result);
        return env;
    }

    [Fact]
    public void Receipt_settings_are_catalog_keys_with_the_spec_defaults()
    {
        var defs = GiftCodePageSettings.Definitions.ToDictionary(d => d.Key);

        Assert.Equal(true, defs["giftcodes.receipts_enabled"].Default);
        Assert.Equal(10, defs["giftcodes.receipts_shown"].Default);
        Assert.Equal(30, defs["giftcodes.receipts_days"].Default);
        Assert.Equal(true, defs["giftcodes.receipts_include_attention"].Default);
        Assert.Equal((1, 50), (defs["giftcodes.receipts_shown"].Min, defs["giftcodes.receipts_shown"].Max));
        Assert.Equal((1, 365), (defs["giftcodes.receipts_days"].Min, defs["giftcodes.receipts_days"].Max));
    }

    [Fact]
    public void A_receipt_needs_the_player_unless_it_succeeded()
    {
        Assert.False(new GiftReceipt(1, "A", "success", DateTime.UtcNow).NeedsPlayer);
        Assert.All(["manual", "invalid_id", "rejected"], s => Assert.True(new GiftReceipt(1, "A", s, DateTime.UtcNow).NeedsPlayer));
        var vm = new GiftReceiptsVm([new("A", DateTime.UtcNow, false, true), new("B", DateTime.UtcNow, false, false)]);
        Assert.Equal(1, vm.NewCount);
    }

    [Fact]
    public async Task A_queue_success_is_a_receipt_and_raises_the_event_once()
    {
        using var env = await WithPlayerAsync();
        var code = await env.PublishAsync("VIP777");
        var rec = new Recorder();
        var queue = QueueWith(env, rec);

        var due = Assert.Single(await queue.DueAsync(10));
        Assert.Equal(GiftRedeemService.ViaQueue, due.Via);
        await queue.ProcessAsync(due);
        await queue.ProcessAsync(due); // a retry of the same row finds it settled

        var claimed = Assert.Single(rec.Claimed);
        Assert.Equal((Gid, code, "VIP777", "success"), (claimed.GovernorId, claimed.CodeId, claimed.Code, claimed.Outcome));
        var receipt = Assert.Single(await queue.ReceiptsAsync(Gid, env.Clock.GetUtcNow().UtcDateTime.AddDays(-30), 10, true));
        Assert.Equal(("VIP777", "success"), (receipt.Code, receipt.Status));
        Assert.NotNull(await env.Db.ExecuteScalarAsync<DateTime?>("SELECT redeemed_utc FROM gift_code_redemptions WHERE code_id = @code", new { code }));
    }

    [Fact]
    public async Task A_button_press_is_not_a_receipt_and_raises_no_event()
    {
        using var env = await WithPlayerAsync();
        var code = await env.PublishAsync("VIP777");
        var rec = new Recorder();
        var queue = QueueWith(env, rec);

        var (result, _) = await queue.RedeemNowAsync(Gid, code);

        Assert.Equal(RedeemNowResult.Done, result);
        Assert.Empty(rec.Claimed);
        Assert.Equal("run", await env.Db.ExecuteScalarAsync<string>("SELECT via FROM gift_code_redemptions WHERE code_id = @code", new { code }));
        Assert.Empty(await queue.ReceiptsAsync(Gid, env.Clock.GetUtcNow().UtcDateTime.AddDays(-30), 10, true));
    }

    [Fact]
    public async Task A_button_press_cannot_take_over_a_row_the_worker_holds()
    {
        using var env = await WithPlayerAsync();
        var code = await env.PublishAsync("VIP777");
        var rec = new Recorder();
        var queue = QueueWith(env, rec);
        var due = Assert.Single(await queue.DueAsync(10));
        await env.Db.ExecuteAsync(
            "UPDATE gift_code_redemptions SET processing_token = 'held', processing_until_utc = UTC_TIMESTAMP(6) + INTERVAL 5 MINUTE WHERE code_id = @code",
            new { code }
        );

        var (result, _) = await queue.RedeemNowAsync(Gid, code);

        Assert.Equal(RedeemNowResult.Postponed, result);
        Assert.Equal("queue", await env.Db.ExecuteScalarAsync<string>("SELECT via FROM gift_code_redemptions WHERE code_id = @code", new { code }));
        // The worker's own transition still counts as the queue's: receipt and event agree.
        await env.Db.ExecuteAsync("UPDATE gift_code_redemptions SET processing_token = NULL, processing_until_utc = NULL WHERE code_id = @code", new { code });
        await queue.ProcessAsync(due);
        Assert.Single(rec.Claimed);
        Assert.Single(await queue.ReceiptsAsync(Gid, env.Clock.GetUtcNow().UtcDateTime.AddDays(-30), 10, true));
    }

    [Fact]
    public async Task Results_that_need_the_player_are_receipts_only_when_the_setting_asks()
    {
        using var env = await WithPlayerAsync();
        env.Game.Default = new RedeemAnswer(RedeemOutcome.NeedsManual, "captcha");
        await env.PublishAsync("VIP777");
        var rec = new Recorder();
        var queue = QueueWith(env, rec);

        await queue.ProcessAsync(Assert.Single(await queue.DueAsync(10)));

        Assert.Equal("manual", Assert.Single(rec.Claimed).Outcome);
        var since = env.Clock.GetUtcNow().UtcDateTime.AddDays(-30);
        Assert.Empty(await queue.ReceiptsAsync(Gid, since, 10, includeAttention: false));
        var attention = Assert.Single(await queue.ReceiptsAsync(Gid, since, 10, includeAttention: true));
        Assert.True(attention.NeedsPlayer);
    }

    [Fact]
    public async Task Receipts_respect_the_look_back_and_the_limit_newest_first()
    {
        using var env = await WithPlayerAsync();
        var a = await env.PublishAsync("AAA111");
        var b = await env.PublishAsync("BBB222");
        var c = await env.PublishAsync("CCC333");
        var now = env.Clock.GetUtcNow().UtcDateTime;
        await env.Db.ExecuteAsync("UPDATE gift_code_redemptions SET status = 'success', via = 'queue', redeemed_utc = @t, updated_utc = @t WHERE code_id = @a", new { a, t = now.AddDays(-40) });
        await env.Db.ExecuteAsync("UPDATE gift_code_redemptions SET status = 'success', via = 'queue', redeemed_utc = @t, updated_utc = @t WHERE code_id = @b", new { b, t = now.AddDays(-2) });
        await env.Db.ExecuteAsync("UPDATE gift_code_redemptions SET status = 'success', via = 'queue', redeemed_utc = @t, updated_utc = @t WHERE code_id = @c", new { c, t = now.AddDays(-1) });

        var all = await env.Queue.ReceiptsAsync(Gid, now.AddDays(-30), 10, true);
        Assert.Equal(["CCC333", "BBB222"], all.Select(r => r.Code));
        Assert.Equal(["CCC333"], (await env.Queue.ReceiptsAsync(Gid, now.AddDays(-30), 1, true)).Select(r => r.Code));
        Assert.Empty(await env.Queue.ReceiptsAsync("999999999", now.AddDays(-30), 10, true)); // only the player's own rows
    }

    [Fact]
    public async Task The_seen_mark_only_moves_forward_and_the_endpoint_sets_it()
    {
        using var env = await WithPlayerAsync();
        var s = await env.PlayerAsync("183828663", "receipts-user");
        var store = env.Get<GiftReceiptSeenStore>();
        Assert.Null(await store.GetAsync(s.UserId!.Value));

        await store.MarkSeenAsync(s.UserId.Value);
        var first = await store.GetAsync(s.UserId.Value);
        Assert.NotNull(first);
        env.Clock.Advance(TimeSpan.FromMinutes(5));
        await store.MarkSeenAsync(s.UserId.Value);
        Assert.True(await store.GetAsync(s.UserId.Value) >= first);
    }

    [Fact]
    public async Task The_receipts_panel_shows_new_receipts_and_mark_seen_clears_the_badge()
    {
        using var env = new RedeemEnv();
        env.KnowPlayer(Gid);
        await env.PublishAsync("VIP777");
        var s = await env.PlayerAsync(Gid);
        Assert.Equal(RegisterResult.Registered, (await env.Players.RegisterSelfAsync(Gid)).Result);
        await env.NewJob().RunBatchAsync(CancellationToken.None);

        var page = await (await s.GetAsync("/gift-codes")).Content.ReadAsStringAsync();
        Assert.Contains("data-gift-receipts", page);
        Assert.Contains("data-receipt=\"VIP777\"", page);
        Assert.Contains("data-receipt-new", page);
        var form = RenderedForm.One(page, "/gift-codes/receipts/seen");
        var res = await form.SubmitAsync(s);
        Assert.Equal("/gift-codes#gift-receipts", res.Headers.Location!.OriginalString);

        var after = await (await s.GetAsync("/gift-codes")).Content.ReadAsStringAsync();
        Assert.Contains("data-receipt=\"VIP777\"", after);
        Assert.DoesNotContain("data-receipt-new", after);
    }

    [Fact]
    public async Task A_signed_out_visitor_sees_no_receipts_and_cannot_mark_seen()
    {
        using var env = new RedeemEnv();
        await env.PublishAsync("VIP777");
        var client = env.Site.CreateClient(new() { AllowAutoRedirect = false });

        Assert.DoesNotContain("data-gift-receipts", await client.GetStringAsync("/gift-codes"));
        Assert.NotEqual(System.Net.HttpStatusCode.OK, (await client.PostAsync("/gift-codes/receipts/seen", new FormUrlEncodedContent([]))).StatusCode);
    }
}
