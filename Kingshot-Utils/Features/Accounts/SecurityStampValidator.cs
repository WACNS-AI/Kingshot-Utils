using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace Kingshot_Utils.Features.Accounts;

/// <summary>
/// Keeps the site cookie honest: at most every five minutes it re-reads the account's security stamp, so a ban, a deletion or a
/// stamp change signs the person out without a database hit on every request.
/// </summary>
public static class SecurityStampValidator
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);

    public static async Task ValidateAsync(CookieValidatePrincipalContext context)
    {
        var services = context.HttpContext.RequestServices;
        var now = services.GetRequiredService<TimeProvider>().GetUtcNow();

        if (
            context.Properties.Items.TryGetValue(UserSignIn.IssuedItem, out var raw)
            && long.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
        )
        {
            var age = now - DateTimeOffset.FromUnixTimeSeconds(seconds);
            if (age >= TimeSpan.Zero && age < Interval)
            {
                return; // checked recently enough
            }
        }

        var principal = context.Principal;
        var stamp = principal?.FindFirstValue(UserSignIn.StampClaim);
        if (
            !long.TryParse(
                principal?.FindFirstValue(ClaimTypes.NameIdentifier),
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var userId
            ) || stamp is null
        )
        {
            await RejectAsync(context);
            return;
        }

        var accounts = services.GetRequiredService<AccountService>();
        var ct = context.HttpContext.RequestAborted;
        try
        {
            var current = await accounts.GetStampAsync(userId, ct);
            if (current is null || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(current), Encoding.UTF8.GetBytes(stamp)))
            {
                await RejectAsync(context);
                return;
            }

            await accounts.TouchLastSeenAsync(userId, ct);

            // A role change (ownership claimed or transferred) reaches the cookie here, so a demoted owner loses access within the window.
            var cookieRoles = principal!.FindAll(ClaimTypes.Role).Select(c => c.Value).ToHashSet(StringComparer.Ordinal);
            var roles = await accounts.GetRolesAsync(userId, ct);
            if (!cookieRoles.SetEquals(roles))
            {
                // Only refresh when the stamp is still the cookie's; one rotated in between must sign the person out.
                var fresh = await accounts.GetAsync(userId, ct);
                if (
                    fresh is null
                    || fresh.BannedUtc is not null
                    || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(fresh.SecurityStamp), Encoding.UTF8.GetBytes(stamp))
                )
                {
                    await RejectAsync(context);
                    return;
                }

                context.ReplacePrincipal(UserSignIn.CreatePrincipal(fresh));
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // A database hiccup must not sign everyone out; the next request tries again.
            services
                .GetRequiredService<ILoggerFactory>()
                .CreateLogger(typeof(SecurityStampValidator))
                .LogWarning("Could not validate the security stamp ({Error}); keeping the session.", ex.GetType().Name);
            return;
        }

        context.Properties.Items[UserSignIn.IssuedItem] = now.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        context.ShouldRenew = true; // rewrite the cookie so the new check time sticks
    }

    private static async Task RejectAsync(CookieValidatePrincipalContext context)
    {
        context.RejectPrincipal();
        await context.HttpContext.SignOutAsync(AuthSchemes.User);
    }
}
