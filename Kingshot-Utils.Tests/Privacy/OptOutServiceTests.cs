using Kingshot_Utils.DomainEvents;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Kingshot_Utils.Data;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.Me;
using Kingshot_Utils.Features.Privacy;
using Kingshot_Utils.Features.SitePages;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Privacy;

/// <summary>Self-service opt-out (S1-7): instant for a verified holder by a strong method, pending for everyone else, receipts that never expose their token.</summary>
[Collection(OptOutCollection.Name)]
public sealed class OptOutServiceTests
{
    private static long _next = 930_000_000 + Environment.TickCount64 % 50_000_000;

    private readonly SiteFactory _f;
    private readonly OptOutBag _bag;

    /// <summary>This test's own governor ID (the removal list is cached for 60 s, so tests never share one).</summary>
    private readonly string Gid = Interlocked.Increment(ref _next).ToString(System.Globalization.CultureInfo.InvariantCulture);

    public OptOutServiceTests(OptOutFixture fixture)
    {
        _f = fixture.Site;
        _bag = fixture.Bag;
        lock (_bag.Events)
            _bag.Events.Clear();
        lock (_bag.Logs)
            _bag.Logs.Clear();
    }

    private List<T> Raised<T>()
        where T : IDomainEvent
    {
        lock (_bag.Events)
            return _bag.Events.OfType<T>().ToList();
    }

    private string Other(int n) => (long.Parse(Gid, System.Globalization.CultureInfo.InvariantCulture) + 1_000_000 * n).ToString(System.Globalization.CultureInfo.InvariantCulture);

    private IOptOutService OptOut => _f.Services.GetRequiredService<IOptOutService>();
    private PlayerRemovals Removals => _f.Services.GetRequiredService<PlayerRemovals>();
    private IMySqlDb Db => _f.Services.GetRequiredService<IMySqlDb>();
    private IGovernorVerification Verification => _f.Services.GetRequiredService<IGovernorVerification>();

    private async Task<long> HolderAsync(string method, string? governorId = null)
    {
        governorId ??= Gid;
        _ = Db;
        var user = await Db.ExecuteScalarAsync<long>(
            "INSERT INTO users (display_name, security_stamp, created_utc) VALUES ('OO holder', REPEAT('a', 32), UTC_TIMESTAMP(6)); SELECT LAST_INSERT_ID();"
        );
        await _f.Services.GetRequiredService<GovernorLinkStore>().LinkAsync(user, governorId);
        await Verification.GrantAsync(user, governorId, method);
        return user;
    }

    private async Task<string?> RemovalSourceAsync() =>
        await Db.ExecuteScalarAsync<string>("SELECT source FROM player_removals WHERE governor_id = @Gid", new { Gid });

    // ---- receipt token ----

    [Fact]
    public void A_token_is_32_random_bytes_in_base64url_and_its_hash_is_the_sha256()
    {
        var (token, hash) = ReceiptTokens.Create();
        var (other, _) = ReceiptTokens.Create();

        Assert.Equal(43, token.Length); // 32 bytes, no padding
        Assert.Matches("^[A-Za-z0-9_-]{43}$", token);
        Assert.NotEqual(token, other);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token))), hash);
        Assert.Equal(64, hash.Length);
        Assert.Equal(hash, ReceiptTokens.Hash(token));
        Assert.NotEqual(hash, ReceiptTokens.Hash(other));
    }

    [Fact]
    public void A_receipt_never_prints_its_token()
    {
        var receipt = new RemovalReceipt(7, "SECRET-TOKEN-VALUE");

        Assert.DoesNotContain("SECRET-TOKEN-VALUE", receipt.ToString());
        Assert.Contains("7", receipt.ToString());
        Assert.DoesNotContain("SECRET-TOKEN-VALUE", $"{receipt}");
        Assert.Equal("SECRET-TOKEN-VALUE", receipt.Token); // the one place it is available: the value handed to the requester
    }

    [Fact]
    public async Task Only_the_hash_is_stored_and_the_token_is_nowhere_in_logs_or_events()
    {
        var receipt = await Removals.RequestAsync(Gid, "me@example.com", "Please remove me", "203.0.113.5");

        var row = await Db.QuerySingleOrDefaultAsync<(string? Hash, string Reason, string? Contact, string? Ip)>(
            "SELECT receipt_hash AS Hash, reason AS Reason, contact AS Contact, ip AS Ip FROM player_removal_requests WHERE id = @id",
            new { id = receipt.RequestId }
        );
        Assert.Equal(ReceiptTokens.Hash(receipt.Token), row.Hash);
        Assert.NotEqual(receipt.Token, row.Hash);
        Assert.DoesNotContain(receipt.Token, row.Reason + row.Contact + row.Ip);
        Assert.Equal(
            0,
            await Db.ExecuteScalarAsync<long>(
                "SELECT COUNT(*) FROM player_removal_requests WHERE CONCAT_WS('|', governor_id, contact, reason, ip, status) LIKE @like",
                new { like = "%" + receipt.Token + "%" }
            )
        );

        var requested = Assert.Single(Raised<RemovalRequested>());
        Assert.DoesNotContain(receipt.Token, requested.ToString());
        lock (_bag.Logs)
            Assert.DoesNotContain(_bag.Logs, l => l.Contains(receipt.Token, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Each_request_gets_its_own_receipt_and_hashes_are_unique()
    {
        var a = await Removals.RequestAsync(Gid, null, "one", null);
        var b = await Removals.RequestAsync(Gid, null, "two", null);

        Assert.NotEqual(a.Token, b.Token);
        Assert.NotEqual(a.RequestId, b.RequestId);
        Assert.Equal(2, await Db.ExecuteScalarAsync<long>("SELECT COUNT(DISTINCT receipt_hash) FROM player_removal_requests WHERE id IN (@a, @b)", new { a = a.RequestId, b = b.RequestId }));
    }

    // ---- who is removed at once ----

    [Fact]
    public async Task An_anonymous_request_waits_for_the_owner_and_raises_RemovalRequested()
    {
        var receipt = await OptOut.RequestAsync(null, Gid, "my account", "me@example.com", "203.0.113.5");

        Assert.Equal("pending", await Removals.StatusAsync(receipt.RequestId));
        Assert.False(await Removals.IsRemovedAsync(Gid, null));
        Assert.Equal("form", await Db.ExecuteScalarAsync<string>("SELECT source FROM player_removal_requests WHERE id = @id", new { id = receipt.RequestId }));
        Assert.Single(Raised<RemovalRequested>());
        Assert.Empty(Raised<PlayerOptedOut>());
    }

    [Theory]
    [InlineData(VerificationMethods.Claim)]
    [InlineData(VerificationMethods.RenameCode)]
    [InlineData(VerificationMethods.Owner)]
    public async Task A_holder_verified_by_a_strong_method_is_removed_at_once(string method)
    {
        var user = await HolderAsync(method);
        await _f.Services.GetRequiredService<StoredResourceStore>().SaveAsync(PlayerRemovalsTests.Copy("player:governor:" + Gid, PlayerRemovalsTests.PlayerJson()));

        var receipt = await OptOut.RequestAsync(user, Gid, null, null, "203.0.113.5");

        Assert.Equal("accepted", await Removals.StatusAsync(receipt.RequestId));
        Assert.True(await Removals.IsRemovedAsync(Gid, null));
        Assert.Equal("self", await RemovalSourceAsync());
        Assert.Null(await _f.Services.GetRequiredService<StoredResourceStore>().GetAsync("player:governor:" + Gid)); // saved copy deleted
        var row = await Db.QuerySingleOrDefaultAsync<(string Source, long? UserId, string? Hash)>(
            "SELECT source AS Source, user_id AS UserId, receipt_hash AS Hash FROM player_removal_requests WHERE id = @id",
            new { id = receipt.RequestId }
        );
        Assert.Equal(("self", user, ReceiptTokens.Hash(receipt.Token)), (row.Source, row.UserId, row.Hash));
        var opted = Assert.Single(Raised<PlayerOptedOut>());
        Assert.Equal((Gid, "self"), (opted.GovernorId, opted.Source));
        Assert.Empty(Raised<RemovalRequested>()); // the owner is not asked about a request that is already done
        Assert.DoesNotContain(receipt.Token, opted.ToString());
    }

    [Fact]
    public async Task A_screenshot_only_holder_waits_for_the_owner()
    {
        var user = await HolderAsync(VerificationMethods.Screenshot);

        var receipt = await OptOut.RequestAsync(user, Gid, "mine", null, null);

        Assert.Equal("pending", await Removals.StatusAsync(receipt.RequestId));
        Assert.False(await Removals.IsRemovedAsync(Gid, null));
        Assert.Single(Raised<RemovalRequested>());
        Assert.Empty(Raised<PlayerOptedOut>());
    }

    [Fact]
    public async Task A_linked_but_unverified_account_or_another_players_id_waits()
    {
        _ = Db;
        var linkedOnly = await Db.ExecuteScalarAsync<long>(
            "INSERT INTO users (display_name, security_stamp, created_utc) VALUES ('OO linked', REPEAT('a', 32), UTC_TIMESTAMP(6)); SELECT LAST_INSERT_ID();"
        );
        await _f.Services.GetRequiredService<GovernorLinkStore>().LinkAsync(linkedOnly, Gid);
        var holder = await HolderAsync(VerificationMethods.Claim, Other(1));

        var a = await OptOut.RequestAsync(linkedOnly, Gid, "mine", null, null);
        var b = await OptOut.RequestAsync(holder, Gid, "not mine", null, null); // verified, but for a different governor

        Assert.Equal("pending", await Removals.StatusAsync(a.RequestId));
        Assert.Equal("pending", await Removals.StatusAsync(b.RequestId));
        Assert.False(await Removals.IsRemovedAsync(Gid, null));
        Assert.False(await Removals.IsRemovedAsync(Other(1), null));
    }

    [Fact]
    public async Task Switching_instant_opt_out_off_makes_even_a_strong_holder_wait()
    {
        var settings = _f.Services.GetRequiredService<ISiteSettingsService>();
        var before = await settings.GetAsync();
        try
        {
            await settings.SaveAsync(before with { PrivacyAutoAcceptVerified = false });
            var user = await HolderAsync(VerificationMethods.Claim);

            var receipt = await OptOut.RequestAsync(user, Gid, "mine", null, null);

            Assert.Equal("pending", await Removals.StatusAsync(receipt.RequestId));
        }
        finally
        {
            await settings.SaveAsync(before);
        }
    }

    [Fact]
    public async Task The_method_list_is_a_setting_so_a_screenshot_can_be_allowed()
    {
        var settings = _f.Services.GetRequiredService<ISiteSettingsService>();
        var before = await settings.GetAsync();
        try
        {
            await settings.SaveAsync(before with { PrivacyAutoAcceptMethods = [VerificationMethods.Screenshot] });
            var screenshot = await HolderAsync(VerificationMethods.Screenshot);

            var receipt = await OptOut.RequestAsync(screenshot, Gid, null, null, null);

            Assert.Equal("accepted", await Removals.StatusAsync(receipt.RequestId));
        }
        finally
        {
            await settings.SaveAsync(before);
        }
    }

    // ---- undo ----

    [Fact]
    public async Task A_verified_holder_can_opt_back_in_from_their_own_self_removal()
    {
        var user = await HolderAsync(VerificationMethods.Claim);
        await OptOut.RequestAsync(user, Gid, null, null, null);
        Assert.True(await Removals.IsRemovedAsync(Gid, null));

        Assert.True(await OptOut.UndoAsync(user, Gid));

        Assert.False(await Removals.IsRemovedAsync(Gid, null));
        var reverted = Assert.Single(Raised<PlayerOptOutReverted>());
        Assert.Equal(Gid, reverted.GovernorId);
        Assert.False(await OptOut.UndoAsync(user, Gid)); // nothing left to undo
    }

    [Fact]
    public async Task An_owner_accepted_removal_cannot_be_undone_by_the_holder_and_a_stranger_cannot_undo_anything()
    {
        var user = await HolderAsync(VerificationMethods.Claim);
        var stranger = await HolderAsync(VerificationMethods.Claim, Other(2));
        var request = (await Removals.RequestAsync(Gid, null, "owner decides", null)).RequestId;
        Assert.True(await Removals.AcceptAsync(request, null)); // the owner, in admin
        Assert.Equal("owner", await RemovalSourceAsync());

        Assert.False(await OptOut.UndoAsync(user, Gid));
        Assert.False(await OptOut.UndoAsync(stranger, Gid));

        Assert.True(await Removals.IsRemovedAsync(Gid, null));
        Assert.Empty(Raised<PlayerOptOutReverted>());
    }

    [Fact]
    public async Task A_self_request_after_an_owner_removal_keeps_the_owner_source_so_the_holder_cannot_undo()
    {
        var user = await HolderAsync(VerificationMethods.Claim);
        var first = (await Removals.RequestAsync(Gid, null, "owner decides", null)).RequestId;
        Assert.True(await Removals.AcceptAsync(first, null));

        await OptOut.RequestAsync(user, Gid, null, null, null); // accepted at once, but the owner's removal stands

        Assert.Equal("owner", await RemovalSourceAsync());
        Assert.False(await OptOut.UndoAsync(user, Gid));
        Assert.True(await Removals.IsRemovedAsync(Gid, null));
    }

    [Fact]
    public async Task CanUndo_is_true_only_for_the_holders_own_self_removal_never_for_an_owner_removal()
    {
        var user = await HolderAsync(VerificationMethods.Claim);
        var stranger = await HolderAsync(VerificationMethods.Claim, Other(2));
        await OptOut.RequestAsync(user, Gid, null, null, null);
        Assert.Equal("self", await RemovalSourceAsync());
        Assert.True(await OptOut.CanUndoAsync(user, Gid));
        Assert.False(await OptOut.CanUndoAsync(stranger, Gid));

        var owned = Other(3);
        var holder2 = await HolderAsync(VerificationMethods.Claim, owned);
        var request = (await Removals.RequestAsync(owned, null, "owner decides", null)).RequestId;
        Assert.True(await Removals.AcceptAsync(request, null));
        Assert.False(await OptOut.CanUndoAsync(holder2, owned));
    }

    [Fact]
    public async Task A_stranger_cannot_undo_a_holders_self_removal()
    {
        var holder = await HolderAsync(VerificationMethods.Claim);
        var stranger = await HolderAsync(VerificationMethods.Claim, Other(2));
        await OptOut.RequestAsync(holder, Gid, null, null, null);

        Assert.False(await OptOut.UndoAsync(stranger, Gid));
        Assert.True(await Removals.IsRemovedAsync(Gid, null));
    }

    [Fact]
    public async Task The_owner_undoing_in_admin_also_raises_the_revert_event()
    {
        var request = (await Removals.RequestAsync(Gid, null, "x", null)).RequestId;
        await Removals.AcceptAsync(request, null);

        Assert.True(await Removals.UndoAsync(Gid));

        Assert.Single(Raised<PlayerOptOutReverted>());
        Assert.Equal(RemovalSources.Owner, Assert.Single(Raised<PlayerOptedOut>()).Source);
    }

    // ---- the public form ----

    [Fact]
    public async Task The_public_form_removes_a_signed_in_verified_holder_at_once_and_does_not_leak_the_token()
    {
        var session = await UserSession.SignedInAsync(_f, Accounts.SignInFlowTests.Id("Google", "oo-form-" + Gid, name: "Holder"));
        var user = session.UserId!.Value;
        await _f.Services.GetRequiredService<GovernorLinkStore>().LinkAsync(user, Gid);
        await Verification.GrantAsync(user, Gid, VerificationMethods.Claim);

        var res = await session.PostFormAsync(
            "/privacy/remove-player",
            "/privacy/remove-player",
            new() { ["governorId"] = Gid, ["reason"] = "This is my account.", ["contact"] = "" }
        );

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Null(res.Headers.Location);
        Assert.True(await Removals.IsRemovedAsync(Gid, null));
        Assert.Equal("self", await RemovalSourceAsync());
        var done = await res.Content.ReadAsStringAsync();
        Assert.Contains("data-removal-sent", done);
        Assert.Contains("has been removed from the site", done);
        var hash = await Db.ExecuteScalarAsync<string>("SELECT receipt_hash FROM player_removal_requests WHERE governor_id = @Gid", new { Gid });
        Assert.Equal(64, hash!.Length);
        // The link on the page is the only copy of the token: its hash is what the row holds.
        var link = System.Text.RegularExpressions.Regex.Match(done, "/privacy/removal/([A-Za-z0-9_-]{43})");
        Assert.True(link.Success);
        Assert.Equal(Kingshot_Utils.Features.SitePages.ReceiptTokens.Hash(link.Groups[1].Value), hash);
    }

    [Fact]
    public async Task The_public_form_for_a_signed_out_visitor_still_files_a_pending_request()
    {
        var session = new UserSession(_f);

        var res = await session.PostFormAsync(
            "/privacy/remove-player",
            "/privacy/remove-player",
            new() { ["governorId"] = Gid, ["reason"] = "This is my account." }
        );

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Null(res.Headers.Location);
        Assert.False(await Removals.IsRemovedAsync(Gid, null));
        Assert.Single((await Removals.PendingAsync()).Where(p => p.GovernorId == Gid));
    }
}
