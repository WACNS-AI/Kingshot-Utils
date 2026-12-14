using Kingshot_Utils.Features.Home;
using Kingshot_Utils.Features.Kvk;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Kingshot_Utils.Tests.Kvk;

/// <summary>A copy served after a day ended (or began) must not keep the status of its last read: the war band, verdict and Home all read the settled days.</summary>
public sealed class KvkDaySettlerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

    private static KvkDayVm Day(int n, KvkDayStatus status, DateTimeOffset? begin, DateTimeOffset? end) =>
        new(n, RomanNumeral.Of(n), status, 10, 5, 0.6, KvkDayOutcome.None, begin?.ToString("O"), end?.ToString("O"));

    [Fact]
    public void A_live_day_whose_end_has_passed_is_ended()
    {
        var kvk = new KvkVm { Days = [Day(1, KvkDayStatus.InProgress, Now.AddDays(-1), Now.AddMinutes(-1))] };

        var settled = KvkDaySettler.Settle(kvk, Now);

        Assert.Equal(KvkDayStatus.Ended, settled.Days[0].Status);
        Assert.False(settled.HasInProgressDay);
    }

    [Fact]
    public void A_soon_day_that_has_begun_is_live_and_one_that_has_not_stays_soon()
    {
        var kvk = new KvkVm { Days = [Day(1, KvkDayStatus.Soon, Now.AddHours(-1), Now.AddHours(23)), Day(2, KvkDayStatus.Soon, Now.AddHours(23), Now.AddHours(47))] };

        var settled = KvkDaySettler.Settle(kvk, Now);

        Assert.Equal([KvkDayStatus.InProgress, KvkDayStatus.Soon], settled.Days.Select(d => d.Status));
    }

    [Fact]
    public void Nothing_to_settle_returns_the_same_copy()
    {
        var kvk = new KvkVm { Days = [Day(1, KvkDayStatus.InProgress, Now.AddHours(-1), Now.AddHours(2))] };

        Assert.Same(kvk, KvkDaySettler.Settle(kvk, Now));
    }

    [Fact]
    public async Task The_service_settles_a_copy_whose_live_day_has_ended_before_the_war_band_and_verdict_read_it()
    {
        var fake = new FakeMightPulseClient();
        fake.Kvk.Returns(TestFixtures.Load<KvkDto>("kvk.json"));
        fake.Kingdom.Returns(new KingdomDetailDto { Kingdom = new KingdomDto { Kid = 1241, GovPower = 100, Kills = 50 } });
        // Prep day 6 was "In Progress" when this copy was saved; its end time (1794045600 = 2026-11-07T10:00Z) is long past at the clock below.
        fake.KvkScores.Returns(
            TestFixtures.Load<KvkScoresDto>("kvk_scores.json") with
            {
                Days = [new KvkDayScoreDto { Day = 6, Name = "VI", Status = "In Progress", KingdomScore = 1, OpponentScore = 2, BeginTs = 1793923200, EndTs = 1794045600 }],
            }
        );
        var svc = new KvkService(fake, time: new FakeTimeProvider(Now));

        var page = await svc.GetAsync(1241, default);

        var vm = page.Model!;
        Assert.False(vm.HasInProgressDay);
        Assert.Equal(KvkDayStatus.Ended, vm.Days[0].Status);
        var band = KvkWarBand.Build(vm, []);
        Assert.NotNull(band);
        Assert.False(band!.Live);
        Assert.Equal(WarBandPhase.Result, band.Phase);
    }

    [Fact]
    public void The_briefing_card_title_uses_the_translation_of_an_api_event_name()
    {
        var item = new Kingshot_Utils.Features.Schedule.ScheduleItem(
            "api:241:champions-way:1", Kingshot_Utils.Features.Schedule.ScheduleKind.ApiEvent, [], "Champion's Way", null, null, Now.UtcDateTime, null,
            Kingshot_Utils.Features.Schedule.ScheduleState.Upcoming, Kingshot_Utils.Features.Schedule.ScheduleConfidence.Confirmed, 241, null, null, null, false, null, null);
        var l = new ArabicOnlyLocalizer();

        Assert.Equal("طريق البطل", BriefSource.Title(l, item));
    }

    private sealed class ArabicOnlyLocalizer : Microsoft.Extensions.Localization.IStringLocalizer<Kingshot_Utils.SharedResource>
    {
        private static readonly IReadOnlyDictionary<string, string> Table = Kingshot_Utils.Localization.Audit.ResxAuditor.ReadCulture(System.Globalization.CultureInfo.GetCultureInfo("ar"))!;

        public Microsoft.Extensions.Localization.LocalizedString this[string name] => Get(name);

        public Microsoft.Extensions.Localization.LocalizedString this[string name, params object[] arguments] => Get(name);

        private static Microsoft.Extensions.Localization.LocalizedString Get(string name) =>
            Table.TryGetValue(name, out var text) ? new(name, text, false) : new(name, name, true);

        public IEnumerable<Microsoft.Extensions.Localization.LocalizedString> GetAllStrings(bool includeParentCultures) => [];
    }
}
