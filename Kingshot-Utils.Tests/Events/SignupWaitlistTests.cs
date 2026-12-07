using System.Net;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;

namespace Kingshot_Utils.Tests.Events;

/// <summary>The sign-up waitlist (S7-e) on the test database: the cap decision under the lock, promotion order, and every reader of the table.</summary>
public sealed class SignupWaitlistTests
{
    private static readonly string[] Ids = ["930200001", "930200002", "930200003", "930200004", "930200005", "930200006"];

    private static SignupInput Input(string id) => new(id, null, null, null, null, null);

    /// <summary>A swordland event with a cap of <paramref name="cap"/> places and a waitlist of <paramref name="waitMax"/> (0 = no limit).</summary>
    private static async Task<(EventInstance Ev, EventType Type)> FullAsync(EventsEnv env, int cap, int waitMax = 20, bool waitlist = true)
    {
        var type = await env.TypeAsync();
        await env.Types.SaveAsync(type with { MaxSignups = cap, WaitlistEnabled = waitlist, WaitlistMax = waitMax });
        type = await env.TypeAsync();
        for (var i = 0; i < Ids.Length; i++)
            env.KnowPlayer(Ids[i], power: 1_000_000 * (i + 1));
        return (await env.EventAsync(), type);
    }

    private static async Task<SignupOutcome> JoinAsync(EventsEnv env, EventInstance ev, EventType type, int who) =>
        await env.Signups.SubmitAsync(ev, type, Input(Ids[who]), null);

    [Fact]
    public async Task A_full_event_puts_the_next_member_on_the_waitlist_with_a_position()
    {
        using var env = new EventsEnv();
        var (ev, type) = await FullAsync(env, 1);

        Assert.Equal(SignupResult.Saved, (await JoinAsync(env, ev, type, 0)).Result);
        var waiting = await JoinAsync(env, ev, type, 1);
        var second = await JoinAsync(env, ev, type, 2);

        Assert.Equal(SignupResult.Waitlisted, waiting.Result);
        Assert.Equal(1, waiting.WaitlistPosition);
        Assert.NotNull(waiting.Token);
        Assert.Equal(2, second.WaitlistPosition);
        Assert.Equal(1, await env.Signups.CountAsync(ev.Id));
        Assert.Equal(2, await env.Signups.CountWaitingAsync(ev.Id));
        var raised = env.Raised.All.OfType<SignupWaitlisted>().ToList();
        Assert.Equal([1, 2], raised.Select(r => r.Position));
        Assert.All(raised, r => Assert.Equal(ev.Code, r.Code));
    }

    [Fact]
    public async Task Waiting_entries_stay_out_of_lists_counts_and_attendance()
    {
        using var env = new EventsEnv();
        var (ev, type) = await FullAsync(env, 1);
        await JoinAsync(env, ev, type, 0);
        await JoinAsync(env, ev, type, 1);

        var places = await env.Signups.ListAsync(ev.Id);
        Assert.Equal([Ids[0]], places.Select(s => s.GovernorId));
        Assert.Empty(await env.Signups.ListByGovernorsAsync(ev.Id, [Ids[1]]));
        var all = await env.Signups.ListAllAsync(ev.Id);
        Assert.Equal([SignupState.In, SignupState.Waitlist], all.Select(s => s.State));
        var counts = (await env.Signups.CountsAsync([ev.Id]))[ev.Id];
        Assert.Equal(new SignupCounts(1, 1), counts);
        var waiting = all[1];
        Assert.False(await env.Signups.SetAttendanceAsync(waiting.Id, SignupService.Joined));
        Assert.True(await env.Signups.SetAttendanceAsync(places[0].Id, SignupService.Joined));
        // One entry per player per event, in either state.
        Assert.Equal(SignupResult.AlreadySignedUp, (await JoinAsync(env, ev, type, 1)).Result);
    }

    [Fact]
    public async Task Without_a_waitlist_or_past_its_size_the_event_is_full()
    {
        using var env = new EventsEnv();
        var (ev, type) = await FullAsync(env, 1, waitlist: false);
        await JoinAsync(env, ev, type, 0);
        Assert.Equal(SignupResult.Full, (await JoinAsync(env, ev, type, 1)).Result);

        await env.Types.SaveAsync(type with { WaitlistEnabled = true, WaitlistMax = 1 });
        type = await env.TypeAsync();
        Assert.Equal(SignupResult.Waitlisted, (await JoinAsync(env, ev, type, 1)).Result);
        Assert.Equal(SignupResult.Full, (await JoinAsync(env, ev, type, 2)).Result);

        await env.Types.SaveAsync(type with { WaitlistMax = 0 });
        type = await env.TypeAsync();
        Assert.Equal(SignupResult.Waitlisted, (await JoinAsync(env, ev, type, 2)).Result);
        Assert.Equal(SignupResult.Waitlisted, (await JoinAsync(env, ev, type, 3)).Result);
    }

    [Fact]
    public async Task A_withdrawal_promotes_the_oldest_waiting_entry_once()
    {
        using var env = new EventsEnv();
        var (ev, type) = await FullAsync(env, 1);
        var first = await JoinAsync(env, ev, type, 0);
        await JoinAsync(env, ev, type, 1);
        env.Clock.Advance(TimeSpan.FromMinutes(1));
        await JoinAsync(env, ev, type, 2);

        Assert.Equal(SignupResult.Updated, await env.Signups.WithdrawAsync(ev, first.Token));

        var places = await env.Signups.ListAsync(ev.Id);
        var promoted = Assert.Single(places);
        Assert.Equal(Ids[1], promoted.GovernorId);
        Assert.NotNull(promoted.PromotedUtc);
        Assert.Equal(1, await env.Signups.CountWaitingAsync(ev.Id));
        var raised = Assert.Single(env.Raised.All.OfType<SignupPromoted>());
        Assert.Equal(Ids[1], raised.GovernorId);
        Assert.Equal(ev.Code, raised.Code);
        Assert.Equal(type.Slug, raised.TypeSlug);
        // Nothing is free now, so a second pass moves nobody and raises nothing.
        Assert.Equal(0, await env.Signups.PromoteAsync(ev, type));
        Assert.Single(env.Raised.All.OfType<SignupPromoted>());
    }

    [Fact]
    public async Task The_strongest_order_promotes_by_power_and_numbers_the_queue_that_way()
    {
        using var env = new EventsEnv();
        await env.Get<ISettings>().SetAsync(EventSettings.WaitlistOrder.Key, "\"strongest\"", "test");
        var (ev, type) = await FullAsync(env, 1);
        var holder = await JoinAsync(env, ev, type, 0);
        await JoinAsync(env, ev, type, 1); // power 2M, joined first
        env.Clock.Advance(TimeSpan.FromMinutes(1));
        var strong = await JoinAsync(env, ev, type, 5); // power 6M, joined last

        var weak = (await env.Signups.ListAllAsync(ev.Id)).Single(s => s.GovernorId == Ids[1]);
        var top = (await env.Signups.ListAllAsync(ev.Id)).Single(s => s.GovernorId == Ids[5]);
        Assert.Equal(1, await env.Signups.WaitlistPositionAsync(top.Id));
        Assert.Equal(2, await env.Signups.WaitlistPositionAsync(weak.Id));
        Assert.Equal(1, strong.WaitlistPosition);

        await env.Signups.WithdrawAsync(ev, holder.Token);
        Assert.Equal([Ids[5]], (await env.Signups.ListAsync(ev.Id)).Select(s => s.GovernorId));
    }

    [Fact]
    public async Task Two_withdrawals_racing_promote_two_different_entries_once_each()
    {
        using var env = new EventsEnv();
        var (ev, type) = await FullAsync(env, 2);
        var a = await JoinAsync(env, ev, type, 0);
        var b = await JoinAsync(env, ev, type, 1);
        await JoinAsync(env, ev, type, 2);
        env.Clock.Advance(TimeSpan.FromMinutes(1));
        await JoinAsync(env, ev, type, 3);
        await JoinAsync(env, ev, type, 4);

        await Task.WhenAll(env.Signups.WithdrawAsync(ev, a.Token), env.Signups.WithdrawAsync(ev, b.Token));

        var places = (await env.Signups.ListAsync(ev.Id)).Select(s => s.GovernorId).Order().ToList();
        Assert.Equal([Ids[2], Ids[3]], places);
        var raised = env.Raised.All.OfType<SignupPromoted>().Select(r => r.GovernorId).Order().ToList();
        Assert.Equal([Ids[2], Ids[3]], raised);
        Assert.Equal(1, await env.Signups.CountWaitingAsync(ev.Id));
    }

    [Fact]
    public async Task First_come_numbers_the_queue_by_joining_time()
    {
        using var env = new EventsEnv();
        var (ev, type) = await FullAsync(env, 1);
        await JoinAsync(env, ev, type, 0);
        await JoinAsync(env, ev, type, 5);
        env.Clock.Advance(TimeSpan.FromMinutes(1));
        await JoinAsync(env, ev, type, 1);

        var all = await env.Signups.ListAllAsync(ev.Id);
        Assert.Equal([Ids[0], Ids[5], Ids[1]], all.Select(s => s.GovernorId));
        Assert.Equal(1, await env.Signups.WaitlistPositionAsync(all[1].Id));
        Assert.Equal(2, await env.Signups.WaitlistPositionAsync(all[2].Id));
        Assert.Equal(0, await env.Signups.WaitlistPositionAsync(all[0].Id));
    }

    [Fact]
    public async Task Owner_removal_promotes_and_promote_now_goes_over_the_cap()
    {
        using var env = new EventsEnv();
        var (ev, type) = await FullAsync(env, 1);
        await JoinAsync(env, ev, type, 0);
        await JoinAsync(env, ev, type, 1);
        await JoinAsync(env, ev, type, 2);
        var all = await env.Signups.ListAllAsync(ev.Id);

        Assert.True(await env.Signups.RemoveAsync(all[0].Id));
        Assert.Equal([Ids[1]], (await env.Signups.ListAsync(ev.Id)).Select(s => s.GovernorId));

        Assert.True(await env.Signups.PromoteNowAsync(all[2].Id));
        Assert.Equal(2, await env.Signups.CountAsync(ev.Id)); // over the cap of 1, on purpose
        Assert.False(await env.Signups.PromoteNowAsync(all[2].Id)); // already in
        Assert.Equal(2, env.Raised.All.OfType<SignupPromoted>().Count());
    }

    [Fact]
    public async Task Raising_the_cap_is_swept_and_lowering_it_never_demotes()
    {
        using var env = new EventsEnv();
        var (ev, type) = await FullAsync(env, 1);
        await JoinAsync(env, ev, type, 0);
        await JoinAsync(env, ev, type, 1);
        await JoinAsync(env, ev, type, 2);

        await env.Types.SaveAsync(type with { MaxSignups = 2 });
        Assert.Equal(1, await env.Signups.SweepAsync(type.Id));
        Assert.Equal(2, await env.Signups.CountAsync(ev.Id));
        Assert.Equal(1, await env.Signups.CountWaitingAsync(ev.Id));

        await env.Types.SaveAsync(type with { MaxSignups = 1 });
        Assert.Equal(0, await env.Signups.SweepAsync());
        Assert.Equal(2, await env.Signups.CountAsync(ev.Id));

        await env.Types.SaveAsync(type with { MaxSignups = 0 });
        Assert.Equal(1, await env.Signups.SweepAsync());
        Assert.Equal(0, await env.Signups.CountWaitingAsync(ev.Id));
    }

    [Fact]
    public async Task Nobody_is_promoted_once_the_event_has_started_or_when_it_is_cancelled()
    {
        using var env = new EventsEnv();
        var (ev, type) = await FullAsync(env, 1);
        await JoinAsync(env, ev, type, 0);
        await JoinAsync(env, ev, type, 1);
        var holder = (await env.Signups.ListAsync(ev.Id)).Single();

        env.Clock.Advance(TimeSpan.FromHours(49)); // past the start (48 h)
        Assert.True(await env.Signups.RemoveAsync(holder.Id));
        Assert.Empty(await env.Signups.ListAsync(ev.Id));
        Assert.Equal(1, await env.Signups.CountWaitingAsync(ev.Id));

        using var env2 = new EventsEnv();
        var (ev2, type2) = await FullAsync(env2, 1);
        await JoinAsync(env2, ev2, type2, 0);
        await JoinAsync(env2, ev2, type2, 1);
        await env2.Events.SetCancelledAsync(ev2.Id, true);
        Assert.True(await env2.Signups.RemoveAsync((await env2.Signups.ListAsync(ev2.Id)).Single().Id));
        Assert.Equal(1, await env2.Signups.CountWaitingAsync(ev2.Id));
    }

    [Fact]
    public async Task Joining_again_after_withdrawing_goes_to_the_back()
    {
        using var env = new EventsEnv();
        var (ev, type) = await FullAsync(env, 1);
        await JoinAsync(env, ev, type, 0);
        var early = await JoinAsync(env, ev, type, 1);
        env.Clock.Advance(TimeSpan.FromMinutes(1));
        await JoinAsync(env, ev, type, 2);

        Assert.Equal(SignupResult.Updated, await env.Signups.WithdrawAsync(ev, early.Token));
        env.Clock.Advance(TimeSpan.FromMinutes(1));
        var again = await JoinAsync(env, ev, type, 1);

        Assert.Equal(SignupResult.Waitlisted, again.Result);
        Assert.Equal(2, again.WaitlistPosition);
    }

    [Fact]
    public async Task Twenty_joins_on_a_cap_of_ten_give_exactly_ten_places_and_no_duplicates()
    {
        using var env = new EventsEnv();
        var type = await env.TypeAsync();
        await env.Types.SaveAsync(type with { MaxSignups = 10, WaitlistEnabled = true, WaitlistMax = 0 });
        type = await env.TypeAsync();
        var ev = await env.EventAsync();
        var ids = Enumerable.Range(0, 20).Select(i => (930300000 + i).ToString()).ToList();
        foreach (var id in ids)
            env.KnowPlayer(id);

        var outcomes = await Task.WhenAll(ids.Select(id => env.Signups.SubmitAsync(ev, type, Input(id), null)));

        Assert.Equal(10, outcomes.Count(o => o.Result == SignupResult.Saved));
        Assert.Equal(10, outcomes.Count(o => o.Result == SignupResult.Waitlisted));
        Assert.Equal(10, await env.Signups.CountAsync(ev.Id));
        Assert.Equal(10, await env.Signups.CountWaitingAsync(ev.Id));
        Assert.Equal(20, (await env.Signups.ListAllAsync(ev.Id)).Select(s => s.GovernorId).Distinct().Count());
    }

    [Fact]
    public async Task Withdrawals_racing_joins_never_exceed_the_cap_or_leave_a_free_place_while_someone_waits()
    {
        using var env = new EventsEnv();
        var type = await env.TypeAsync();
        await env.Types.SaveAsync(type with { MaxSignups = 5, WaitlistEnabled = true, WaitlistMax = 0 });
        type = await env.TypeAsync();
        var ev = await env.EventAsync();
        var ids = Enumerable.Range(0, 20).Select(i => (930400000 + i).ToString()).ToList();
        foreach (var id in ids)
            env.KnowPlayer(id);
        var first = await Task.WhenAll(ids.Take(10).Select(id => env.Signups.SubmitAsync(ev, type, Input(id), null)));
        var leaving = first.Where(o => o.Result == SignupResult.Saved).Select(o => o.Token).ToList();

        var withdrawals = leaving.Select(t => (Task)env.Signups.WithdrawAsync(ev, t));
        var joins = ids.Skip(10).Select(id => (Task)env.Signups.SubmitAsync(ev, type, Input(id), null));
        await Task.WhenAll(withdrawals.Concat(joins));

        var inCount = await env.Signups.CountAsync(ev.Id);
        var waiting = await env.Signups.CountWaitingAsync(ev.Id);
        Assert.True(inCount <= 5);
        Assert.True(inCount == 5 || waiting == 0, $"{inCount} in with {waiting} waiting leaves a free place");
    }

    [Fact]
    public async Task The_csv_and_admin_list_show_both_states()
    {
        using var env = new EventsEnv();
        var (ev, type) = await FullAsync(env, 1);
        await JoinAsync(env, ev, type, 0);
        await JoinAsync(env, ev, type, 1);

        var csv = SignupReports.Csv(await env.Signups.ListAllAsync(ev.Id), ["a", "b", "c", "d", "e", "f", "g", "h", "i", "j", "k", "l", "m", "state"]);

        var lines = csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.EndsWith(",in", lines[1]);
        Assert.EndsWith(",waitlist", lines[2]);
    }

    [Fact]
    public async Task The_event_page_offers_the_waitlist_and_shows_my_place()
    {
        using var env = new EventsEnv();
        var (ev, type) = await FullAsync(env, 1);
        await JoinAsync(env, ev, type, 0);
        var waiting = await JoinAsync(env, ev, type, 1);
        var url = "/sign-ups/" + ev.Code;

        var visitor = new UserSession(env.Site);
        var page = await (await visitor.GetAsync(url)).Content.ReadAsStringAsync();
        Assert.Contains("data-signup-full-waitlist", page);
        Assert.Contains("data-signup-waiting", page);
        Assert.Contains("Join waitlist", page);

        var mine = new UserSession(env.Site);
        var open = await mine.GetAsync(url + "?edit=" + Uri.EscapeDataString(waiting.Token!));
        Assert.Equal(HttpStatusCode.Redirect, open.StatusCode);
        var own = await (await mine.GetAsync(url)).Content.ReadAsStringAsync();
        Assert.Contains("data-signup-waitlist-position=\"1\"", own);
        Assert.DoesNotContain("data-signup-full-waitlist", own);
    }
}
