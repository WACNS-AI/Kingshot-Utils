using Kingshot_Utils.Data;
using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Features.Privacy;
using Kingshot_Utils.Features.SitePages;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Privacy;

/// <summary>The opt-out facade (S1-7): what it answers for an ID, what each surface does with an opted-out row, and the settings that change it.</summary>
[Collection(OptOutCollection.Name)]
public sealed class PlayerPrivacyTests(OptOutFixture fixture)
{
    private const string Gone = "921000001", Here = "921000002", GoneUid = "921999001";

    private readonly SiteFactory _f = fixture.Site;

    private sealed class Memory(SiteSettings s) : ISiteSettingsService
    {
        public SiteSettings Current { get; set; } = s;

        public Task<SiteSettings> GetAsync(CancellationToken ct = default) => Task.FromResult(Current);

        public Task SaveAsync(SiteSettings settings, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed record Row(string Name, string? GovernorId, string? Uid);

    private async Task<PlayerRemovals> RemovedAsync()
    {
        var removals = _f.Services.GetRequiredService<PlayerRemovals>();
        var db = _f.Services.GetRequiredService<IMySqlDb>();
        await db.ExecuteAsync("DELETE FROM player_removals WHERE governor_id IN (@Gone, @Here)", new { Gone, Here });
        await db.ExecuteAsync(
            "INSERT INTO player_removals (governor_id, uid, removed_utc) VALUES (@Gone, @GoneUid, UTC_TIMESTAMP(6))",
            new { Gone, GoneUid }
        );
        // The shared factory's removals keep a 60 s copy; a fresh instance reads the table now.
        return new PlayerRemovals(db, TimeProvider.System, _f.Services.GetRequiredService<IDomainEventPublisher>());
    }

    private static readonly Row[] Rows =
    [
        new("gone-by-gid", Gone, null),
        new("here", Here, null),
        new("gone-by-uid", null, GoneUid),
        new("gone-leading-zero", "0" + Gone, null),
        new("nobody", null, null),
    ];

    [Fact]
    public async Task It_matches_by_governor_id_or_uid_ignoring_leading_zeros_and_never_for_an_empty_reference()
    {
        var privacy = new PlayerPrivacy(await RemovedAsync());

        Assert.True(await privacy.IsOptedOutAsync(new PlayerRef(Gone, null)));
        Assert.True(await privacy.IsOptedOutAsync(new PlayerRef("00" + Gone, null)));
        Assert.True(await privacy.IsOptedOutAsync(new PlayerRef(null, GoneUid)));
        Assert.True(await privacy.IsOptedOutAsync(long.Parse(Gone), null));
        Assert.False(await privacy.IsOptedOutAsync(new PlayerRef(Here, null)));
        Assert.False(await privacy.IsOptedOutAsync(new PlayerRef(null, null)));
        Assert.False(await privacy.IsOptedOutAsync(new PlayerRef("", "")));
        Assert.Contains(Gone, await privacy.OptedOutGovernorIdsAsync());
    }

    [Fact]
    public async Task A_dropping_surface_removes_every_opted_out_row_and_keeps_the_order()
    {
        var privacy = new PlayerPrivacy(await RemovedAsync(), new Memory(new SiteSettings()));

        var kept = await privacy.FilterAsync(Rows, r => new PlayerRef(r.GovernorId, r.Uid), PrivacySurface.Search);

        Assert.Equal(["here", "nobody"], kept.Select(r => r.Name));
        Assert.False(await privacy.MaskedAsync(new PlayerRef(Gone, null), PrivacySurface.Search));
    }

    [Fact]
    public async Task A_masking_surface_keeps_the_rows_and_says_who_is_masked()
    {
        var settings = new Memory(new SiteSettings { PrivacySurfaceBoard = "mask", PrivacySurfaceRoster = "drop" });
        var privacy = new PlayerPrivacy(await RemovedAsync(), settings);

        var board = await privacy.FilterAsync(Rows, r => new PlayerRef(r.GovernorId, r.Uid), PrivacySurface.Board);
        var roster = await privacy.FilterAsync(Rows, r => new PlayerRef(r.GovernorId, r.Uid), PrivacySurface.Roster);

        Assert.Equal(Rows.Length, board.Count);
        Assert.Equal(["here", "nobody"], roster.Select(r => r.Name));
        Assert.True(await privacy.MaskedAsync(new PlayerRef(Gone, null), PrivacySurface.Board));
        Assert.False(await privacy.MaskedAsync(new PlayerRef(Here, null), PrivacySurface.Board));
        Assert.False(await privacy.MaskedAsync(new PlayerRef(Gone, null), PrivacySurface.Roster)); // dropped, not masked
    }

    [Fact]
    public async Task The_defaults_mask_boards_and_rosters_and_drop_everything_else()
    {
        var privacy = new PlayerPrivacy(await RemovedAsync(), new Memory(new SiteSettings()));

        foreach (var surface in Enum.GetValues<PrivacySurface>())
        {
            var expected = surface is PrivacySurface.Board or PrivacySurface.Roster ? PrivacyModes.Mask : PrivacyModes.Drop;
            Assert.Equal(expected, await privacy.ModeAsync(surface));
        }
    }

    [Fact]
    public async Task Only_board_and_roster_can_be_changed_whatever_the_settings_hold()
    {
        // Surfaces with no user context (profile, notifications, bot, export, recap, feed) always drop.
        var privacy = new PlayerPrivacy(await RemovedAsync(), new Memory(new SiteSettings { PrivacySurfaceBoard = "drop", PrivacySurfaceRoster = "weird" }));

        Assert.Equal(PrivacyModes.Drop, await privacy.ModeAsync(PrivacySurface.Board));
        Assert.Equal(PrivacyModes.Mask, await privacy.ModeAsync(PrivacySurface.Roster)); // an unknown value falls back to the default
        foreach (var fixedSurface in new[] { PrivacySurface.Profile, PrivacySurface.Notification, PrivacySurface.Bot, PrivacySurface.Export, PrivacySurface.Recap, PrivacySurface.Feed })
        {
            Assert.False(PrivacyModes.IsEditable(fixedSurface));
            Assert.Equal(PrivacyModes.Drop, await privacy.ModeAsync(fixedSurface));
        }
    }

    [Fact]
    public async Task An_empty_list_filters_nothing_and_the_service_is_registered()
    {
        var privacy = _f.Services.GetRequiredService<IPlayerPrivacy>();
        Assert.Empty(await privacy.FilterAsync(Array.Empty<Row>(), r => new PlayerRef(r.GovernorId, r.Uid), PrivacySurface.Search));
        Assert.IsType<PlayerPrivacy>(privacy);
    }
}
