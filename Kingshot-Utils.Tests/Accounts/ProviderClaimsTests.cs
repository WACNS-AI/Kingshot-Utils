using System.Text.Json;
using Kingshot_Utils.Features.Accounts;

namespace Kingshot_Utils.Tests.Accounts;

public class ProviderClaimsTests
{
    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement;

    [Theory]
    [InlineData("""{"email_verified":true}""", "true")]
    [InlineData("""{"email_verified":"true"}""", "true")]
    [InlineData("""{"email_verified":false}""", "false")]
    [InlineData("""{}""", "false")]
    public void Verified_maps_to_lowercase_strings(string json, string expected) =>
        Assert.Equal(expected, ProviderClaims.Verified("email_verified")(Json(json)));

    [Fact]
    public void Discord_avatar_url_is_built_from_id_and_hash()
    {
        Assert.Equal("https://cdn.discordapp.com/avatars/42/abc.png", ProviderClaims.DiscordAvatar(Json("""{"id":"42","avatar":"abc"}""")));
        Assert.Null(ProviderClaims.DiscordAvatar(Json("""{"id":"42","avatar":null}""")));
    }

    [Fact]
    public void Facebook_picture_is_read_from_nested_data()
    {
        Assert.Equal("https://f/p.jpg", ProviderClaims.FacebookPicture(Json("""{"picture":{"data":{"url":"https://f/p.jpg"}}}""")));
        Assert.Null(ProviderClaims.FacebookPicture(Json("""{"id":"1"}""")));
    }
}
