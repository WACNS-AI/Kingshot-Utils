using Kingshot_Utils.Features.GiftCodes;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Tests.GiftCodes;

/// <summary>The pure rules of how a code row reads: expiry tone, status words and colours, what Copy all joins. No database.</summary>
public class GiftCodeDisplayTests
{
    private static readonly DateTime Now = new(2026, 12, 7, 12, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(null, ExpiryTone.None)]
    [InlineData(-1, ExpiryTone.Expired)]
    [InlineData(0, ExpiryTone.Expired)]
    [InlineData(30, ExpiryTone.Urgent)] // under 60 minutes
    [InlineData(59, ExpiryTone.Urgent)]
    [InlineData(60, ExpiryTone.Soon)] // 60 minutes left is no longer urgent
    [InlineData(359, ExpiryTone.Soon)] // under 6 hours
    [InlineData(360, ExpiryTone.Normal)]
    [InlineData(10_000, ExpiryTone.Normal)]
    public void Tone_follows_the_two_thresholds(int? minutesLeft, ExpiryTone expected)
    {
        DateTime? expires = minutesLeft is { } m ? Now.AddMinutes(m) : null;

        Assert.Equal(expected, GiftCodeDisplay.ToneOf(expires, Now, soonHours: 6, urgentMinutes: 60));
    }

    [Fact]
    public void The_urgent_limit_never_exceeds_the_soon_limit()
    {
        // The owner set urgent = 10 hours and soon = 1 hour: a code with 30 minutes left is urgent, one with 3 hours left is not "soon" either.
        Assert.Equal(ExpiryTone.Urgent, GiftCodeDisplay.ToneOf(Now.AddMinutes(30), Now, soonHours: 1, urgentMinutes: 600));
        Assert.Equal(ExpiryTone.Normal, GiftCodeDisplay.ToneOf(Now.AddHours(3), Now, soonHours: 1, urgentMinutes: 600));
    }

    [Theory]
    [InlineData("success", "k-badge--win")]
    [InlineData("already", "k-badge--win")]
    [InlineData("none", "k-badge--info")]
    [InlineData("queued", "k-badge--info")]
    [InlineData("failed", "k-badge--warn")]
    [InlineData("invalid_id", "k-badge--loss")]
    [InlineData("rejected", "k-badge--loss")]
    [InlineData("manual", "k-badge--loss")]
    public void Each_status_has_its_tone(string status, string expected) => Assert.Equal(expected, GiftCodeDisplay.StatusClass(status));

    [Theory]
    [InlineData("none", "GiftCodes.Status.None")]
    [InlineData("queued", "GiftCodes.Status.Queued")]
    [InlineData("success", "GiftCodes.Me.Status.success")]
    [InlineData("invalid_id", "GiftCodes.Me.Status.invalid_id")]
    public void Status_words_reuse_the_existing_keys_except_not_claimed_and_in_line(string status, string key) =>
        Assert.Equal(key, GiftCodeDisplay.StatusKey(status));

    [Fact]
    public void Claimed_means_success_or_already_only()
    {
        Assert.True(GiftCodeDisplay.IsClaimed("success"));
        Assert.True(GiftCodeDisplay.IsClaimed("already"));
        Assert.False(GiftCodeDisplay.IsClaimed("queued"));
        Assert.False(GiftCodeDisplay.IsClaimed("manual"));
        Assert.False(GiftCodeDisplay.IsClaimed(null));
    }

    [Fact]
    public void Copy_all_joins_at_most_the_maximum_in_order()
    {
        Assert.Equal("A\nB\nC", GiftCodeDisplay.Join(["A", "B", "C", "D"], 3, "\n"));
        Assert.Equal("A, B", GiftCodeDisplay.Join(["A", "B"], 50, ", "));
        Assert.Equal("", GiftCodeDisplay.Join([], 50, "\n"));
        Assert.Equal("", GiftCodeDisplay.Join(["A"], 0, "\n"));
    }

    [Fact]
    public void Still_works_shows_only_for_a_recent_check()
    {
        Assert.True(GiftCodeDisplay.ShowChecked(Now.AddMinutes(-40), Now, 12));
        Assert.False(GiftCodeDisplay.ShowChecked(Now.AddHours(-12), Now, 12));
        Assert.False(GiftCodeDisplay.ShowChecked(Now.AddHours(-13), Now, 12));
        Assert.False(GiftCodeDisplay.ShowChecked(null, Now, 12));
        Assert.False(GiftCodeDisplay.ShowChecked(Now.AddMinutes(-1), Now, 0)); // 0 turns it off
    }

    [Theory]
    [InlineData(2, true, 3, false)]
    [InlineData(3, true, 3, true)]
    [InlineData(41, true, 3, true)]
    [InlineData(41, false, 3, false)] // the owner turned counts off
    [InlineData(1, true, 0, true)] // a minimum below one still hides zero, never a single claim by accident of the setting
    [InlineData(0, true, 0, false)]
    public void A_claim_count_shows_only_from_the_minimum(long count, bool enabled, int min, bool shown) =>
        Assert.Equal(shown, GiftCodeDisplay.ShowClaimCount(count, enabled, min));

    [Theory]
    [InlineData("newline", "\n")]
    [InlineData("comma", ", ")]
    [InlineData("space", " ")]
    [InlineData("nonsense", "\n")]
    [InlineData(null, "\n")]
    public void The_separator_setting_maps_to_text(string? name, string text) => Assert.Equal(text, GiftCodePageSettings.SeparatorText(name));

    [Fact]
    public void Page_settings_are_catalog_keys_with_the_spec_defaults()
    {
        var defs = GiftCodePageSettings.Definitions.ToDictionary(d => d.Key);

        Assert.Equal(6, defs["giftcodes.expiry_soon_hours"].Default);
        Assert.Equal(60, defs["giftcodes.expiry_urgent_minutes"].Default);
        Assert.Equal(12, defs["giftcodes.checked_show_hours"].Default);
        Assert.Equal(true, defs["giftcodes.show_claim_counts"].Default);
        Assert.Equal(3, defs["giftcodes.claim_count_min"].Default);
        Assert.Equal(50, defs["giftcodes.page.active_page_size"].Default);
        Assert.Equal(50, defs["giftcodes.copy_all_max"].Default);
        Assert.Equal("newline", defs["giftcodes.copy_all_separator"].Default);
        Assert.All(defs.Values, d => Assert.Equal("giftcodes", d.Group));
        Assert.All(defs.Values.Where(d => d.Type == SettingType.Enum), d => Assert.Contains((string)d.Default, d.Allowed!));
    }

    [Theory]
    [InlineData("Success: SUCCESS", true)]
    [InlineData("AlreadyRedeemed", true)]
    [InlineData("InvalidId: bad", false)]
    [InlineData("NeedsManual", false)]
    [InlineData("Failed: timeout", false)]
    [InlineData(null, false)]
    public void Only_a_game_acceptance_counts_as_still_works(string? note, bool works) => Assert.Equal(works, GiftCodeDisplay.CheckSucceeded(note));
}
