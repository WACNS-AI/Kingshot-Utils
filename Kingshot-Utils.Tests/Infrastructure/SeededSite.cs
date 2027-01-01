using Kingshot_Utils.Paging;
using System.Text.Json;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.BearHunt;
using Kingshot_Utils.Data;
using Kingshot_Utils.Diagnostics;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Features.GiftCodes;
using Kingshot_Utils.Features.GiftCodes.Runs;
using Kingshot_Utils.Features.History;
using Kingshot_Utils.Features.Images;
using Kingshot_Utils.Features.Transfers;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Keys;
using Kingshot_Utils.MightPulse.Site;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Admin;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Infrastructure;

/// <summary>
/// One site with one of everything a page needs, so a test can open any page and find real rows on it: a home kingdom
/// (1241, alliance NAM), stored players, an alliance with members, kingdom boards, a KvK with matchups, an event with an open
/// sign-up and a published lineup, a Bear Hunt, an active gift code, a claim run, a watchlist entry, a recorded error and a
/// website-log row. Jobs are off and the game's API is a <see cref="FakeMightPulseClient"/> loaded from the recorded fixtures,
/// so nothing reaches the network. Seeding goes through the app's own stores; raw inserts are used only where no store can
/// write the row (the image copy, the request-log row).
/// Use one per test class (<see cref="SeededSiteFixture"/>): booting and seeding take a few seconds.
/// </summary>
public sealed class SeededSite : IAsyncDisposable
{
    /// <summary>The player the fixtures describe (player_full.json); every profile page resolves to this player.</summary>
    public const string PlayerId = "183828662";

    public const string PlayerName = "ManOfSteel";
    public const string AllianceTag = "NAM";
    public const string AllianceName = "NewAgeMonarchs";
    public const int KingdomId = 1241;
    public const string BoardSlug = "personal_power";
    public const string TransfersMonth = "2026-11";
    public const string EventSlug = "swordland-showdown";

    /// <summary>The active gift code on the public list.</summary>
    public const string GiftCodeText = "KINGDOM2026";

    /// <summary>The data time the seeded KvK matchups claim; any fixed value works, it only has to stay the same.</summary>
    public static readonly DateTimeOffset KvkMatchupsDataTime = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>Display name of the signed-in user (<see cref="UserAsync"/>).</summary>
    public const string UserName = "Seeded Visitor";

    /// <summary>Sign-in identity of that user; <see cref="UserAsync"/> signs in as this account again each time.</summary>
    public static readonly ExternalIdentity UserIdentity = new("Google", "seeded-visitor", UserName, "seeded@example.test", true, null);

    /// <summary>A second account that holds the governor id <see cref="HeldPlayerId"/> (the target of the user's ID claim).</summary>
    public const string HeldPlayerId = "100000009";

    /// <summary>A 32-hex trace id that has a request, an error and a log line recorded.</summary>
    public const string TraceId = "abcdef0123456789abcdef0123456789";

    private const string SeededImageSource = "https://example.test/seeded.png";

    private readonly Dictionary<string, string> _routeValues = new();

    private SeededSite(SiteFactory factory, FakeMightPulseClient mightPulse)
    {
        Factory = factory;
        MightPulse = mightPulse;
    }

    public SiteFactory Factory { get; }

    /// <summary>The fake game API behind the site; a test may change what it answers.</summary>
    public FakeMightPulseClient MightPulse { get; }

    /// <summary>Id of the signed-in user's account.</summary>
    public long UserId { get; private set; }

    /// <summary>Code of the seeded event (the address is <c>/sign-ups/{code}</c>).</summary>
    public string SignupCode { get; private set; } = "";

    public long EventId { get; private set; }
    public long HuntId { get; private set; }

    /// <summary>A draft changelog entry (S3-d): its admin edit page has an id to open, and a draft draws no "new" dots.</summary>
    public long ChangelogEntryId { get; private set; }
    public long GiftCodeId { get; private set; }
    public long ClaimRunId { get; private set; }

    /// <summary>
    /// The value of each route parameter (or query value) the route catalog needs, keyed <c>"&lt;template&gt;:&lt;name&gt;"</c>
    /// because one name means different things on different routes (<c>id</c> is a hunt, an event, a player ...).
    /// </summary>
    public IReadOnlyDictionary<string, string> RouteValues => _routeValues;

    public Task<AdminSession> OwnerAsync() => AdminSession.SignedInAsync(Factory);

    public Task<UserSession> UserAsync() => UserSession.SignedInAsync(Factory, UserIdentity);

    /// <summary>A client with no cookies that does not follow redirects.</summary>
    public HttpClient Guest() =>
        Factory.CreateClient(
            new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = Factory.ClientOptions.BaseAddress }
        );

    public static async Task<SeededSite> CreateAsync(Action<SiteFactory>? configure = null)
    {
        var fake = new FakeMightPulseClient();
        LoadFixtures(fake);
        var factory = TestSignInStartupFilter
            .UseTestSignIn(new SiteFactory())
            .WithConfig("Jobs:Enabled", "false")
            .ConfigureTestServices(s =>
            {
                s.AddSingleton<IMightPulseClient>(fake);
                s.AddSingleton<IMightPulseClientFactory>(new FakeMightPulseClientFactory(fake));
                s.AddSingleton<IApiKeyStore>(new FakeApiKeyStore().Add(1));
            });
        configure?.Invoke(factory);
        var site = new SeededSite(factory, fake);
        try
        {
            factory.StartServer(); // boot; unlike the Server property, this also works when the site was set up with UseKestrel
            await site.SeedAsync();
        }
        catch
        {
            await site.DisposeAsync();
            throw;
        }

        return site;
    }

    public ValueTask DisposeAsync()
    {
        Factory.Dispose();
        return ValueTask.CompletedTask;
    }

    private static void LoadFixtures(FakeMightPulseClient fake)
    {
        fake.Player.Returns(TestFixtures.Load<PlayerDto>("player_full.json"));
        fake.PlayersBatch.Returns(TestFixtures.Load<PlayersBatchDto>("players_batch.json"));
        fake.Alliance.Returns(TestFixtures.Load<AllianceDto>("alliance_full.json"));
        fake.AllianceMembers.Returns(TestFixtures.Load<AllianceMembersDto>("alliance_members_full.json"));
        fake.Kingdoms.Returns(TestFixtures.Load<KingdomPage>("kingdoms_page.json"));
        fake.Kingdom.Returns(TestFixtures.Load<KingdomDetailDto>("kingdom_boards.json"));
        fake.Ranks.Returns(TestFixtures.Load<RanksDto>("ranks_personal_power.json"));
        fake.Events.Returns(TestFixtures.Load<KingdomEventsDto>("events.json"));
        fake.Kvk.Returns(TestFixtures.Load<KvkDto>("kvk.json"));
        fake.KvkScores.Returns(TestFixtures.Load<KvkScoresDto>("kvk_scores.json"));
        // The live client always says when its data was taken. A stub without one makes every view rewrite the whole
        // matchup table, a path production does not take, so the seeded matchups carry a fixed data time: a view then
        // reads the stored copy, as it does on the live site.
        fake.KvkMatchups.Result = new(
            MightPulseStatus.Ok,
            TestFixtures.Load<KvkMatchupsDto>("kvk_matchups.json"),
            DataTime: KvkMatchupsDataTime
        );
        fake.Usage.Returns(TestFixtures.Load<UsageDto>("usage.json"));
    }

    private T Get<T>()
        where T : notnull => Factory.Services.GetRequiredService<T>();

    private async Task SeedAsync()
    {
        var settings = Get<ISiteSettingsService>();
        // The home kingdom and alliance, and the claim form switched on (it needs the owner's contact governor id).
        await settings.SaveAsync(
            (await settings.GetAsync()) with
            {
                HomeKingdomId = KingdomId,
                HomeAllianceTag = AllianceTag,
                ClaimsEnabled = true,
                ClaimContactGovernorId = "100000001",
            }
        );

        // Players known to the game API, so sign-ups verify and have a power to place them by.
        var members = new[] { "100000001", "100000002", "100000003", "100000004", "100000005", "100000006" };
        for (var i = 0; i < members.Length; i++)
            KnowPlayer(members[i], $"Seed Member {i + 1}", 2_000_000_000L - i * 100_000_000L);

        await SeedAccountsAsync();
        await SeedStoredPlayersAsync();
        await SeedStoredAllianceAsync();
        await SeedEventAsync(members);
        await SeedBearHuntAsync(members);
        ChangelogEntryId = await Get<Kingshot_Utils.Features.Changelog.ChangelogStore>()
            .InsertAsync(
                new Kingshot_Utils.Features.Changelog.ChangelogEntry(
                    0,
                    DateTime.UtcNow.AddDays(7),
                    false,
                    "new",
                    null,
                    null,
                    new Dictionary<string, string> { ["en"] = "Seeded draft" },
                    new Dictionary<string, string>(),
                    null,
                    null,
                    DateTime.UtcNow,
                    DateTime.UtcNow
                )
            );
        await SeedGiftCodeAndRunAsync();
        await SeedWatchlistAsync();
        await SeedDiagnosticsAsync();
        await SeedTransfersAsync();
        var imageHash = await SeedImageAsync(SeededImageSource);
        await SeedFixtureImagesAsync();
        var claimId = await SeedClaimAsync();
        await SeedRemovalsAsync();
        var (attemptId, attemptImageId) = await SeedVerificationImageAsync();
        BuildRouteValues(imageHash, claimId, attemptId, attemptImageId);
    }

    /// <summary>A finished (not waiting) verification attempt with one saved picture, so the owner-only image route has a file to serve and the queue stays as it was.</summary>
    private async Task<(long AttemptId, long ImageId)> SeedVerificationImageAsync()
    {
        var db = Get<Kingshot_Utils.Data.IMySqlDb>();
        var attempt = await db.ExecuteScalarAsync<long>(
            "INSERT INTO verification_attempts (user_id, governor_id, method, code, status, created_utc, expires_utc, decided_utc) "
                + "VALUES (@u, '100000001', 'screenshot', 'SEED', 'passed', UTC_TIMESTAMP(6), DATE_ADD(UTC_TIMESTAMP(6), INTERVAL 1 DAY), UTC_TIMESTAMP(6)); SELECT LAST_INSERT_ID();",
            new { u = UserId }
        );
        var image = await db.ExecuteScalarAsync<long>(
            "INSERT INTO verification_images (attempt_id, ord, content_type, bytes, created_utc, delete_after_utc) "
                + "VALUES (@a, 0, 'image/png', @b, UTC_TIMESTAMP(6), DATE_ADD(UTC_TIMESTAMP(6), INTERVAL 1 DAY)); SELECT LAST_INSERT_ID();",
            new { a = attempt, b = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==") }
        );
        return (attempt, image);
    }

    /// <summary>
    /// The transfers feed on, with two settled transfers and in the newer one two groups, so the pages have both pickers. The newer
    /// one's first group holds the home kingdom and its one arrival: the pages show it from the store and never ask the source.
    /// </summary>
    private async Task SeedTransfersAsync()
    {
        var enabled = await Get<ISettings>().SetAsync(TransferSettings.Enabled.Key, "true", "test");
        if (!enabled.Ok)
            throw new InvalidOperationException("Switching the transfers feed on failed.");
        var store = Get<TransferStore>();
        var now = DateTime.UtcNow;
        var group = new TransferGroupRow(6, 1200, 1300, null);
        var second = new TransferGroupRow(7, 1301, 1400, null);
        await store.SaveIndexAsync(
            [
                new TransferWindow(TransfersMonth, null, now.AddDays(-15), now.AddDays(-10), false, [group, second]),
                new TransferWindow("2026-09", null, now.AddDays(-75), now.AddDays(-70), false, [group]),
            ],
            now,
            default
        );
        await store.SaveGroupAsync(TransfersMonth, second, [], null, now, default);
        await store.SaveGroupAsync("2026-09", group, [], null, now, default);
        await store.SaveGroupAsync(
            TransfersMonth,
            group,
            [new TransferMove(1, 100000001, "Seed Mover", AllianceTag, 1_000_000, 30, KingdomId + 1, KingdomId, now.AddDays(-11))],
            null,
            now,
            default
        );
    }

    private void KnowPlayer(string governorId, string name, long power) =>
        MightPulse.Players[governorId] = new MightPulseResult<PlayerDto>(
            MightPulseStatus.Ok,
            new PlayerDto
            {
                GovernorId = long.Parse(governorId, System.Globalization.CultureInfo.InvariantCulture),
                Player = new PlayerBaseDto
                {
                    GovernorId = long.Parse(governorId, System.Globalization.CultureInfo.InvariantCulture),
                    NickName = name,
                    Kid = KingdomId,
                    Power = power,
                    Alliance = new PlayerAllianceDto { Abbr = AllianceTag },
                },
            }
        );

    private async Task SeedAccountsAsync()
    {
        var user = await UserAsync();
        UserId = user.UserId!.Value;
        // A second account holds an id, so the user can open the form that claims it.
        var holder = await UserSession.SignedInAsync(
            Factory,
            new ExternalIdentity("Google", "seeded-holder", "Seeded Holder", "holder@example.test", true, null)
        );
        var link = await Get<GovernorLinkStore>().LinkAsync(holder.UserId!.Value, HeldPlayerId);
        if (link is not GovernorLinkResult.Linked)
            throw new InvalidOperationException($"Seeding the held player id failed: {link}.");
    }

    /// <summary>
    /// Stores the home alliance's copy, which the alliance search indexes (a copy saved through the store is indexed, and an
    /// alliance the site has never stored is not found by name or tag).
    /// </summary>
    private async Task SeedStoredAllianceAsync()
    {
        var fixture = TestFixtures.Load<AllianceDto>("alliance_full.json");
        await Get<StoredResourceStore>()
            .SaveAsync(
                new StoredCopy(
                    $"alliance:{KingdomId}:{AllianceTag}",
                    JsonSerializer.Serialize(fixture, MightPulseJson.Options),
                    MightPulseStatus.Ok,
                    DateTimeOffset.UtcNow,
                    0,
                    null,
                    null
                )
            );
    }

    private async Task SeedStoredPlayersAsync()
    {
        var store = Get<StoredResourceStore>();
        var fixture = TestFixtures.Load<PlayerDto>("player_full.json");
        await store.SaveAsync(
            new StoredCopy(
                $"player:governor:{PlayerId}",
                JsonSerializer.Serialize(fixture, MightPulseJson.Options),
                MightPulseStatus.Ok,
                DateTimeOffset.UtcNow,
                0,
                null,
                null
            )
        );
    }

    private async Task SeedEventAsync(string[] members)
    {
        var types = Get<EventTypeStore>();
        var events = Get<EventStore>();
        var signups = Get<SignupService>();
        var lineups = Get<LineupService>();
        var type = (await types.FindBySlugAsync(EventSlug))!;
        var ev =
            await events.CreateAsync(type, DateTime.UtcNow.AddHours(72), null, false)
            ?? throw new InvalidOperationException("Seeding the event failed.");
        foreach (var gid in members)
        {
            var outcome = await signups.AddByOwnerAsync(ev, type, new SignupInput(gid, [18, 19], null, null, null, null));
            if (outcome.Result != SignupResult.Saved)
                throw new InvalidOperationException($"Seeding sign-up {gid} failed: {outcome.Result}.");
        }

        await lineups.SuggestAsync(ev, type);
        await lineups.SetPublishedAsync(ev, true);
        ev = (await events.GetAsync(ev.Id))!;
        EventId = ev.Id;
        SignupCode = ev.Code;
        SignupId = (await signups.ListAsync(ev.Id))[0].Id;
    }

    public long SignupId { get; private set; }

    private async Task SeedBearHuntAsync(string[] members)
    {
        var store = Get<BearHuntStore>();
        var settings = await Get<ISiteSettingsService>().GetAsync();
        var hunt = await store.CreateAsync(DateTime.UtcNow.AddDays(1), 1, "Seeded hunt", null);
        foreach (var gid in members.Take(3))
            await store.AddAsync(hunt.Id, null, gid, settings);
        HuntId = hunt.Id;

        // A finished hunt with results and long names, so the ranking tables have rows (and phone layouts have something wide to hold).
        var past = await store.CreateAsync(DateTime.UtcNow.AddDays(-3), 2, null, null);
        string[] names = ["Seeded Example Player With A Very Long Display Name", "Another Example Name That Keeps On Going", "Short"];
        foreach (var name in names)
            await store.AddAsync(past.Id, name, null, settings);
        var lines = await store.EntriesAsync(past.Id);
        await store.SaveEntriesAsync(past, lines.Select((e, i) => new EntryEdit(e.Id, true, true, (3 - i) * 1_500_000_000L, i + 1, i + 1)).ToList());
    }

    private async Task SeedGiftCodeAndRunAsync()
    {
        var codes = Get<GiftCodeStore>();
        var added = await codes.AddByOwnerAsync(GiftCodeText, null);
        if (added != AddResult.Added)
            throw new InvalidOperationException($"Seeding the gift code failed: {added}.");
        GiftCodeId = (await codes.FindAsync(GiftCodeText))!.Id;
        var run = await Get<ClaimRunStore>().TryStartAsync(UserId, PlayerId, [(GiftCodeId, GiftCodeText)], false, CancellationToken.None);
        ClaimRunId = run ?? throw new InvalidOperationException("Seeding the claim run failed.");
    }

    private async Task SeedWatchlistAsync()
    {
        var watchlist = Get<WatchlistStore>();
        await watchlist.AddPlayerAsync(long.Parse(PlayerId, System.Globalization.CultureInfo.InvariantCulture), null, null);
        await watchlist.AddAllianceAsync(KingdomId, AllianceTag, null, null);
    }

    private async Task SeedDiagnosticsAsync()
    {
        var db = Get<IMySqlDb>();
        var now = DateTime.UtcNow;
        await db.ExecuteAsync(
            "INSERT INTO request_log (utc, method, path, status, duration_ms, device, is_bot, is_static, is_owner, trace_id) "
                + "VALUES (@now, 'GET', '/players/42', 500, 12, 'desktop', 0, 0, 0, @t)",
            new { now, t = TraceId }
        );
        await db.ExecuteAsync(
            "INSERT INTO app_log (utc, level, category, message, trace_id) VALUES (@now, 'Warning', 'Kingshot_Utils.Seed', 'seeded-log-line', @t)",
            new { now, t = TraceId }
        );
        var errors = Get<ErrorLog>();
        await errors.RecordAsync(new InvalidOperationException("seeded-failure"), TraceId, "request", null, CancellationToken.None);
        ErrorId = (await errors.SearchAsync(null, null, KeysetRequest.FirstPage(50), CancellationToken.None)).Rows[0].Id;

        var siteLog = Get<SiteRequestLog>();
        siteLog.Record(
            new SiteRequest(
                0,
                now,
                "test",
                $"player:governor:{PlayerId}",
                SiteRequestStep.Read,
                "GET",
                "https://mightpulse.com/api/players/1",
                "ua",
                SiteOutcome.Ok,
                200,
                null,
                null,
                0,
                20,
                100,
                "application/json",
                null,
                null,
                TraceId
            )
        );
        await siteLog.FlushAsync();
        SiteLogId = (await siteLog.SearchAsync(new SiteRequestFilter(), KeysetRequest.FirstPage(50), CancellationToken.None)).Rows[0].Id;
    }

    public long ErrorId { get; private set; }
    public long SiteLogId { get; private set; }

    /// <summary>
    /// Stores a copy of every picture the recorded API fixtures name. The site serves a stored picture and answers 404 for one it
    /// has not stored, and the test site cannot fetch from the net, so each page would show broken pictures and console errors.
    /// </summary>
    private async Task SeedFixtureImagesAsync()
    {
        // Pictures the fixtures name by full address, and the game's own icons, which the fixtures name by path under the
        // MightPulse API host (that is where the site looks for them).
        var fullAddress = new System.Text.RegularExpressions.Regex(@"https://[^""\s]+?\.(?:png|jpe?g|webp|gif)");
        var iconPath = new System.Text.RegularExpressions.Regex(@"""(/assets/[^""\s]+?\.(?:png|jpe?g|webp|gif))""");
        var texts = Directory
            .EnumerateFiles(Path.Combine(AppContext.BaseDirectory, "Fixtures"), "*.json")
            .Select(file => File.ReadAllText(file))
            .ToList();
        var sources = texts
            .SelectMany(text => fullAddress.Matches(text).Select(m => m.Value))
            .Concat(texts.SelectMany(text => iconPath.Matches(text).Select(m => "https://api.mightpulse.com" + m.Groups[1].Value)))
            .Distinct(StringComparer.Ordinal);
        foreach (var source in sources)
            await SeedImageAsync(source);
    }

    /// <summary>Stores a small image copy (there is no store method that writes one without fetching it), returns its hash.</summary>
    private async Task<string> SeedImageAsync(string source)
    {
        var hash = ImageStore.Hash(source);
        byte[] png = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg=="
        );
        var now = DateTime.UtcNow;
        await Get<IMySqlDb>()
            .ExecuteAsync(
                "INSERT INTO images (hash, source_url, content_type, bytes, size_bytes, fetched_utc, failed_utc, created_utc) "
                    + "VALUES (@hash, @source, 'image/png', @bytes, @size, @now, NULL, @now)",
                new
                {
                    hash,
                    source,
                    bytes = png,
                    size = png.Length,
                    now,
                }
            );
        return hash;
    }

    /// <summary>One pending removal request and one removed player (ids of nobody else on the site), so the owner's Removals page has rows.</summary>
    private async Task SeedRemovalsAsync()
    {
        var removals = Get<Kingshot_Utils.Features.SitePages.PlayerRemovals>();
        await removals.RequestAsync("100000777", "someone@example.test", "Please remove my profile.", null);
        var done = (await removals.RequestAsync("100000778", null, "Already handled.", null)).RequestId;
        await removals.AcceptAsync(done, null);
    }

    /// <summary>The user's open claim on the held id, with a one-pixel screenshot.</summary>
    private async Task<long> SeedClaimAsync()
    {
        byte[] png = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg=="
        );
        var holder = await Get<GovernorLinkStore>().HolderOfAsync(HeldPlayerId);
        var claim = await Get<GovernorClaimStore>().CreateAsync(HeldPlayerId, UserId, holder, "seeded claim", png, "image/png");
        return claim.Id;
    }

    private void BuildRouteValues(string imageHash, long claimId, long attemptId, long attemptImageId)
    {
        string I(long v) => v.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var v = _routeValues;
        void Set(string template, string name, string value) => v[$"{template}:{name}"] = value;

        Set("alliances/{kid:int}/{tag}", "kid", I(KingdomId));
        Set("alliances/{kid:int}/{tag}", "tag", AllianceTag);
        Set("alliances/{kid:int}/{tag}/roster.csv", "kid", I(KingdomId));
        Set("alliances/{kid:int}/{tag}/roster.csv", "tag", AllianceTag);
        Set("alliances/compare", "a", $"{KingdomId}:{AllianceTag}");
        Set("alliances/compare", "b", $"{KingdomId}:ULU");
        Set("alliances/lookup", "kid", I(KingdomId));
        Set("alliances/lookup", "tag", AllianceTag);
        Set("alliances/search", "q", "New");
        Set("alliances/suggest", "q", "New");
        Set("bear-hunt/{id:long}", "id", I(HuntId));
        Set("claims/run/{id:long}", "id", I(ClaimRunId));
        Set("history/quiet", "a", $"{KingdomId}/{AllianceTag}");
        Set("img/{hash}", "hash", imageHash);
        Set("kingdoms/{kid:int}", "kid", I(KingdomId));
        Set("kingdoms/{kid:int}/boards", "kid", I(KingdomId));
        Set("kingdoms/{kid:int}/boards", "slug", BoardSlug);
        Set("kingdoms/{kid:int}/boards/{slug}", "kid", I(KingdomId));
        Set("kingdoms/{kid:int}/boards/{slug}", "slug", BoardSlug);
        Set("kingdoms/{kid:int}/transfers", "kid", I(KingdomId));
        Set("transfers/{month}", "month", TransfersMonth);
        Set("kingdoms/go", "kid", I(KingdomId));
        Set("kvk/{kid:int}", "kid", I(KingdomId));
        Set("kvk/{kid:int}/opponent", "kid", I(KingdomId));
        Set("kvk/go", "kid", I(KingdomId));
        Set("players/{id}", "id", PlayerId);
        Set("players/{id}/changes", "id", PlayerId);
        Set("og/player/{id}.png", "id", PlayerId);
        Set("og/alliance/{kid:int}/{tag}.png", "kid", I(KingdomId));
        Set("og/alliance/{kid:int}/{tag}.png", "tag", AllianceTag);
        Set("admin/alliances/{kid:int}/{tag}/accent", "kid", I(KingdomId));
        Set("admin/alliances/{kid:int}/{tag}/accent", "tag", AllianceTag);
        Set("players/compare", "ids", $"{PlayerId},100000001");
        Set("players/lookup", "id", PlayerId);
        Set("players/search", "q", "Seed");
        Set("players/suggest", "q", "Seed");
        Set("intel/suggest", "q", "Seed");
        Set("refresh/status", "resourceKey", $"player:governor:{PlayerId}");
        Set("share/chat/{kind}/{key}", "kind", "giftcodes");
        Set("share/chat/{kind}/{key}", "key", "all");
        Set("sign-ups/{code}", "code", SignupCode);
        Set("sign-ups/{code}/lineup", "code", SignupCode);
        Set("sign-ups/{code}/lineup/qr.svg", "code", SignupCode);
        Set("sign-ups/{code}/qr.svg", "code", SignupCode);
        Set("sign-ups/next/{slug}", "slug", EventSlug);
        Set("status/{code:int}", "code", "404");
        // A well-formed set-password token (43 URL-safe characters) that no link has: the page shows "link not valid".
        Set("account/set-password/{token}", "token", new string('A', 43));
        // A well-formed removal receipt token (43 URL-safe characters) that no request has: the status page's 404.
        Set("privacy/removal/{token}", "token", new string('A', 43));
        Set("account/claim", "id", HeldPlayerId);

        Set("admin/game-data/{slug}", "slug", "building-costs");
        Set("admin/game-data/{slug}/import", "slug", "building-costs");
        Set("admin/game-data/{slug}/export.csv", "slug", "building-costs");
        Set("admin/bear-hunt/{id:long}", "id", I(HuntId));
        Set("admin/changelog/{id:long}", "id", I(ChangelogEntryId));
        Set("admin/bear-hunt/{id:long}/import", "id", I(HuntId));
        Set("admin/claims/{id:long}/screenshot", "id", I(claimId));
        Set("admin/claims/attempts/{id:long}/image/{imageId:long}", "id", I(attemptId));
        Set("admin/claims/attempts/{id:long}/image/{imageId:long}", "imageId", I(attemptImageId));
        Set("admin/errors/{id:long}", "id", I(ErrorId));
        Set("admin/event-types/{id:long}", "id", I(1));
        Set("admin/events/{id:long}", "id", I(EventId));
        Set("admin/events/{id:long}/signups.csv", "id", I(EventId));
        Set("admin/events/{id:long}/signups/{signupId:long}", "id", I(EventId));
        Set("admin/events/{id:long}/signups/{signupId:long}", "signupId", I(SignupId));
        Set("admin/gift-redeem/code/{codeId:long}/claims", "codeId", I(GiftCodeId));
        Set("admin/site-log/{id:long}", "id", I(SiteLogId));
        Set("admin/trace/{traceId}", "traceId", TraceId);
    }
}

/// <summary>Boots one <see cref="SeededSite"/> per test class: <c>IClassFixture&lt;SeededSiteFixture&gt;</c>.</summary>
public sealed class SeededSiteFixture : IAsyncLifetime
{
    private SeededSite? _site;

    public SeededSite Site => _site ?? throw new InvalidOperationException("The seeded site has not started yet.");

    public async Task InitializeAsync() => _site = await SeededSite.CreateAsync();

    async Task IAsyncLifetime.DisposeAsync()
    {
        if (_site is not null)
            await _site.DisposeAsync();
    }
}
