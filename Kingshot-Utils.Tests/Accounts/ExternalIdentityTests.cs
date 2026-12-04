using System.Security.Claims;
using Kingshot_Utils.Features.Accounts;

namespace Kingshot_Utils.Tests.Accounts;

public class ExternalIdentityTests
{
    private static ClaimsPrincipal Principal(params (string Type, string Value)[] claims) =>
        new(new ClaimsIdentity(claims.Select(c => new Claim(c.Type, c.Value)), "test"));

    [Fact]
    public void Google_reads_email_verified_claim()
    {
        var id = ExternalIdentity.FromPrincipal(
            "Google",
            Principal(
                (ClaimTypes.NameIdentifier, "g1"),
                (ClaimTypes.Name, "Ann"),
                (ClaimTypes.Email, " Ann@Example.com "),
                ("email_verified", "true")
            )
        );

        Assert.Equal(new ExternalIdentity("Google", "g1", "Ann", "ann@example.com", true, null), id);
    }

    [Fact]
    public void Google_without_verified_claim_is_unverified()
    {
        var id = ExternalIdentity.FromPrincipal(
            "Google",
            Principal((ClaimTypes.NameIdentifier, "g1"), (ClaimTypes.Email, "a@b.c"), ("email_verified", "false"))
        );
        Assert.False(id!.EmailVerified);
    }

    [Fact]
    public void Discord_reads_urn_discord_verified_claim()
    {
        var id = ExternalIdentity.FromPrincipal(
            "Discord",
            Principal(
                (ClaimTypes.NameIdentifier, "d1"),
                (ClaimTypes.Name, "Dee"),
                (ClaimTypes.Email, "dee@example.com"),
                ("urn:discord:verified", "true")
            )
        );

        Assert.True(id!.EmailVerified);
        Assert.Equal("d1", id.ProviderKey);
        Assert.Equal("Dee", id.DisplayName);
    }

    [Fact]
    public void Avatar_is_read_from_each_provider_claim()
    {
        var google = ExternalIdentity.FromPrincipal(
            "Google",
            Principal((ClaimTypes.NameIdentifier, "g"), ("urn:google:picture", "https://g/p.png"))
        );
        var discord = ExternalIdentity.FromPrincipal(
            "Discord",
            Principal((ClaimTypes.NameIdentifier, "d"), (ProviderClaims.DiscordAvatarUrl, "https://d/a.png"))
        );
        var facebook = ExternalIdentity.FromPrincipal(
            "Facebook",
            Principal((ClaimTypes.NameIdentifier, "f"), ("picture", "https://f/p.jpg"))
        );

        Assert.Equal("https://g/p.png", google!.AvatarUrl);
        Assert.Equal("https://d/a.png", discord!.AvatarUrl);
        Assert.Equal("https://f/p.jpg", facebook!.AvatarUrl);
    }

    [Fact]
    public void Facebook_is_never_verified()
    {
        var id = ExternalIdentity.FromPrincipal(
            "Facebook",
            Principal(
                (ClaimTypes.NameIdentifier, "f1"),
                (ClaimTypes.Email, "f@example.com"),
                ("email_verified", "true"),
                ("urn:discord:verified", "true")
            )
        );

        Assert.False(id!.EmailVerified);
        Assert.Equal("f@example.com", id.Email);
    }

    [Fact]
    public void Missing_name_identifier_returns_null()
    {
        Assert.Null(ExternalIdentity.FromPrincipal("Google", Principal((ClaimTypes.Email, "a@b.c"))));
    }

    [Fact]
    public void Missing_email_is_null_and_unverified()
    {
        var id = ExternalIdentity.FromPrincipal("Google", Principal((ClaimTypes.NameIdentifier, "g1"), ("email_verified", "true")));
        Assert.Null(id!.Email);
        Assert.False(id.EmailVerified);
    }
}
