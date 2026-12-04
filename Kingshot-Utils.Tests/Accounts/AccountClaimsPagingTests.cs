using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Data;
using Kingshot_Utils.Paging;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using static Kingshot_Utils.Tests.Accounts.SignInFlowTests;

namespace Kingshot_Utils.Tests.Accounts;

public class AccountClaimsPagingTests
{
    private const string Gid = "183828662";

    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, .. new byte[64]];

    private static SiteFactory NewSite() => TestSignInStartupFilter.UseTestSignIn(new SiteFactory());

    private static GovernorClaimStore Claims(SiteFactory f) => f.Services.GetRequiredService<GovernorClaimStore>();

    private static async Task<long> SignInAsync(SiteFactory f, string key) =>
        (await UserSession.SignedInAsync(f, Id("Google", key, name: "Claim " + key))).UserId!.Value;

    /// <summary>Seeds <paramref name="count"/> open claims for <paramref name="userId"/>; returns their ids oldest first.</summary>
    private static async Task<List<long>> SeedAsync(SiteFactory f, long userId, int count)
    {
        var ids = new List<long>();
        for (var i = 0; i < count; i++)
        {
            var claim = await Claims(f).CreateAsync(Gid, userId, null, null, Png, "image/png");
            ids.Add(claim.Id);
        }
        return ids;
    }

    [Fact]
    public async Task Claims_are_paged_in_the_query()
    {
        using var f = NewSite();
        var user = await SignInAsync(f, "claimant");
        var ids = await SeedAsync(f, user, 12);

        var page = await Claims(f).ForClaimantPagedAsync(user, PageRequest.From(2, 5));

        Assert.Equal(5, page.Items.Count);
        Assert.Equal(12, page.Total);
        Assert.Equal(3, page.Pages);
        // Newest first: positions 6 to 10 of 12 are ids 7, 6, 5, 4, 3 (ids are ascending by creation).
        Assert.Equal(ids.Skip(2).Take(5).Reverse(), page.Items.Select(c => c.Id));
    }

    [Fact]
    public async Task Last_page_is_short()
    {
        using var f = NewSite();
        var user = await SignInAsync(f, "claimant");
        await SeedAsync(f, user, 12);

        var page = await Claims(f).ForClaimantPagedAsync(user, PageRequest.From(3, 5));

        Assert.Equal(2, page.Items.Count);
    }

    [Fact]
    public async Task Page_beyond_the_end_is_empty_not_an_error()
    {
        using var f = NewSite();
        var user = await SignInAsync(f, "claimant");
        await SeedAsync(f, user, 12);

        var page = await Claims(f).ForClaimantPagedAsync(user, PageRequest.From(99, 5));

        Assert.True(page.IsEmpty);
        Assert.Equal(12, page.Total);
    }

    [Fact]
    public async Task Only_the_users_own_claims_are_counted()
    {
        using var f = NewSite();
        var user = await SignInAsync(f, "claimant");
        var other = await SignInAsync(f, "other");
        var mine = await SeedAsync(f, user, 3);
        await SeedAsync(f, other, 4);

        var page = await Claims(f).ForClaimantPagedAsync(user, PageRequest.From(null, 25));

        Assert.Equal(3, page.Total);
        Assert.Equal(mine.AsEnumerable().Reverse(), page.Items.Select(c => c.Id));
    }

    [Fact]
    public async Task MovedAway_is_capped()
    {
        using var f = NewSite();
        var holder = await SignInAsync(f, "holder");
        var taker = await SignInAsync(f, "taker");
        var db = f.Services.GetRequiredService<IMySqlDb>();
        for (var i = 0; i < 4; i++)
        {
            await db.ExecuteAsync(
                """
                INSERT INTO governor_claims (governor_id, claimant_user_id, holder_user_id, code, screenshot_type, status, created_utc, decided_utc)
                VALUES (@gid, @taker, @holder, 'ABCDEF', 'image/png', 'approved', UTC_TIMESTAMP(6), UTC_TIMESTAMP(6))
                """,
                new { gid = $"90000{i}", taker, holder }
            );
        }

        var rows = await Claims(f).MovedAwayFromAsync(holder, DateTime.UtcNow.AddDays(-30), take: 2);

        Assert.Equal(2, rows.Count);
    }

    [Fact]
    public async Task Open_claim_is_on_page_one_even_when_older_than_many_decided_claims()
    {
        using var f = NewSite();
        var user = await SignInAsync(f, "claimant");
        var holder = await SignInAsync(f, "holder");
        var open = (await SeedAsync(f, user, 1))[0];
        var db = f.Services.GetRequiredService<IMySqlDb>();
        for (var i = 0; i < 6; i++)
        {
            await db.ExecuteAsync(
                """
                INSERT INTO governor_claims (governor_id, claimant_user_id, holder_user_id, code, screenshot_type, status, created_utc, decided_utc)
                VALUES (@gid, @user, @holder, 'ABCDEF', 'image/png', 'rejected', DATE_ADD(UTC_TIMESTAMP(6), INTERVAL 1 DAY), UTC_TIMESTAMP(6))
                """,
                new { gid = $"80000{i}", user, holder }
            );
        }

        var page = await Claims(f).ForClaimantPagedAsync(user, PageRequest.From(1, 3));

        Assert.Equal(7, page.Total);
        Assert.Equal(open, page.Items[0].Id);
    }

    [Fact]
    public async Task Account_page_shows_one_page_of_claims_and_the_pager()
    {
        using var f = NewSite();
        await f.Services.GetRequiredService<ISiteSettingsService>().SaveAsync(new SiteSettings { ListPageSize = 2 });
        var s = await UserSession.SignedInAsync(f, Id("Google", "claimant", name: "Claim claimant"));
        var ids = await SeedAsync(f, s.UserId!.Value, 5);

        var first = await (await s.GetAsync("/account")).Content.ReadAsStringAsync();
        Assert.Equal(2, CountClaims(first));
        Assert.Contains($"data-claim=\"{ids[4]}\"", first);
        Assert.Contains($"data-claim=\"{ids[3]}\"", first);
        Assert.Contains("Rows 1–2 of 5", first);

        var second = await (await s.GetAsync("/account?claims=2")).Content.ReadAsStringAsync();
        Assert.Equal(2, CountClaims(second));
        Assert.Contains($"data-claim=\"{ids[2]}\"", second);
        Assert.Contains($"data-claim=\"{ids[1]}\"", second);
        Assert.Contains("Rows 3–4 of 5", second);
    }

    private static int CountClaims(string html) => System.Text.RegularExpressions.Regex.Count(html, "data-claim=\"");
}
