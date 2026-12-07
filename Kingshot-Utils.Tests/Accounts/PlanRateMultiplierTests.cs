using Kingshot_Utils.Data;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.Plans;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.Accounts;

/// <summary>Migration 0069 and the plan rate multiplier: stored, validated, and loaded into the in-memory snapshot. Needs the test database.</summary>
public class PlanRateMultiplierTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);

    private static (SiteFactory F, PlanService Plans, PlanRateSnapshot Rates, AccountService Accounts, FakeTimeProvider Clock) Setup()
    {
        var f = new SiteFactory();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        var clock = new FakeTimeProvider(Start);
        var rates = new PlanRateSnapshot(db, clock, NullLogger<PlanRateSnapshot>.Instance);
        return (f, new PlanService(db, clock, rates), rates, new AccountService(db, clock), clock);
    }

    private static async Task<long> NewUserAsync(AccountService accounts, string key) =>
        ((SignInOutcome.Created)await accounts.SignInExternalAsync(new ExternalIdentity("Google", key, "User " + key, null, false, null))).User.Id;

    [Fact]
    public async Task The_migration_seeds_free_at_100_and_supporter_at_200()
    {
        var (f, plans, _, _, _) = Setup();
        using var _f = f;

        var all = await plans.ListAsync();
        Assert.Equal(100, all.Single(p => p.Key == "free").RateMultiplierPercent);
        Assert.Equal(200, all.Single(p => p.Key == "supporter").RateMultiplierPercent);
    }

    [Fact]
    public async Task A_saved_multiplier_is_stored_and_must_be_between_50_and_1000()
    {
        var (f, plans, _, _, _) = Setup();
        using var _f = f;

        await plans.SaveAsync(new Plan(0, "gold", "Gold", null, 5, 100, 20, false, true, 500));
        Assert.Equal(500, (await plans.ListAsync()).Single(p => p.Key == "gold").RateMultiplierPercent);

        foreach (var bad in new[] { 49, 1001, -1, 0 })
        {
            var ex = await Assert.ThrowsAsync<PlanValidationException>(() => plans.SaveAsync(new Plan(0, "bad", "Bad", null, 5, 100, 20, false, true, bad)));
            Assert.Equal("RateMultiplier", ex.Code);
        }
        foreach (var edge in new[] { 50, 1000 })
            await plans.SaveAsync(new Plan(0, "edge" + edge, "Edge", null, 5, 100, 20, false, true, edge));
    }

    [Fact]
    public async Task The_snapshot_gives_assigned_users_their_plan_and_everyone_else_the_default()
    {
        var (f, plans, rates, accounts, _) = Setup();
        using var _f = f;
        var uid = await NewUserAsync(accounts, "g1");
        var other = await NewUserAsync(accounts, "g2");
        var supporter = (await plans.ListAsync()).Single(p => p.Key == "supporter");

        await plans.AssignAsync(uid, supporter.Id, null, null, null);
        await rates.RefreshNowAsync();

        Assert.Equal(200, rates.PercentFor(uid));
        Assert.Equal(100, rates.PercentFor(other));
        Assert.Equal(100, rates.PercentFor(987654321));
    }

    [Fact]
    public async Task An_expired_assignment_and_an_ended_one_stop_applying()
    {
        var (f, plans, rates, accounts, clock) = Setup();
        using var _f = f;
        var uid = await NewUserAsync(accounts, "g1");
        var supporter = (await plans.ListAsync()).Single(p => p.Key == "supporter");
        await plans.AssignAsync(uid, supporter.Id, clock.GetUtcNow().UtcDateTime.AddHours(1), null, null);
        await rates.RefreshNowAsync();
        Assert.Equal(200, rates.PercentFor(uid));

        clock.Advance(TimeSpan.FromHours(1)); // exactly ends_utc
        Assert.Equal(100, rates.PercentFor(uid));

        await plans.AssignAsync(uid, supporter.Id, null, null, null);
        await rates.RefreshNowAsync();
        Assert.Equal(200, rates.PercentFor(uid));
        await plans.EndAsync(uid); // a plan change reloads the snapshot
        Assert.True(await Eventually.UntilAsync(() => rates.PercentFor(uid) == 100));
    }

    [Fact]
    public async Task Changing_a_plans_multiplier_reaches_its_users_without_waiting_for_the_minute()
    {
        var (f, plans, rates, accounts, _) = Setup();
        using var _f = f;
        var uid = await NewUserAsync(accounts, "g1");
        var supporter = (await plans.ListAsync()).Single(p => p.Key == "supporter");
        await plans.AssignAsync(uid, supporter.Id, null, null, null);
        await rates.RefreshNowAsync();
        Assert.Equal(200, rates.PercentFor(uid));

        await plans.SaveAsync(supporter with { RateMultiplierPercent = 350 });

        Assert.True(await Eventually.UntilAsync(() => rates.PercentFor(uid) == 350));
    }

    [Fact]
    public async Task The_default_plans_own_multiplier_applies_to_users_with_no_assignment()
    {
        var (f, plans, rates, accounts, _) = Setup();
        using var _f = f;
        var uid = await NewUserAsync(accounts, "g1");
        var free = (await plans.ListAsync()).Single(p => p.IsDefault);

        await plans.SaveAsync(free with { RateMultiplierPercent = 80 });
        await rates.RefreshNowAsync();

        Assert.Equal(80, rates.PercentFor(uid));
    }

    [Fact]
    public async Task The_limits_settings_and_the_plan_field_are_on_their_admin_pages()
    {
        using var f = new SiteFactory();
        var owner = await AdminSession.SignedInAsync(f);

        var settings = await (await owner.GetAsync("/admin/settings")).Content.ReadAsStringAsync();
        Assert.Contains("data-settings-group=\"limits\"", settings);
        Assert.Contains("data-setting=\"rate.ip_ceiling_multiplier\"", settings);
        Assert.Contains("data-setting=\"preview.per_ip_per_minute\"", settings);

        var plansPage = await (await owner.GetAsync("/admin/plans")).Content.ReadAsStringAsync();
        Assert.Contains("name=\"rateMultiplier\"", plansPage);
    }
}
