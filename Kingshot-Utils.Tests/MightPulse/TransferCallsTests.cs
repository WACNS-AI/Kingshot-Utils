using System.Net;
using Kingshot_Utils.Data;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Keys;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.MightPulse;

public class TransferCallsTests(SiteFactory site) : IClassFixture<SiteFactory>
{
    private static (MightPulseHttpClient client, FakeHttpHandler handler) Create(int? maxAge = null, int? wait = null)
    {
        var handler = new FakeHttpHandler();
        return (new MightPulseHttpClient(new HttpClient(handler), Options.Create(new MightPulseOptions()), "test-key", maxAge, wait), handler);
    }

    [Fact]
    public async Task The_three_calls_ask_the_documented_addresses()
    {
        var (c, h) = Create(maxAge: 1800, wait: 60);
        h.Enqueue(HttpStatusCode.OK, "{}").Enqueue(HttpStatusCode.OK, "{}").Enqueue(HttpStatusCode.OK, "{}");
        await c.GetTransfersAsync();
        await c.GetTransferGroupAsync("2026-11", 6);
        await c.GetKingdomTransfersAsync(1501, "2026-11");

        var urls = h.Requests.Select(r => r.RequestUri!.ToString()).ToList();
        Assert.EndsWith("/transfers", urls[0]);
        Assert.EndsWith("/transfers/2026-11/groups/6", urls[1]);
        Assert.EndsWith("/kingdoms/1501/transfers/2026-11", urls[2]);
        Assert.All(urls, u =>
        {
            Assert.DoesNotContain("wait", u);
            Assert.DoesNotContain("max_age", u);
        });
    }

    [Fact]
    public async Task The_answers_are_read()
    {
        var (c, h) = Create();
        h.Enqueue(HttpStatusCode.OK, TestFixtures.Read("transfers_index.json"))
            .Enqueue(HttpStatusCode.OK, TestFixtures.Read("transfers_group.json"))
            .Enqueue(HttpStatusCode.OK, TestFixtures.Read("transfers_kingdom.json"));

        var index = (await c.GetTransfersAsync()).Value!;
        var month = index.Transfers!.Single();
        Assert.Equal(("2026-11", 1794355200.0, false), (month.Month, month.StartsAt, month.Live));
        Assert.Equal(1427, month.Groups!.Single().FirstKingdom);

        var group = (await c.GetTransferGroupAsync("2026-11", 6)).Value!;
        Assert.Equal(6, group.Group!.Group);
        Assert.Equal(1798603217.2, group.UpdatedAt);
        Assert.Equal((1, 512000000L), (group.Count, group.Power));
        var move = group.Transfers!.Single();
        Assert.Equal((1605, 1601), (move.FromKingdom, move.ToKingdom));
        Assert.Equal((85116989L, 123456789L, "Example", "PHX", 512000000L, 30),
            (move.Uid, move.GovernorId, move.NickName, move.AllianceAbbr, move.Power, move.TownCenterLevel));

        var kingdom = (await c.GetKingdomTransfersAsync(1501, "2026-11")).Value!;
        Assert.Equal(1501, kingdom.Kid);
        Assert.Equal((30, 36, -6, 3148328851L, 4334479122L),
            (kingdom.Totals!.In, kingdom.Totals.Out, kingdom.Totals.Net, kingdom.Totals.PowerIn, kingdom.Totals.PowerOut));
        Assert.Equal(1794401217.0, kingdom.In!.Single().SeenAt);
        Assert.Empty(kingdom.Out!);
    }

    [Fact]
    public async Task A_number_sent_as_text_and_an_unknown_field_do_not_break_the_answer()
    {
        var (c, h) = Create();
        h.Enqueue(HttpStatusCode.OK, """{"ok":true,"transfers":[{"power":"512000000","new_field":1}]}""");
        var r = await c.GetTransferGroupAsync("2026-11", 6);

        var row = r.Value!.Transfers!.Single();
        Assert.Equal(512000000L, row.Power);
        Assert.Null(row.GovernorId);
        Assert.Equal(1, row.Extra!["new_field"].GetInt32());
    }

    [Fact]
    public async Task A_month_without_that_group_is_not_found()
    {
        var (c, h) = Create();
        h.Enqueue(HttpStatusCode.NotFound, """{"ok":false,"error":"group_not_found"}""");
        var r = await c.GetTransferGroupAsync("2026-11", 99);
        Assert.Equal((MightPulseStatus.NotFound, "group_not_found"), (r.Status, r.ErrorCode));
    }

    [Fact]
    public void Resource_keys_round_trip()
    {
        foreach (var (resource, key) in new (MightPulseResource, string)[]
        {
            (new TransfersResource(), "transfers"),
            (new TransferGroupResource("2026-11", 6), "transfergroup:2026-11:6"),
            (new KingdomTransfersResource(1501, "2026-11"), "kingdomtransfers:1501:2026-11"),
        })
        {
            Assert.Equal(key, resource.Key);
            Assert.True(resource.Transient);
            Assert.True(MightPulseResource.TryParse(key, out var parsed));
            Assert.Equal(resource, parsed);
        }
    }

    [Theory]
    [InlineData("transfers:1")]
    [InlineData("transfergroup:2026-13:6")]
    [InlineData("transfergroup:2026-00:6")]
    [InlineData("transfergroup:2026-1:6")]
    [InlineData("transfergroup:2026-11:0")]
    [InlineData("transfergroup:2026-11:06")]
    [InlineData("transfergroup:2026-11:10000")]
    [InlineData("kingdomtransfers:1501:latest")]
    [InlineData("kingdomtransfers:0:2026-11")]
    public void Keys_outside_the_rules_do_not_parse(string key) => Assert.False(MightPulseResource.TryParse(key, out _));

    [Fact]
    public async Task An_answer_is_neither_cached_nor_stored()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 11, 12, 10, 0, 0, TimeSpan.Zero));
        var inner = new FakeMightPulseClient();
        inner.TransferGroup.Returns(new TransferGroupDto { Transfers = [] });
        var db = site.Services.GetRequiredService<IMySqlDb>();
        var pool = new ApiKeyPool(new FakeApiKeyStore().Add(1), time);
        await pool.ReloadAsync();
        var cache = new MightPulseCache(time);
        var client = new ResilientMightPulseClient(
            new FakeMightPulseClientFactory(inner), pool, cache, new StoredResourceStore(db),
            site.Services.GetRequiredService<ISiteSettingsService>(), time);

        var resource = new TransferGroupResource("2026-11", 6);
        for (var i = 0; i < 2; i++)
        {
            var r = await client.RefreshAsync(resource, CallPriority.Background, null, default);
            Assert.Equal(MightPulseStatus.Ok, r.Status);
            Assert.IsType<TransferGroupDto>(r.Value);
        }

        for (var i = 0; i < 2; i++)
            Assert.True((await client.GetTransferGroupAsync("2026-11", 6)).IsOk);

        Assert.Equal(4, inner.TransferGroupRequests.Count); // nothing kept, so each read is a call
        Assert.All(inner.TransferGroupRequests, r => Assert.Equal(("2026-11", 6), r));
        Assert.Equal(0, cache.Count);
        Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM stored_resources WHERE resource_key LIKE 'transfergroup%'"));
    }

    [Fact]
    public async Task The_other_two_reads_go_through_the_shared_path_too()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 11, 12, 10, 0, 0, TimeSpan.Zero));
        var inner = new FakeMightPulseClient();
        inner.TransferIndex.Returns(new TransferIndexDto());
        inner.KingdomTransfers.Returns(new KingdomTransfersDto());
        var pool = new ApiKeyPool(new FakeApiKeyStore().Add(1), time);
        await pool.ReloadAsync();
        var client = new ResilientMightPulseClient(
            new FakeMightPulseClientFactory(inner), pool, new MightPulseCache(time),
            new StoredResourceStore(site.Services.GetRequiredService<IMySqlDb>()),
            site.Services.GetRequiredService<ISiteSettingsService>(), time);

        Assert.True((await client.GetTransfersAsync(CallPriority.Background)).IsOk);
        Assert.True((await client.GetKingdomTransfersAsync(1501, "2026-11")).IsOk);
        Assert.True((await client.FetchMissAsync(new TransfersResource(), default)).IsOk);
        Assert.True((await client.FetchMissAsync(new KingdomTransfersResource(1501, "2026-11"), default)).IsOk);
        Assert.Equal([(1501, "2026-11"), (1501, "2026-11")], inner.KingdomTransfersRequests);
        Assert.Equal(2, inner.TransferIndex.Calls);
    }

    [Fact]
    public void Compressed_answers_are_asked_for()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMightPulse(new ConfigurationBuilder().Build());
        using var provider = services.BuildServiceProvider();

        var handler = provider.GetRequiredService<IHttpMessageHandlerFactory>().CreateHandler(MightPulseClientFactory.HttpClientName);
        while (handler is DelegatingHandler { InnerHandler: { } next })
            handler = next;

        Assert.Equal(DecompressionMethods.All, Assert.IsType<SocketsHttpHandler>(handler).AutomaticDecompression);
    }
}
