using System.Security.Claims;
using Kingshot_Utils.Admin;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.ViewAs;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;

namespace Kingshot_Utils.Tests.ViewAs;

/// <summary>While viewing, the owner's own site cookie is never written: no sign-in as the user, no sign-out of the owner.</summary>
public class ViewAsAuthenticationServiceTests
{
    private sealed class RecordingInner : IAuthenticationService
    {
        public List<string> Calls { get; } = [];

        public Task<AuthenticateResult> AuthenticateAsync(HttpContext context, string? scheme)
        {
            Calls.Add($"auth:{scheme}");
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        public Task ChallengeAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;

        public Task ForbidAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;

        public Task SignInAsync(HttpContext context, string? scheme, ClaimsPrincipal principal, AuthenticationProperties? properties)
        {
            Calls.Add($"in:{scheme}");
            return Task.CompletedTask;
        }

        public Task SignOutAsync(HttpContext context, string? scheme, AuthenticationProperties? properties)
        {
            Calls.Add($"out:{scheme}");
            return Task.CompletedTask;
        }
    }

    private static HttpContext Viewing()
    {
        var target = new UserAccount(7, "Plain Pavel", null, null, false, "stamp", DateTime.UtcNow, null, null, [], []);
        var session = new ViewAsSession(new string('a', 32), 1, 7, ViewAsMode.Full, DateTime.UtcNow, DateTime.UtcNow.AddMinutes(15), null, null);
        var context = new DefaultHttpContext();
        context.Items[ViewAsState.ItemKey] = new ViewAsState(session, target, UserSignIn.CreatePrincipal(target));
        return context;
    }

    [Fact]
    public async Task Site_sign_in_is_refused_and_site_sign_out_is_ignored_while_viewing()
    {
        var inner = new RecordingInner();
        var service = new ViewAsAuthenticationService(inner);
        var context = Viewing();

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.SignInAsync(context, AuthSchemes.User, new ClaimsPrincipal(), null));
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.SignInAsync(context, null, new ClaimsPrincipal(), null));
        await service.SignOutAsync(context, AuthSchemes.User, null);
        await service.SignOutAsync(context, null, null);
        Assert.Empty(inner.Calls);

        // Other schemes pass through untouched.
        await service.SignOutAsync(context, AdminAuth.Scheme, null);
        Assert.Equal(["out:Admin"], inner.Calls);
    }

    [Fact]
    public async Task Without_a_view_everything_passes_through()
    {
        var inner = new RecordingInner();
        var service = new ViewAsAuthenticationService(inner);
        var context = new DefaultHttpContext();

        await service.SignInAsync(context, AuthSchemes.User, new ClaimsPrincipal(), null);
        await service.SignOutAsync(context, AuthSchemes.User, null);
        await service.AuthenticateAsync(context, AuthSchemes.User);
        Assert.Equal(["in:User", "out:User", "auth:User"], inner.Calls);
    }

    [Fact]
    public async Task The_site_scheme_authenticates_as_the_user_while_viewing()
    {
        var inner = new RecordingInner();
        var service = new ViewAsAuthenticationService(inner);
        var context = Viewing();

        var site = await service.AuthenticateAsync(context, AuthSchemes.User);
        Assert.Equal("7", site.Principal!.FindFirstValue(ClaimTypes.NameIdentifier));
        Assert.Empty(inner.Calls);
    }
}
