using Kingshot_Utils.Data;
using Kingshot_Utils.Features.Intel.Targets;
using Kingshot_Utils.Features.Kvk.Dossier;
using Kingshot_Utils.Features.Privacy;
using Kingshot_Utils.Features.SitePages;
using Kingshot_Utils.Features.Transfers;
using Kingshot_Utils.Jobs;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Keys;
using Kingshot_Utils.Tests.Infrastructure;
using Kingshot_Utils.Tests.Insights;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.Transfers;

/// <summary>The transfers job over the test database and a fake API (needs MySQL). Each test has a site of its own.</summary>
public sealed class TransferFeedJobTests : IDisposable
{
    private const string Month = "2026-11";
    private static readonly DateTimeOffset T0 = new(2026, 11, 12, 10, 0, 0, TimeSpan.Zero);

    private sealed class Opponent(int home, int opponent) : IKvkOpponent
    {
        public Task<KvkOpponentInfo?> ForAsync(int kid, CancellationToken ct = default) =>
            Task.FromResult(kid == home ? new KvkOpponentInfo(kid, null, opponent, null, null, null, null, null) : null);
    }

    private readonly FakeMightPulseClient _api = new();
    private readonly SiteFactory _f;
    private readonly IMySqlDb _db;
    private readonly TransferStore _store;
    private readonly TestSettings _settings = new();
    private readonly FakeSiteSettings _site = new();
    private readonly FakeTimeProvider _time = new(T0);

    public TransferFeedJobTests()
    {
        _f = new SiteFactory().ConfigureTestServices(s =>
        {
            s.AddSingleton<IMightPulseClientFactory>(new FakeMightPulseClientFactory(_api));
            s.AddSingleton<IApiKeyStore>(new FakeApiKeyStore().Add(1));
            s.AddScoped<IKvkOpponent>(_ => new Opponent(1500, 1750));
        });
        _db = _f.Services.GetRequiredService<IMySqlDb>();
        _store = _f.Services.GetRequiredService<TransferStore>();
    }

    public void Dispose() => _f.Dispose();

    private T Get<T>()
        where T : notnull => _f.Services.GetRequiredService<T>();

    private TransferKingdoms Kingdoms() => new(_site, Get<IServiceScopeFactory>(), Get<TargetStore>());

    private TransferFeedJob Job() =>
        new(
            new TransferFeedReader(Get<IMightPulseRefresher>(), _store, Get<IPlayerPrivacy>(), _time),
            _store,
            Kingdoms(),
            _settings,
            _site,
            _time,
            callLog: Get<ApiCallLog>(),
            jobStatus: Get<JobStatus>()
        );

    private Task Run(TransferFeedJob job, int minutesLater = 0)
    {
        _time.Advance(TimeSpan.FromMinutes(minutesLater));
        return job.RunOnceAsync(_time.GetUtcNow(), CancellationToken.None);
    }

    private void On() => _settings.Overrides[TransferSettings.Enabled.Key] = true;

    private static double Unix(DateTimeOffset at) => at.ToUnixTimeSeconds();

    private static TransferGroupRefDto Range(int group, int first, int last) =>
        new()
        {
            Group = group,
            FirstKingdom = first,
            LastKingdom = last,
        };

    /// <summary>A live transfer with groups 6 (1427-1689) and 7 (1690-1800), among entries the job cannot use.</summary>
    private void Index() =>
        _api.TransferIndex.Returns(
            new TransferIndexDto
            {
                Transfers =
                [
                    new TransferMonthDto { Month = "November", Groups = [Range(1, 1, 200)] },
                    new TransferMonthDto
                    {
                        Month = Month,
                        Name = "November",
                        StartsAt = Unix(T0.AddDays(-1)),
                        EndsAt = Unix(T0.AddDays(3)),
                        Live = true,
                        Groups =
                        [
                            new TransferGroupRefDto { FirstKingdom = 1, LastKingdom = 2 },
                            Range(6, 1427, 1689),
                            new TransferGroupRefDto { Group = 8 },
                            Range(7, 1690, 1800),
                        ],
                    },
                ],
            }
        );

    private static TransferGroupDto Answer(params (long Uid, int From, int To)[] moves) =>
        new()
        {
            Transfers =
            [
                .. moves.Select(m => new TransferMoveDto
                {
                    Uid = m.Uid,
                    GovernorId = m.Uid + 1000,
                    FromKingdom = m.From,
                    ToKingdom = m.To,
                    Power = 5,
                }),
            ],
        };

    private void Groups()
    {
        _api.TransferGroup.Enqueue(new(MightPulseStatus.Ok, Answer((1, 1500, 1600))));
        _api.TransferGroup.Returns(Answer((2, 1700, 1750)));
    }

    private async Task<List<long>> Uids() => (await _db.QueryAsync<long>("SELECT uid FROM transfer_moves ORDER BY uid")).ToList();

    private async Task<JobStatusRow> Status() => (await Get<JobStatus>().AllAsync()).Single(r => r.Job == JobNames.Transfers);

    [Fact]
    public async Task Off_means_no_request()
    {
        await Run(Job());

        Assert.Equal(0, _api.TotalCalls);
        Assert.Equal(JobState.Off, (await Status()).State);
    }

    [Fact]
    public async Task Off_still_cleans_up()
    {
        // 1002 is on the removal list; their move was saved after the opt-out, as by a read already under way.
        var removals = Get<PlayerRemovals>();
        var id = (await removals.RequestAsync("1002", null, "x", null, CancellationToken.None)).RequestId;
        Assert.True(await removals.AcceptAsync(id, null, CancellationToken.None));
        var group = new TransferGroupRow(6, 1427, 1689, null);
        await _store.SaveGroupAsync(
            "2025-10",
            group,
            [new TransferMove(1, 1001, null, null, null, null, 1500, 1600, null)],
            null,
            T0.UtcDateTime,
            CancellationToken.None
        );
        await _store.SaveGroupAsync(
            Month,
            group,
            [
                new TransferMove(2, 1002, null, null, null, null, 1500, 1600, null),
                new TransferMove(3, 1003, null, null, null, null, 1500, 1600, null),
            ],
            null,
            T0.UtcDateTime,
            CancellationToken.None
        );

        await Run(Job());

        Assert.Equal([3L], await Uids());
        Assert.Equal(0, _api.TotalCalls);
    }

    [Fact]
    public async Task All_groups_are_read_and_saved()
    {
        On();
        Index();
        Groups();
        var job = Job();

        await Run(job);

        Assert.Equal([(Month, 6), (Month, 7)], _api.TransferGroupRequests);
        Assert.Equal([1L, 2L], await Uids());
        Assert.All(_api.TransferIndex.Priorities.Concat(_api.TransferGroup.Priorities), p => Assert.Equal(CallPriority.Background, p));
        var window = Assert.Single(await _store.WindowsAsync(CancellationToken.None));
        Assert.Equal([6, 7], window.Groups.Select(g => g.Group));
        Assert.All(window.Groups, g => Assert.Equal(T0.UtcDateTime, g.ReadUtc));
        Assert.Equal(JobState.Idle, (await Status()).State);

        await Run(job, 1);
        await Run(Job()); // a restart asks neither for the list nor for a fresh group again

        Assert.Equal(1, _api.TransferIndex.Calls);
        Assert.Equal(2, _api.TransferGroup.Calls);
    }

    [Fact]
    public async Task An_empty_list_is_not_asked_for_again_until_its_interval()
    {
        On();
        _api.TransferIndex.Returns(new TransferIndexDto { Transfers = [] });
        var job = Job();

        await Run(job);
        await Run(job, 359);
        Assert.Equal(1, _api.TransferIndex.Calls);

        await Run(job, 1);
        Assert.Equal(2, _api.TransferIndex.Calls);
    }

    [Fact]
    public async Task Home_reads_only_the_home_kingdoms_group()
    {
        On();
        _settings.Overrides[TransferSettings.Groups.Key] = TransferSettings.GroupsHome;
        _site.Current = _site.Current with { HomeKingdomId = 1750 };
        Index();
        _api.TransferGroup.Returns(Answer((2, 1700, 1750)));

        await Run(Job());

        Assert.Equal([(Month, 7)], _api.TransferGroupRequests);
    }

    [Fact]
    public async Task The_selected_kingdoms_follow_the_setting()
    {
        async Task<int[]?> Selected(string groups) =>
            (await Kingdoms().SelectedAsync(TransferOptions.From(_settings) with { Groups = groups }, CancellationToken.None))
                ?.Order()
                .ToArray();

        await _db.ExecuteAsync(
            "INSERT INTO users (id, display_name, security_stamp, created_utc) VALUES (7, 'Member', REPEAT('a', 32), UTC_TIMESTAMP(6))"
        );
        await _db.ExecuteAsync(
            "INSERT INTO user_targets (user_id, kind, target_key, kid, created_utc, updated_utc) "
                + "VALUES (7, 'kingdom', '300', 300, UTC_TIMESTAMP(6), UTC_TIMESTAMP(6))"
        );

        Assert.Null(await Selected(TransferSettings.GroupsAll));
        Assert.Equal(Array.Empty<int>(), await Selected(TransferSettings.GroupsHome));
        Assert.Equal(new[] { 300 }, await Selected(TransferSettings.GroupsTracked));

        _site.Current = _site.Current with { HomeKingdomId = 1500 };
        Assert.Equal(new[] { 1500 }, await Selected(TransferSettings.GroupsHome));
        Assert.Equal(new[] { 300, 1500, 1750 }, await Selected(TransferSettings.GroupsTracked));
    }

    [Fact]
    public async Task A_removed_player_is_not_saved()
    {
        On();
        var removals = Get<PlayerRemovals>();
        var id = (await removals.RequestAsync("1001", null, "x", null, CancellationToken.None)).RequestId;
        Assert.True(await removals.AcceptAsync(id, null, CancellationToken.None));
        Index();
        Groups();
        var job = Job();
        // The daily clean-up would delete the row too: run it first, so only the filter before saving can keep it out.
        _settings.Overrides[TransferSettings.Enabled.Key] = false;
        await Run(job);
        On();

        await Run(job, 1);

        Assert.Equal([2L], await Uids());
    }

    [Fact]
    public async Task A_failed_group_does_not_stop_the_others_and_is_asked_again_after_its_interval()
    {
        On();
        Index();
        _api.TransferGroup.Enqueue(new(MightPulseStatus.NotFound));
        _api.TransferGroup.Returns(Answer((2, 1700, 1750)));
        var job = Job();

        await Run(job);

        Assert.Equal([2L], await Uids());
        var status = await Status();
        Assert.Equal(JobState.Failed, status.State);
        Assert.Equal("2026-11 group 6: NotFound", status.LastError);

        await Run(job, 59);
        Assert.Equal(2, _api.TransferGroup.Calls);
        Assert.Equal(JobState.Failed, (await Status()).State);

        await Run(job, 1);
        Assert.Equal([(Month, 6), (Month, 7), (Month, 6), (Month, 7)], _api.TransferGroupRequests);
        Assert.Equal(JobState.Idle, (await Status()).State);
    }

    [Fact]
    public async Task An_answer_that_can_soon_be_asked_again_ends_the_tick()
    {
        On();
        Index();
        _api.TransferGroup.Enqueue(new(MightPulseStatus.Unavailable, ErrorCode: "circuit_open"));
        _api.TransferGroup.Returns(Answer((2, 1700, 1750)));
        var job = Job();

        await Run(job);

        Assert.Equal([(Month, 6)], _api.TransferGroupRequests);
        Assert.Equal(JobState.Idle, (await Status()).State);

        await Run(job, 1);

        Assert.Equal([(Month, 6), (Month, 6), (Month, 7)], _api.TransferGroupRequests);
    }

    [Fact]
    public async Task An_answer_without_the_list_of_moves_keeps_the_stored_ones()
    {
        On();
        Index();
        Groups();
        var job = Job();
        await Run(job);
        _api.TransferGroup.Returns(new TransferGroupDto());

        await Run(job, 60);

        Assert.Equal([1L, 2L], await Uids());
        Assert.Equal(JobState.Failed, (await Status()).State);
    }

    [Fact]
    public async Task A_list_of_transfers_without_its_list_is_a_failure()
    {
        On();
        _api.TransferIndex.Returns(new TransferIndexDto { Ok = true });

        await Run(Job());

        Assert.Empty(await _store.WindowsAsync(CancellationToken.None));
        var status = await Status();
        Assert.Equal(JobState.Failed, status.State);
        Assert.Equal("transfer list: no_transfers_list", status.LastError);
    }

    [Fact]
    public async Task A_call_that_times_out_is_a_failure_and_waits_for_its_interval()
    {
        On();
        Index();
        _api.TransferGroup.Throws = new TaskCanceledException("The request timed out.");
        var job = Job();

        await Run(job);
        await Run(job, 1);

        Assert.Equal([(Month, 6), (Month, 7)], _api.TransferGroupRequests);
        Assert.Equal(JobState.Failed, (await Status()).State);
    }

    /// <summary>Three transfers long over, each with group 6.</summary>
    private void OldIndex() =>
        _api.TransferIndex.Returns(
            new TransferIndexDto
            {
                Transfers =
                [
                    .. new[] { "2026-09", "2026-07", "2026-05" }.Select(month => new TransferMonthDto
                    {
                        Month = month,
                        StartsAt = Unix(new DateTimeOffset(int.Parse(month[..4]), int.Parse(month[5..]), 1, 0, 0, 0, TimeSpan.Zero)),
                        EndsAt = Unix(new DateTimeOffset(int.Parse(month[..4]), int.Parse(month[5..]), 5, 0, 0, 0, TimeSpan.Zero)),
                        Groups = [Range(6, 1427, 1689)],
                    }),
                ],
            }
        );

    private async Task<string[]> StoredMonths() => (await _store.WindowsAsync(CancellationToken.None)).Select(w => w.Month).ToArray();

    [Fact]
    public async Task Months_that_are_not_kept_are_neither_stored_nor_read()
    {
        On();
        _settings.Overrides[TransferSettings.KeepMonths.Key] = 1;
        OldIndex();
        _api.TransferGroup.Returns(Answer((1, 1500, 1600)));
        var job = Job();

        await Run(job);
        await Run(job, 24 * 60); // the next clean-up and the next read of the list

        Assert.Equal(2, _api.TransferIndex.Calls);
        Assert.Equal(0, _api.TransferGroup.Calls);
        Assert.Empty(await StoredMonths());
    }

    [Fact]
    public async Task Keeping_everything_leaves_no_month_out()
    {
        On();
        _settings.Overrides[TransferSettings.KeepMonths.Key] = 0;
        OldIndex();
        _api.TransferGroup.Returns(Answer((1, 1500, 1600)));

        await Run(Job());

        Assert.Equal(["2026-09", "2026-07", "2026-05"], await StoredMonths());
        Assert.Equal(3, _api.TransferGroup.Calls);
    }

    /// <summary>Group 6 fails once; the list is read every hour and the groups every two, so ticks between read only the list.</summary>
    private async Task<TransferFeedJob> WithGroupSixWaiting()
    {
        On();
        _settings.Overrides[TransferSettings.IndexHours.Key] = 1;
        _settings.Overrides[TransferSettings.LiveMinutes.Key] = 120;
        Index();
        _api.TransferGroup.Enqueue(new(MightPulseStatus.NotFound));
        _api.TransferGroup.Returns(Answer((2, 1700, 1750)));
        var job = Job();
        await Run(job);
        return job;
    }

    [Fact]
    public async Task A_waiting_failure_stays_in_the_status_until_its_retry_succeeds()
    {
        var job = await WithGroupSixWaiting();

        await Run(job, 60);

        Assert.Equal(2, _api.TransferIndex.Calls);
        var status = await Status();
        Assert.Equal((JobState.Failed, "2026-11 group 6: NotFound"), (status.State, status.LastError));

        await Run(job, 60);

        status = await Status();
        Assert.Equal((JobState.Idle, null), (status.State, status.LastError));
    }

    [Fact]
    public async Task A_waiting_group_that_is_no_longer_read_no_longer_counts()
    {
        var job = await WithGroupSixWaiting();
        _settings.Overrides[TransferSettings.Groups.Key] = TransferSettings.GroupsHome;
        _site.Current = _site.Current with { HomeKingdomId = 1750 };

        await Run(job, 60);

        var status = await Status();
        Assert.Equal((JobState.Idle, null), (status.State, status.LastError));
    }

    [Fact]
    public async Task After_the_end_a_failed_read_is_tried_again_a_day_later()
    {
        On();
        _api.TransferIndex.Returns(
            new TransferIndexDto
            {
                Transfers =
                [
                    new TransferMonthDto
                    {
                        Month = Month,
                        StartsAt = Unix(T0.AddDays(-5)),
                        EndsAt = Unix(T0.AddDays(-1)),
                        Groups = [Range(6, 1427, 1689)],
                    },
                ],
            }
        );
        _api.TransferGroup.Enqueue(new(MightPulseStatus.NotFound));
        _api.TransferGroup.Returns(Answer((1, 1500, 1600)));
        var job = Job();

        await Run(job);
        await Run(job, 24 * 60 - 1);
        Assert.Equal(1, _api.TransferGroup.Calls);

        await Run(job, 1);
        Assert.Equal(2, _api.TransferGroup.Calls);
    }

    [Fact]
    public async Task A_count_of_zero_without_a_list_means_nobody_moved()
    {
        On();
        Index();
        Groups();
        var job = Job();
        await Run(job);
        _api.TransferGroup.Returns(new TransferGroupDto { Count = 0 });

        await Run(job, 60);

        Assert.Empty(await Uids());
        Assert.Equal(JobState.Idle, (await Status()).State);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_failed_purge_does_not_skip_the_removed_players_and_is_reported(bool on)
    {
        if (on)
        {
            On();
            _api.TransferIndex.Returns(new TransferIndexDto { Transfers = [] });
        }

        var removals = Get<PlayerRemovals>();
        var id = (await removals.RequestAsync("1002", null, "x", null, CancellationToken.None)).RequestId;
        Assert.True(await removals.AcceptAsync(id, null, CancellationToken.None));
        var move = new TransferMove(2, 1002, null, null, null, null, 1500, 1600, null);
        await _store.SaveGroupAsync(Month, new TransferGroupRow(6, 1427, 1689, null), [move], null, T0.UtcDateTime, CancellationToken.None);
        var job = Job();

        // The purge fails at its second table; the test database goes back to a pool, so the table gets its name back.
        await _db.ExecuteAsync("RENAME TABLE transfer_loads TO transfer_loads_away");
        try
        {
            await Run(job);
        }
        finally
        {
            await _db.ExecuteAsync("RENAME TABLE transfer_loads_away TO transfer_loads");
        }

        Assert.Empty(await Uids());
        var status = await Status();
        Assert.Equal(on ? JobState.Failed : JobState.Off, status.State);
        Assert.StartsWith("clean-up: ", status.LastError);

        // The next day's clean-up works, and the error goes with the next report.
        await Run(job, 24 * 60);
        Assert.Null((await Status()).LastError);
    }

    [Fact]
    public async Task The_background_budget_stops_the_reads()
    {
        On();
        Index();
        Groups();
        _site.Current = _site.Current with { BackgroundMaxCallsPerDay = 0 };
        var job = Job();

        await Run(job);
        Assert.Equal(0, _api.TotalCalls);

        _site.Current = _site.Current with { BackgroundMaxCallsPerDay = 100 };
        await Run(job, 1);
        Assert.Equal(3, _api.TotalCalls);
    }

    [Fact]
    public async Task The_calls_are_logged_under_transfers()
    {
        On();
        Index();
        Groups();

        await Run(Job());
        await Get<ApiCallLog>().FlushAsync();

        var sources = await _db.QueryAsync<string>("SELECT source FROM api_calls ORDER BY id");
        Assert.Equal([ApiCallSource.Transfers, ApiCallSource.Transfers, ApiCallSource.Transfers], sources);
    }

    [Fact]
    public async Task No_change_event_is_written()
    {
        On();
        Index();
        Groups();

        await Run(Job());

        Assert.NotEmpty(await Uids());
        Assert.Equal(0, await _db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM change_events"));
    }
}
