using System.Text.Json;
using Kingshot_Utils.Features.Feeds;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Keys;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Tests.Infrastructure;

namespace Kingshot_Utils.Tests.Feeds;

/// <summary>What the test read works out from an answer and from two usage reads.</summary>
public sealed class FeedProbeFieldTests
{
    private static Dictionary<string, JsonElement> Extra(params string[] names) =>
        names.ToDictionary(n => n, _ => JsonDocument.Parse("1").RootElement);

    [Fact]
    public void Unknown_fields_are_listed_once_with_their_path()
    {
        var answer = new TransferIndexDto
        {
            Ok = true,
            Count = 2,
            Extra = Extra("fresh"),
            Transfers =
            [
                new() { Month = "2026-11", Extra = Extra("new_field"), Groups = [new() { Group = 1, Extra = Extra("size") }] },
                new() { Month = "2026-09", Extra = Extra("new_field"), Groups = [new() { Group = 1, Extra = Extra("size") }] },
            ],
        };

        var read = FeedProbe.Read(answer);

        Assert.Equal(["fresh", "transfers[].groups[].size", "transfers[].new_field"], read.Unknown);
        Assert.Equal(2, read.Rows);
    }

    [Fact]
    public void A_field_is_missing_only_when_no_row_has_it_and_wire_names_are_used()
    {
        var answer = new TransferGroupDto
        {
            Ok = true,
            Transfers = [new() { Uid = 1, SeenAt = null }, new() { Uid = 2, SeenAt = null, NickName = "Secret Name" }],
        };

        var read = FeedProbe.Read(answer);

        Assert.Contains("transfers[].seen_at", read.Missing);
        Assert.Contains("transfers[].avatar_url", read.Missing);
        Assert.Contains("starts_at", read.Missing);
        Assert.Contains("group", read.Missing);
        Assert.DoesNotContain("transfers[].uid", read.Missing);
        Assert.DoesNotContain("transfers[].nick_name", read.Missing);
        Assert.DoesNotContain(read.Missing, m => m.StartsWith("group.", StringComparison.Ordinal));
        Assert.DoesNotContain(read.Missing, m => m.Contains("extra", StringComparison.Ordinal));
        Assert.Equal(read.Missing.Count, read.Missing.Distinct().Count());
        Assert.Empty(read.Unknown);
        Assert.Equal(2, read.Rows);
    }

    [Fact]
    public void The_children_of_an_empty_list_are_not_listed()
    {
        var read = FeedProbe.Read(new TransferGroupDto { Transfers = [] });

        Assert.DoesNotContain(read.Missing, m => m.StartsWith("transfers", StringComparison.Ordinal));
        Assert.Equal(0, read.Rows);

        var none = FeedProbe.Read(new TransferGroupDto());
        Assert.Contains("transfers", none.Missing);
        Assert.Null(none.Rows);
    }

    private static ApiKeyUsageSummary Summary(params (string Account, int? Used)[] keys) =>
        new(
            [
                .. keys.Select(
                    (k, i) => new ApiKeyUsageRow(
                        i + 1,
                        "k",
                        k.Used is { } used ? new UsageDto { Daily = new() { Used = used, Limit = 100 } } : null,
                        k.Account
                    )
                ),
            ],
            0, 0, 0, 0, 0
        );

    [Fact]
    public void Billed_is_the_sum_over_accounts_of_what_today_gained()
    {
        // Two keys of one account count once.
        Assert.Equal(1, FeedProbe.Billed(Summary(("a", 10), ("A", 10), ("b", 5)), Summary(("a", 11), ("A", 11), ("b", 5))));
        Assert.Equal(0, FeedProbe.Billed(Summary(("a", 10)), Summary(("a", 10))));
    }

    [Fact]
    public void Billed_is_not_known_when_a_read_failed_or_the_day_rolled_over()
    {
        Assert.Null(FeedProbe.Billed(null, Summary(("a", 1))));
        Assert.Null(FeedProbe.Billed(Summary(("a", 1)), null));
        Assert.Null(FeedProbe.Billed(Summary(), Summary()));
        Assert.Null(FeedProbe.Billed(Summary(("a", null)), Summary(("a", null))));
        Assert.Null(FeedProbe.Billed(Summary(("a", 1), ("b", 1)), Summary(("a", 2), ("b", null))));
        Assert.Null(FeedProbe.Billed(Summary(("a", 1), ("b", null)), Summary(("a", 2), ("b", 3))));
        Assert.Null(FeedProbe.Billed(Summary(("a", 90), ("b", 1)), Summary(("a", 0), ("b", 99))));
    }
}

/// <summary>The calls a test read makes for the transfers feed (needs MySQL).</summary>
public sealed class FeedProbeTests : IDisposable
{
    private readonly FeedTestSite _e = new();

    public FeedProbeTests() => _e.Site.WithConfig("Jobs:Enabled", "false");

    public void Dispose() => _e.Dispose();

    private static double Unix(int days) => FeedTestSite.T0.AddDays(days).ToUnixTimeSeconds();

    private static TransferGroupRefDto Ref(int group, int first, int last) => new() { Group = group, FirstKingdom = first, LastKingdom = last };

    private static TransferMonthDto Month(string month, int endsInDays, params TransferGroupRefDto[] groups) =>
        new() { Month = month, StartsAt = Unix(endsInDays - 4), EndsAt = Unix(endsInDays), Groups = groups };

    private static TransferIndexDto Index() =>
        new()
        {
            Transfers =
            [
                Month("2027-01", 30, Ref(1, 1, 100)), // not over
                Month("2026-10", -20),                // no groups
                Month("2026-09", -50, Ref(5, 1100, 1199), Ref(6, 1200, 1300)),
                Month("2026-07", -100, Ref(9, 1, 100)),
            ],
        };

    private IFeedPanel Panel => Assert.Single(_e.Get<IEnumerable<IFeedPanel>>(), p => p.Key == "transfers");

    private Task<IReadOnlyList<FeedProbeStep>> RunAsync() => _e.Get<FeedProbe>().RunAsync(Panel, default);

    [Theory]
    [InlineData(1241, "transfergroup:2026-09:6")]
    [InlineData(50, "transfergroup:2026-09:5")]
    [InlineData(null, "transfergroup:2026-09:5")]
    public async Task The_second_call_is_the_home_kingdoms_group_of_the_newest_ended_transfer_with_groups(int? home, string call)
    {
        await _e.SetSiteAsync(s => s with { HomeKingdomId = home });
        _e.Fake.TransferIndex.Returns(Index());
        _e.Fake.TransferGroup.Returns(new TransferGroupDto { Transfers = [] });

        var steps = await RunAsync();

        Assert.Equal(["transfers", call], steps.Select(s => s.Call));
        Assert.All(steps, s => Assert.Equal(MightPulseStatus.Ok, s.Status));
        Assert.Equal(4, steps[0].Rows);
        Assert.Equal(1, _e.Fake.TransferIndex.Calls);
        Assert.Equal(1, _e.Fake.TransferGroup.Calls);
        Assert.Equal(CallPriority.Interactive, _e.Fake.TransferGroup.Priorities[0]);
        // Nothing is left in memory that a page could take for stored data.
        var client = _e.Get<ResilientMightPulseClient>();
        foreach (var step in steps)
            Assert.Equal(FetchState.Unavailable, await client.StateOfAsync(step.Call, default));
    }

    [Fact]
    public async Task There_is_no_second_call_when_the_list_failed_or_no_ended_transfer_has_groups()
    {
        _e.Fake.TransferIndex.Returns(MightPulseStatus.NotFound);
        var failed = Assert.Single(await RunAsync());
        Assert.Equal(MightPulseStatus.NotFound, failed.Status);
        Assert.Empty(failed.Facts);
        Assert.Equal(FetchState.Unavailable, await _e.Get<ResilientMightPulseClient>().StateOfAsync("transfers", default));

        _e.Fake.TransferIndex.Returns(new TransferIndexDto { Transfers = [Month("2027-01", 30, Ref(1, 1, 100)), Month("2026-10", -20)] });
        Assert.Single(await RunAsync());
        Assert.Equal(0, _e.Fake.TransferGroup.Calls);
    }

    /// <summary>Asks for one thing, then cannot say what is next.</summary>
    private sealed class BrokenPanel : IFeedPanel
    {
        public string Key => "broken";
        public string TitleKey => "x";
        public string JobName => "x";
        public IReadOnlyList<string> SourceTags => [];

        public Task<IReadOnlyList<FeedFact>> FactsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<FeedFact>>([]);

        public Task<MightPulseResource?> NextProbeAsync(IReadOnlyList<FeedProbeAnswer> done, CancellationToken ct) =>
            done.Count == 0 ? Task.FromResult<MightPulseResource?>(new TransfersResource()) : throw new InvalidOperationException("boom");

        public string? Reject(FeedProbeAnswer answer) => null;

        public IReadOnlyList<FeedFact> ProbeFacts(FeedProbeAnswer answer) => [];
    }

    [Fact]
    public async Task A_panel_that_fails_after_a_call_keeps_the_steps_already_made()
    {
        _e.Fake.TransferIndex.Returns(Index());

        var step = Assert.Single(await _e.Get<FeedProbe>().RunAsync(new BrokenPanel(), default));

        Assert.Equal("transfers", step.Call);
        Assert.Equal(1, _e.Fake.TransferIndex.Calls);
    }

    [Fact]
    public async Task A_list_of_transfers_without_its_list_is_rejected_and_the_read_stops()
    {
        _e.Fake.TransferIndex.Returns(new TransferIndexDto { Ok = true });

        var step = Assert.Single(await RunAsync());

        Assert.Equal("no_transfers_list", step.Rejected);
        Assert.False(step.Usable);
    }

    [Theory]
    [InlineData(null, "no_moves_list")]
    [InlineData(3, "no_moves_list")]
    [InlineData(0, null)]
    public async Task A_group_without_its_list_of_moves_is_rejected_unless_nobody_moved(int? count, string? rejected)
    {
        _e.Fake.TransferIndex.Returns(Index());
        _e.Fake.TransferGroup.Returns(new TransferGroupDto { Count = count });

        var step = (await RunAsync())[1];

        Assert.Equal(rejected, step.Rejected);
        Assert.Equal(MightPulseStatus.Ok, step.Status);
        Assert.Contains("transfers", step.MissingFields);
    }

    [Fact]
    public async Task A_call_that_throws_is_a_failed_step()
    {
        _e.Fake.TransferIndex.Throws = new InvalidOperationException("boom");

        var step = Assert.Single(await RunAsync());

        Assert.Equal(MightPulseStatus.Unavailable, step.Status);
        Assert.Equal("error", step.ErrorCode);
    }
}
