using Kingshot_Utils.Audit;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.ViewAs;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Data;
using Kingshot_Utils.Tests.Accounts;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.ViewAs;

/// <summary>Shared set-up for the view-as tests: a site with test sign-in, an owner account, ordinary users, and the start/stop forms.</summary>
internal static class ViewAsHarness
{
    public const string OwnerName = "Owner Olga";
    public const string UserName = "Plain Pavel";

    public static SiteFactory NewFactory() => TestSignInStartupFilter.UseTestSignIn(new SiteFactory());

    public static async Task<long> AddUserAsync(SiteFactory f, string key, string name)
    {
        var outcome = await f
            .Services.GetRequiredService<AccountService>()
            .SignInExternalAsync(new ExternalIdentity("Google", key, name, null, false, null));
        return ((SignInOutcome.Created)outcome).User.Id;
    }

    /// <summary>A signed-in account that holds the owner role (claimed with the owner password). Without the admin cookie, as most owners browse.</summary>
    public static async Task<UserSession> OwnerAsync(SiteFactory f, bool adminCookie = false)
    {
        var s = await UserSession.SignedInAsync(f, SignInFlowTests.Id("Google", "owner-g", name: OwnerName));
        var claim = await s.PostFormAsync("/admin/claim", "/admin/claim", new() { ["password"] = AdminSession.OwnerPassword });
        Assert.Equal("/admin", claim.Headers.Location!.ToString());
        if (adminCookie)
        {
            var login = await s.PostFormAsync("/admin/login", "/admin/login", new() { ["password"] = AdminSession.OwnerPassword });
            Assert.Equal(System.Net.HttpStatusCode.Redirect, login.StatusCode);
        }

        return s;
    }

    /// <summary>
    /// A new browser holding copies of just these cookies of <paramref name="from"/>. (A test client keeps its own cookie jar as
    /// well as the hand-kept one, so a cookie is "removed" by starting from a browser that never had it.)
    /// </summary>
    public static UserSession Browser(SiteFactory f, UserSession from, params string[] cookies)
    {
        var b = new UserSession(f);
        foreach (var name in cookies)
            b.SetCookie(name, from.CookieValue(name) ?? throw new InvalidOperationException($"no {name} cookie to copy"));
        return b;
    }

    /// <summary>A value that is certainly not the admin password, made fresh each call (no literal secrets in the tests).</summary>
    public static string WrongPassword() => Guid.NewGuid().ToString("N");

    public static Task<HttpResponseMessage> StartAsync(
        UserSession owner,
        long targetId,
        string mode = "readonly",
        string password = AdminSession.OwnerPassword
    ) =>
        owner.PostFormAsync("/admin/users", $"/admin/users/{targetId}/view-as", new() { ["password"] = password, ["mode"] = mode });

    /// <summary>Starts a view and asserts it started (a redirect home with the ticket cookie set).</summary>
    public static async Task StartOkAsync(UserSession owner, long targetId, string mode = "readonly")
    {
        var res = await StartAsync(owner, targetId, mode);
        Assert.Equal(System.Net.HttpStatusCode.Redirect, res.StatusCode);
        Assert.Equal("/", res.Headers.Location!.ToString());
        Assert.True(owner.HasCookie(ViewAsTicket.CookieName));
    }

    public static async Task<string> BodyAsync(HttpResponseMessage res) => await res.Content.ReadAsStringAsync();

    public static async Task<string> PageAsync(UserSession s, string url) => await BodyAsync(await s.GetAsync(url));

    public static bool HasBanner(string html) => html.Contains("data-viewas=\"", StringComparison.Ordinal);

    public static async Task SaveSettingsAsync(SiteFactory f, Func<SiteSettings, SiteSettings> change)
    {
        var settings = f.Services.GetRequiredService<ISiteSettingsService>();
        await settings.SaveAsync(change(await settings.GetAsync()));
    }

    public static async Task<IReadOnlyList<AuditRow>> AuditRowsAsync(SiteFactory f, string actionPrefix = "viewas.") =>
        await f.Services.GetRequiredService<IMySqlDb>()
            .QueryAsync<AuditRow>(
                "SELECT action AS Action, actor_user_id AS ActorUserId, actor_name AS ActorName, target AS Target, details AS Details, outcome AS Outcome "
                    + "FROM audit_log WHERE action LIKE CONCAT(@p, '%') ORDER BY id",
                new { p = actionPrefix }
            );

    public static async Task<(string? Reason, bool Ended)> SessionAsync(SiteFactory f, string? id = null)
    {
        var db = f.Services.GetRequiredService<IMySqlDb>();
        var row = await db.QuerySingleOrDefaultAsync<SessionRow>(
            "SELECT end_reason AS EndReason, ended_utc IS NOT NULL AS Ended FROM view_as_sessions ORDER BY started_utc DESC LIMIT 1"
        );
        return (row?.EndReason, row?.Ended ?? false);
    }

    public sealed class AuditRow
    {
        public string Action { get; set; } = "";
        public long? ActorUserId { get; set; }
        public string? ActorName { get; set; }
        public string? Target { get; set; }
        public string? Details { get; set; }
        public string? Outcome { get; set; }
    }

    private sealed class SessionRow
    {
        public string? EndReason { get; set; }
        public bool Ended { get; set; }
    }
}
