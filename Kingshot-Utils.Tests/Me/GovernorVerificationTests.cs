using Kingshot_Utils.Data;
using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.Me;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Me;

/// <summary>The verification store (S1-1): idempotent grant, revoke, the "still the linked ID" rule, claim approval hooks, events and the backfill.</summary>
public sealed class GovernorVerificationTests : IDisposable
{
    private const string G1 = "910000001";
    private const string G2 = "910000002";
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, .. new byte[64]];

    private readonly SiteFactory _f = new();
    private readonly Events _events = new();

    public GovernorVerificationTests()
    {
        _f.ConfigureTestServices(s =>
        {
            s.AddSingleton(_events);
            s.AddTransient<IDomainEventHandler<GovernorVerified>, Rec<GovernorVerified>>();
            s.AddTransient<IDomainEventHandler<GovernorVerificationRevoked>, Rec<GovernorVerificationRevoked>>();
            s.AddTransient<IDomainEventHandler<GovernorLinked>, Rec<GovernorLinked>>();
            s.AddTransient<IDomainEventHandler<GovernorUnlinked>, Rec<GovernorUnlinked>>();
        });
    }

    public void Dispose() => _f.Dispose();

    private sealed class Events
    {
        public List<IDomainEvent> All { get; } = [];
    }

    private sealed class Rec<T>(Events events) : IDomainEventHandler<T>
        where T : IDomainEvent
    {
        public Task HandleAsync(T e, CancellationToken ct)
        {
            lock (events.All)
                events.All.Add(e);
            return Task.CompletedTask;
        }
    }

    private IMySqlDb Db => _f.Services.GetRequiredService<IMySqlDb>();
    private IGovernorVerification Verification => _f.Services.GetRequiredService<IGovernorVerification>();
    private GovernorLinkStore Links => _f.Services.GetRequiredService<GovernorLinkStore>();
    private GovernorClaimStore Claims => _f.Services.GetRequiredService<GovernorClaimStore>();

    private async Task<long> UserAsync(string name)
    {
        // Touching the services first makes the factory start the app (and migrate) before the raw SQL.
        _ = Db;
        return await Db.ExecuteScalarAsync<long>(
            "INSERT INTO users (display_name, security_stamp, created_utc) VALUES (@name, REPEAT('a', 32), UTC_TIMESTAMP(6)); SELECT LAST_INSERT_ID();",
            new { name = "GV " + name }
        );
    }

    private async Task CleanAsync(params long[] users)
    {
        foreach (var u in users)
            await Db.ExecuteAsync("DELETE FROM users WHERE id = @u", new { u });
    }

    private List<T> Raised<T>()
        where T : IDomainEvent
    {
        lock (_events.All)
            return _events.All.OfType<T>().ToList();
    }

    [Fact]
    public async Task Verified_needs_a_row_and_the_pair_to_still_be_the_linked_one()
    {
        var u = await UserAsync("a");
        try
        {
            await Verification.GrantAsync(u, G1, VerificationMethods.Owner);
            Assert.False(await Verification.IsVerifiedAsync(u, G1)); // not linked yet
            Assert.Null(await Verification.GetAsync(u));

            await Links.LinkAsync(u, G1);
            Assert.True(await Verification.IsVerifiedAsync(u, G1));
            Assert.False(await Verification.IsVerifiedAsync(u, G2));
            var info = await Verification.GetAsync(u);
            Assert.Equal(G1, info!.GovernorId);
            Assert.Equal(VerificationMethods.Owner, info.Method);

            await Links.LinkAsync(u, G2); // switching stops it counting, without revoking
            Assert.False(await Verification.IsVerifiedAsync(u, G1));
            Assert.Null(await Verification.GetAsync(u));

            await Links.LinkAsync(u, G1); // linking back restores it
            Assert.True(await Verification.IsVerifiedAsync(u, G1));

            await Links.UnlinkAsync(u);
            Assert.Null(await Verification.GetAsync(u));
            Assert.Null(await Db.ExecuteScalarAsync<string?>("SELECT revoked_reason FROM governor_verifications WHERE user_id = @u AND governor_id = @G1", new { u, G1 }));
        }
        finally
        {
            await CleanAsync(u);
        }
    }

    [Fact]
    public async Task Grant_is_an_idempotent_upsert_that_records_method_and_source_claim()
    {
        var u = await UserAsync("b");
        try
        {
            await Links.LinkAsync(u, G1);
            await Verification.GrantAsync(u, G1, VerificationMethods.Claim, 7);
            await Verification.GrantAsync(u, G1, VerificationMethods.Claim, 7);
            Assert.Equal(1, await Db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM governor_verifications WHERE user_id = @u", new { u }));

            await Verification.GrantAsync(u, G1, VerificationMethods.RenameCode); // method replaced, claim id cleared
            var info = await Verification.GetAsync(u);
            Assert.Equal(VerificationMethods.RenameCode, info!.Method);
            Assert.Null(info.SourceClaimId);
            Assert.Equal(1, await Db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM governor_verifications WHERE user_id = @u", new { u }));
            Assert.Equal(3, Raised<GovernorVerified>().Count(e => e.UserId == u)); // also when only the method changed
            Assert.Equal(VerificationMethods.RenameCode, Raised<GovernorVerified>().Last(e => e.UserId == u).Method);
        }
        finally
        {
            await CleanAsync(u);
        }
    }

    [Fact]
    public async Task Grant_rejects_an_unknown_method()
    {
        var u = await UserAsync("c");
        try
        {
            await Assert.ThrowsAsync<ArgumentException>(() => Verification.GrantAsync(u, G1, "magic"));
            await Assert.ThrowsAsync<ArgumentException>(() => Verification.RevokeAsync(u, G1, "because"));
        }
        finally
        {
            await CleanAsync(u);
        }
    }

    [Fact]
    public async Task Revoke_clears_it_once_raises_the_event_once_and_a_new_grant_restores_it()
    {
        var u = await UserAsync("d");
        try
        {
            await Links.LinkAsync(u, G1);
            await Verification.RevokeAsync(u, G1, VerificationRevokeReasons.Owner); // nothing to revoke: no-op, no event
            Assert.Empty(Raised<GovernorVerificationRevoked>().Where(e => e.UserId == u));

            await Verification.GrantAsync(u, G1, VerificationMethods.Screenshot);
            await Verification.RevokeAsync(u, G1, VerificationRevokeReasons.Owner);
            await Verification.RevokeAsync(u, G1, VerificationRevokeReasons.Owner);
            Assert.False(await Verification.IsVerifiedAsync(u, G1));
            Assert.Equal("owner", await Db.ExecuteScalarAsync<string>("SELECT revoked_reason FROM governor_verifications WHERE user_id = @u", new { u }));
            Assert.Single(Raised<GovernorVerificationRevoked>(), e => e.UserId == u && e.Reason == "owner");

            await Verification.GrantAsync(u, G1, VerificationMethods.Owner);
            Assert.True(await Verification.IsVerifiedAsync(u, G1));
            Assert.Null(await Db.ExecuteScalarAsync<string?>("SELECT revoked_reason FROM governor_verifications WHERE user_id = @u", new { u }));
        }
        finally
        {
            await CleanAsync(u);
        }
    }

    [Fact]
    public async Task Granting_an_ID_revokes_every_other_accounts_active_row_as_superseded()
    {
        var a = await UserAsync("e1");
        var b = await UserAsync("e2");
        try
        {
            await Links.LinkAsync(a, G1);
            await Verification.GrantAsync(a, G1, VerificationMethods.Owner);
            await Verification.GrantAsync(b, G1, VerificationMethods.Owner);

            Assert.Equal("superseded", await Db.ExecuteScalarAsync<string>("SELECT revoked_reason FROM governor_verifications WHERE user_id = @a", new { a }));
            Assert.Equal(1, await Db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM governor_verifications WHERE governor_id = @G1 AND revoked_utc IS NULL", new { G1 }));
            Assert.Single(Raised<GovernorVerificationRevoked>(), e => e.UserId == a && e.Reason == "superseded");
        }
        finally
        {
            await CleanAsync(a, b);
        }
    }

    [Fact]
    public async Task Approving_a_claim_verifies_the_claimant_with_the_claim_id_and_revokes_the_loser()
    {
        var holder = await UserAsync("f1");
        var claimant = await UserAsync("f2");
        try
        {
            await Links.LinkAsync(holder, G1);
            await Verification.GrantAsync(holder, G1, VerificationMethods.Owner);
            var claim = await Claims.CreateAsync(G1, claimant, holder, null, Png, "image/png");
            Assert.False(await Verification.IsVerifiedAsync(claimant, G1)); // an open claim proves nothing

            Assert.Equal(ClaimDecisionResult.Done, await Claims.ApproveAsync(claim.Id, null));

            var info = await Verification.GetAsync(claimant);
            Assert.Equal((G1, VerificationMethods.Claim, (long?)claim.Id), (info!.GovernorId, info.Method, info.SourceClaimId));
            Assert.False(await Verification.IsVerifiedAsync(holder, G1));
            Assert.Equal("claimed-away", await Db.ExecuteScalarAsync<string>("SELECT revoked_reason FROM governor_verifications WHERE user_id = @holder", new { holder }));
            Assert.Single(Raised<GovernorVerified>(), e => e.UserId == claimant && e.Method == "claim");
            Assert.Single(Raised<GovernorVerificationRevoked>(), e => e.UserId == holder && e.Reason == "claimed-away");
            Assert.Single(Raised<GovernorUnlinked>(), e => e.UserId == holder && e.GovernorId == G1);

            Assert.Equal(ClaimDecisionResult.NotOpen, await Claims.ApproveAsync(claim.Id, null)); // no second grant or events
            Assert.Single(Raised<GovernorVerified>(), e => e.UserId == claimant);
        }
        finally
        {
            await CleanAsync(holder, claimant);
        }
    }

    [Fact]
    public async Task Link_and_unlink_raise_events_only_when_something_changed()
    {
        var u = await UserAsync("g");
        try
        {
            await Links.LinkAsync(u, G1);
            await Links.LinkAsync(u, G1); // already linked
            await Links.LinkAsync(u, G2); // replaces G1
            await Links.UnlinkAsync(u);
            await Links.UnlinkAsync(u); // nothing to unlink

            Assert.Equal([G1, G2], Raised<GovernorLinked>().Where(e => e.UserId == u).Select(e => e.GovernorId));
            Assert.Equal([G1, G2], Raised<GovernorUnlinked>().Where(e => e.UserId == u).Select(e => e.GovernorId));
        }
        finally
        {
            await CleanAsync(u);
        }
    }

    [Fact]
    public async Task Deleting_the_account_deletes_its_verifications()
    {
        var u = await UserAsync("h");
        await Verification.GrantAsync(u, G1, VerificationMethods.Owner);
        await CleanAsync(u);
        Assert.Equal(0, await Db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM governor_verifications WHERE user_id = @u", new { u }));
    }

    [Fact]
    public async Task Backfill_turns_approved_claims_still_held_into_claim_verifications()
    {
        var kept = await UserAsync("i1");
        var lost = await UserAsync("i2");
        var open = await UserAsync("i3");
        try
        {
            _ = Db;
            var assembly = typeof(IMySqlDb).Assembly;
            var resource = assembly.GetManifestResourceNames().Single(n => n.EndsWith(".Data.Migrations.0055_governor_verifications.sql", StringComparison.Ordinal));
            using var reader = new StreamReader(assembly.GetManifestResourceStream(resource)!);
            var script = await reader.ReadToEndAsync();
            // kept: approved twice for the same ID and still linked; lost: approved but no longer linked; open: not approved.
            long Claim(long user, string g, string status, string decided) =>
                Db.ExecuteScalarAsync<long>(
                    $"INSERT INTO governor_claims (governor_id, claimant_user_id, code, screenshot_type, status, created_utc, decided_utc) VALUES (@g, @user, 'ABCDEF', 'image/png', @status, UTC_TIMESTAMP(6), {decided}); SELECT LAST_INSERT_ID();",
                    new { g, user, status }
                ).GetAwaiter().GetResult();
            Claim(kept, G1, "approved", "'2026-01-01 00:00:00'");
            var second = Claim(kept, G1, "approved", "'2026-02-01 00:00:00'");
            Claim(lost, G2, "approved", "'2026-01-01 00:00:00'");
            Claim(open, "910000003", "open", "NULL");
            await Links.LinkAsync(kept, G1);
            await Links.LinkAsync(open, "910000003");

            var insertAt = script.IndexOf("INSERT INTO governor_verifications", StringComparison.Ordinal);
            await Db.ExecuteAsync(script[insertAt..]);

            var rows = await Db.QueryAsync<(long UserId, string Method, long SourceClaimId)>(
                "SELECT user_id AS UserId, method AS Method, source_claim_id AS SourceClaimId FROM governor_verifications WHERE user_id IN (@kept, @lost, @open)",
                new { kept, lost, open }
            );
            var row = Assert.Single(rows);
            Assert.Equal((kept, "claim", second), row);
        }
        finally
        {
            await CleanAsync(kept, lost, open);
        }
    }
}
