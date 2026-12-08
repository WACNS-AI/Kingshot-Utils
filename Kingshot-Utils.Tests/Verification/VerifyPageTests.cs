using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Kingshot_Utils.Data;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.Me;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Tests.Accounts;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Verification;

/// <summary>/account/verify end to end (guest, signed in, the start and check posts, the JSON answer the page script reads) and the admin Verification page.</summary>
public sealed class VerifyPageTests : IDisposable
{
    private const string G1 = "920000101";

    private readonly SiteFactory _f;
    private readonly Game _game = new();

    public VerifyPageTests()
    {
        _f = TestSignInStartupFilter.UseTestSignIn(new SiteFactory()).ConfigureTestServices(s => s.AddSingleton<IMightPulseRefresher>(_game));
    }

    public void Dispose() => _f.Dispose();

    private sealed class Game : IMightPulseRefresher
    {
        public string Name { get; set; } = "Raven";

        public Task<MightPulseResult<object>> RefreshAsync(MightPulseResource r, CallPriority p, long? userId, CancellationToken ct) =>
            Task.FromResult(
                new MightPulseResult<object>(
                    MightPulseStatus.Ok,
                    new PlayerDto { GovernorId = long.Parse(G1), Fresh = true, Player = new PlayerBaseDto { NickName = Name, GovernorId = long.Parse(G1) } }
                )
            );

        public Task<MightPulseResult<object>> FetchMissAsync(MightPulseResource r, CancellationToken ct) => throw new NotSupportedException();
    }

    private Task<UserSession> SignInAsync(string key) => UserSession.SignedInAsync(_f, SignInFlowTests.Id("Google", key, name: "Verify " + key));

    private static async Task<string> BodyAsync(HttpResponseMessage r) => await r.Content.ReadAsStringAsync();

    [Fact]
    public async Task A_guest_sees_the_sign_in_card_and_no_form()
    {
        var res = await _f.CreateClient().GetAsync("/account/verify");
        var html = await BodyAsync(res);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("data-verify-state=\"signedout\"", html);
        Assert.Contains("/signin?returnUrl=", html);
        Assert.DoesNotContain("/account/verify/start", html);
        Assert.Contains("noindex", string.Join(',', res.Headers.GetValues("X-Robots-Tag")));
    }

    [Fact]
    public async Task A_signed_in_account_without_a_player_is_sent_to_link_first()
    {
        var s = await SignInAsync("nolink");
        var html = await BodyAsync(await s.GetAsync("/account/verify"));
        Assert.Contains("data-verify-state=\"notlinked\"", html);
    }

    [Fact]
    public async Task Starting_shows_the_code_the_steps_and_the_check_form_then_a_name_with_the_code_verifies()
    {
        var s = await SignInAsync("flow");
        await s.PostFormAsync("/account", "/account/player", new() { ["governorId"] = G1 });

        var ready = await BodyAsync(await s.GetAsync("/account/verify"));
        Assert.Contains("data-verify-start", ready);
        Assert.DoesNotContain("data-verify-code", ready);

        var started = await s.PostFormAsync("/account/verify", "/account/verify/start");
        Assert.Equal("/account/verify", started.Headers.Location!.OriginalString);
        var page = await BodyAsync(await s.GetAsync("/account/verify"));
        var code = Regex.Match(page, "data-verify-code>([A-Z0-9]+)<").Groups[1].Value;
        Assert.Matches("^[A-Z0-9]{4}$", code);
        Assert.Contains("data-verify-form", page);
        Assert.Contains("data-countdown", page);
        Assert.Contains(code, page.Split("data-verify-form")[0]); // the steps show the code in the example name

        // The name does not have the code yet: the answer is in the page script's JSON.
        var attemptId = Regex.Match(page, "type=\"hidden\" name=\"attemptId\" value=\"(\\d+)\"").Groups[1].Value;
        var missing = await CheckJsonAsync(s, attemptId);
        Assert.Equal("info", missing.GetProperty("kind").GetString());
        Assert.False(missing.GetProperty("done").GetBoolean());
        Assert.Equal(1, missing.GetProperty("checks").GetInt32());
        Assert.Contains("Raven", missing.GetProperty("text").GetString());

        _game.Name = "Raven " + code;
        var passed = await CheckJsonAsync(s, attemptId);
        Assert.Equal("ok", passed.GetProperty("kind").GetString());
        Assert.True(passed.GetProperty("done").GetBoolean());

        var after = await BodyAsync(await s.GetAsync("/account/verify"));
        Assert.Contains("data-verify-verified", after);
        Assert.Equal(VerificationMethods.RenameCode, (await _f.Services.GetRequiredService<IGovernorVerification>().GetAsync(s.UserId!.Value))!.Method);
    }

    private static async Task<JsonElement> CheckJsonAsync(UserSession s, string attemptId)
    {
        var html = await BodyAsync(await s.GetAsync("/account/verify"));
        var token = Regex.Match(html, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value;
        var res = await s.PostAsync("/account/verify/check", new() { ["attemptId"] = attemptId, ["__RequestVerificationToken"] = token }, "application/json");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return JsonDocument.Parse(await BodyAsync(res)).RootElement.Clone();
    }

    [Fact]
    public async Task When_the_rename_path_is_switched_off_the_page_says_so_and_offers_no_code()
    {
        var s = await SignInAsync("off");
        await s.PostFormAsync("/account", "/account/player", new() { ["governorId"] = G1 });
        await _f.Services.GetRequiredService<Kingshot_Utils.Settings.ISettings>().SetAsync("verify.rename.enabled", "false", "test");

        var html = await BodyAsync(await s.GetAsync("/account/verify"));

        Assert.Contains("data-verify-off", html);
        Assert.DoesNotContain("data-verify-start", html);
    }

    [Fact]
    public async Task The_admin_page_is_called_Verification_lists_review_attempts_and_embeds_the_settings()
    {
        var holder = await SignInAsync("admin-holder");
        await holder.PostFormAsync("/account", "/account/player", new() { ["governorId"] = G1 });
        var db = _f.Services.GetRequiredService<IMySqlDb>();
        var id = await _f.Services.GetRequiredService<Kingshot_Utils.Features.Verification.VerificationAttemptStore>()
            .InsertAsync(holder.UserId!.Value, G1, "screenshot", "ABCD", null, DateTime.UtcNow, DateTime.UtcNow.AddHours(1));
        await db.ExecuteAsync("UPDATE verification_attempts SET status = 'review', flags_json = '{\"idFound\":true,\"codeFound\":false,\"nameScore\":91}' WHERE id = @id", new { id });
        await db.ExecuteAsync(
            "INSERT INTO verification_images (attempt_id, ord, content_type, bytes, created_utc, delete_after_utc) VALUES (@id, 0, 'image/png', @b, UTC_TIMESTAMP(6), DATE_ADD(UTC_TIMESTAMP(6), INTERVAL 1 DAY))",
            new { id, b = new byte[] { 0x89, 0x50, 0x4E, 0x47 } }
        );
        var owner = await AdminSession.SignedInAsync(_f);

        var html = await BodyAsync(await owner.GetAsync("/admin/claims"));

        Assert.Contains("data-verify-review", html);
        Assert.Contains($"data-attempt=\"{id}\"", html);
        Assert.Contains("data-flag=\"id\"", html);
        Assert.Contains("Name 91%", html);
        Assert.Contains("data-verify-settings", html);
        Assert.Contains("/admin/settings/group/verify", html);
        var imageUrl = Regex.Match(html, "href=\"(/admin/claims/attempts/\\d+/image/\\d+)\"").Groups[1].Value;
        var image = await owner.GetAsync(imageUrl);
        Assert.Equal(HttpStatusCode.OK, image.StatusCode);
        Assert.Contains("no-store", image.Headers.CacheControl!.ToString());
    }

    [Fact]
    public async Task The_owner_can_approve_a_review_attempt_from_the_page()
    {
        var user = await SignInAsync("admin-approve");
        await user.PostFormAsync("/account", "/account/player", new() { ["governorId"] = G1 });
        var db = _f.Services.GetRequiredService<IMySqlDb>();
        var id = await _f.Services.GetRequiredService<Kingshot_Utils.Features.Verification.VerificationAttemptStore>()
            .InsertAsync(user.UserId!.Value, G1, "screenshot", "ABCD", null, DateTime.UtcNow, DateTime.UtcNow.AddHours(1));
        await db.ExecuteAsync("UPDATE verification_attempts SET status = 'review' WHERE id = @id", new { id });
        var owner = await AdminSession.SignedInAsync(_f);

        var res = await owner.PostFormAsync("/admin/claims", $"/admin/claims/attempts/{id}/approve", new() { ["note"] = "" });

        Assert.Equal("/admin/claims?done=reviewed", res.Headers.Location!.OriginalString);
        Assert.Equal("screenshot", (await _f.Services.GetRequiredService<IGovernorVerification>().GetAsync(user.UserId!.Value))!.Method);
    }

    [Fact]
    public async Task The_users_page_shows_the_verification_and_the_owner_can_mark_and_remove_it_with_a_reason()
    {
        var user = await SignInAsync("admin-users");
        await user.PostFormAsync("/account", "/account/player", new() { ["governorId"] = G1 });
        var owner = await AdminSession.SignedInAsync(_f);
        var users = _f.Services.GetRequiredService<IGovernorVerification>();

        var noReason = await owner.PostFormAsync("/admin/users", $"/admin/users/{user.UserId}/verify", new() { ["reason"] = " ", ["q"] = "", ["page"] = "1" });
        Assert.Contains("error=verify-reason", noReason.Headers.Location!.OriginalString);
        Assert.Null(await users.GetAsync(user.UserId!.Value));

        var granted = await owner.PostFormAsync("/admin/users", $"/admin/users/{user.UserId}/verify", new() { ["reason"] = "met in person", ["q"] = "", ["page"] = "1" });
        Assert.Contains("done=verified", granted.Headers.Location!.OriginalString);
        Assert.Equal(VerificationMethods.Owner, (await users.GetAsync(user.UserId!.Value))!.Method);
        var page = await BodyAsync(await owner.GetAsync("/admin/users"));
        Assert.Contains("data-user-verification=\"owner\"", page);

        var revoked = await owner.PostFormAsync("/admin/users", $"/admin/users/{user.UserId}/unverify", new() { ["reason"] = "mistake", ["q"] = "", ["page"] = "1" });
        Assert.Contains("done=unverified", revoked.Headers.Location!.OriginalString);
        Assert.Null(await users.GetAsync(user.UserId!.Value));
    }
}
