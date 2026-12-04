using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.Plans;
using Kingshot_Utils.Data;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.Accounts;

public class PlanServiceTests
{
    private static readonly DateTimeOffset Start = new(2026, 11, 13, 12, 0, 0, TimeSpan.Zero);

    private static (SiteFactory F, PlanService Plans, AccountService Accounts, FakeTimeProvider Clock) Setup()
    {
        var f = new SiteFactory();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        var clock = new FakeTimeProvider(Start);
        return (f, new PlanService(db, clock), new AccountService(db, clock), clock);
    }

    private static async Task<long> NewUserAsync(AccountService accounts, string key)
    {
        var outcome = await accounts.SignInExternalAsync(new ExternalIdentity("Google", key, "User " + key, null, false, null));
        return ((SignInOutcome.Created)outcome).User.Id;
    }

    [Fact]
    public async Task Seeded_plans_are_free_default_and_supporter()
    {
        var (f, plans, _, _) = Setup();
        using var _f = f;

        var all = await plans.ListAsync();
        Assert.Equal(["free", "supporter"], all.Select(p => p.Key));

        var free = all[0];
        Assert.Equal((30, 20, 0, true), (free.RefreshMinAgeMinutes, free.RefreshesPerHour, free.Rank, free.IsDefault));
        Assert.Null(free.DisplayPrice);

        var supporter = all[1];
        Assert.Equal("$2 / month", supporter.DisplayPrice);
        Assert.Equal(
            (5, 100, 10, false),
            (supporter.RefreshMinAgeMinutes, supporter.RefreshesPerHour, supporter.Rank, supporter.IsDefault)
        );
        Assert.Equal("free", (await plans.DefaultAsync()).Key);
    }

    [Fact]
    public async Task Anonymous_gets_default_plan()
    {
        var (f, plans, _, _) = Setup();
        using var _f = f;
        Assert.Equal("free", (await plans.EffectiveFor(null)).Key);
        Assert.Equal("free", (await plans.EffectiveFor(424242)).Key);
    }

    [Fact]
    public async Task Assigned_plan_applies()
    {
        var (f, plans, accounts, clock) = Setup();
        using var _f = f;
        var uid = await NewUserAsync(accounts, "g1");
        var supporter = (await plans.ListAsync())[1];

        await plans.AssignAsync(uid, supporter.Id, clock.GetUtcNow().UtcDateTime.AddDays(30), null, "thanks");

        Assert.Equal("supporter", (await plans.EffectiveFor(uid)).Key);
        var assignment = await plans.AssignmentFor(uid);
        Assert.Equal("thanks", assignment!.Note);

        await plans.EndAsync(uid);
        Assert.Equal("free", (await plans.EffectiveFor(uid)).Key);
    }

    [Fact]
    public async Task Expired_assignment_falls_back_to_default()
    {
        var (f, plans, accounts, clock) = Setup();
        using var _f = f;
        var uid = await NewUserAsync(accounts, "g1");
        var supporter = (await plans.ListAsync())[1];
        await plans.AssignAsync(uid, supporter.Id, clock.GetUtcNow().UtcDateTime.AddDays(1), null, null);
        Assert.Equal("supporter", (await plans.EffectiveFor(uid)).Key);

        clock.Advance(TimeSpan.FromDays(1)); // exactly ends_utc: no longer active

        Assert.Equal("free", (await plans.EffectiveFor(uid)).Key);
        Assert.Null(await plans.AssignmentFor(uid));
    }

    [Fact]
    public async Task Assign_with_an_end_in_the_past_is_rejected()
    {
        var (f, plans, accounts, clock) = Setup();
        using var _f = f;
        var uid = await NewUserAsync(accounts, "g1");
        var supporter = (await plans.ListAsync())[1];
        var ex = await Assert.ThrowsAsync<PlanValidationException>(() =>
            plans.AssignAsync(uid, supporter.Id, clock.GetUtcNow().UtcDateTime.AddMinutes(-1), null, null)
        );
        Assert.Equal("EndInPast", ex.Code);
    }

    [Fact]
    public async Task Cannot_delete_default_plan()
    {
        var (f, plans, _, _) = Setup();
        using var _f = f;
        var free = await plans.DefaultAsync();
        Assert.False(await plans.DeleteAsync(free.Id));
        Assert.Equal("free", (await plans.DefaultAsync()).Key);
    }

    [Fact]
    public async Task Cannot_delete_plan_with_active_assignment_but_can_once_it_expired()
    {
        var (f, plans, accounts, clock) = Setup();
        using var _f = f;
        var uid = await NewUserAsync(accounts, "g1");
        var supporter = (await plans.ListAsync())[1];
        await plans.AssignAsync(uid, supporter.Id, clock.GetUtcNow().UtcDateTime.AddDays(1), null, null);
        Assert.False(await plans.DeleteAsync(supporter.Id));

        clock.Advance(TimeSpan.FromDays(2));
        Assert.True(await plans.DeleteAsync(supporter.Id));
        Assert.Equal(["free"], (await plans.ListAsync()).Select(p => p.Key));
    }

    [Theory]
    [InlineData(-1, 20, "MinAge")]
    [InlineData(1441, 20, "MinAge")]
    [InlineData(30, 0, "PerHour")]
    [InlineData(30, 10001, "PerHour")]
    public async Task Save_validates_limits(int minAge, int perHour, string code)
    {
        var (f, plans, _, _) = Setup();
        using var _f = f;
        var free = await plans.DefaultAsync();
        var ex = await Assert.ThrowsAsync<PlanValidationException>(() =>
            plans.SaveAsync(free with { RefreshMinAgeMinutes = minAge, RefreshesPerHour = perHour })
        );
        Assert.Equal(code, ex.Code);
    }

    [Fact]
    public async Task Save_accepts_boundary_limits()
    {
        var (f, plans, _, _) = Setup();
        using var _f = f;
        var free = await plans.DefaultAsync();
        await plans.SaveAsync(free with { RefreshMinAgeMinutes = 1440, RefreshesPerHour = 10000 });
        var saved = await plans.DefaultAsync();
        Assert.Equal((1440, 10000), (saved.RefreshMinAgeMinutes, saved.RefreshesPerHour));
    }

    [Fact]
    public async Task Exactly_one_default_is_kept()
    {
        var (f, plans, _, _) = Setup();
        using var _f = f;
        var supporter = (await plans.ListAsync())[1];

        await plans.SaveAsync(supporter with { IsDefault = true });
        var all = await plans.ListAsync();
        Assert.Equal(["supporter"], all.Where(p => p.IsDefault).Select(p => p.Key));

        // The default cannot be un-defaulted or disabled directly.
        await plans.SaveAsync(supporter with { IsDefault = false, Enabled = false });
        var again = (await plans.ListAsync()).Single(p => p.Key == "supporter");
        Assert.True(again.IsDefault);
        Assert.True(again.Enabled);

        // A brand-new default replaces it.
        await plans.SaveAsync(new Plan(0, "gold", "Gold", "$5", 1, 500, 20, true, true));
        Assert.Equal(["gold"], (await plans.ListAsync()).Where(p => p.IsDefault).Select(p => p.Key));
    }

    [Fact]
    public async Task Duplicate_key_is_rejected()
    {
        var (f, plans, _, _) = Setup();
        using var _f = f;
        var ex = await Assert.ThrowsAsync<PlanValidationException>(() =>
            plans.SaveAsync(new Plan(0, "free", "Another", null, 10, 10, 5, false, true))
        );
        Assert.Equal("KeyTaken", ex.Code);
    }

    [Fact]
    public async Task Visitor_plan_follows_the_signed_in_account()
    {
        var (f, plans, accounts, _) = Setup();
        using var _f = f;
        var uid = await NewUserAsync(accounts, "g1");
        await plans.AssignAsync(uid, (await plans.ListAsync())[1].Id, null, null, null);

        var user = (await accounts.GetAsync(uid))!;
        Assert.Equal("supporter", (await new CurrentVisitor(UserSignIn.CreatePrincipal(user), plans).GetPlanAsync()).Key);
        Assert.Equal("free", (await new CurrentVisitor(null, plans).GetPlanAsync()).Key);
    }
}
