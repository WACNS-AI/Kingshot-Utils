using System.Net;
using Kingshot_Utils.Features.GiftCodes.Redeem;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.GiftCodes;

public class RedeemerTests
{
    [Fact]
    public void Sign_is_md5_of_sorted_fields_and_signing_value()
    {
        var fields = CenturyGamesRedeemer.SignedFields("123456789", 1241, "VIP777", 1794700000, new SiteSettings().GiftRedeemSigningKey);

        Assert.Equal(["cdk", "fid", "kid", "time", "sign"], fields.Select(f => f.Key));
        Assert.Equal("ba7f60471a7b2e9e188d4a112e08a915", fields.Single(f => f.Key == "sign").Value);
    }

    [Theory]
    [InlineData(200, """{"code":0,"data":[],"msg":"SUCCESS","err_code":20000}""", RedeemOutcome.Success)]
    [InlineData(200, """{"code":1,"msg":"RECEIVED.","err_code":40008}""", RedeemOutcome.AlreadyRedeemed)]
    [InlineData(200, """{"code":1,"msg":"SAME TYPE EXCHANGE.","err_code":40011}""", RedeemOutcome.AlreadyRedeemed)]
    [InlineData(200, """{"code":1,"msg":"ROLE NOT EXIST.","err_code":40004}""", RedeemOutcome.InvalidId)]
    [InlineData(200, """{"code":1,"msg":"USER INFO ERROR.","err_code":40020}""", RedeemOutcome.InvalidId)]
    [InlineData(200, """{"code":1,"msg":"TIME ERROR.","err_code":40007}""", RedeemOutcome.CodeDead)]
    [InlineData(200, """{"code":1,"msg":"CDK NOT FOUND.","err_code":40014}""", RedeemOutcome.CodeDead)]
    [InlineData(200, """{"code":1,"msg":"USED.","err_code":40005}""", RedeemOutcome.CodeDead)]
    [InlineData(200, """{"code":1,"msg":"TOO FREQUENT.","err_code":40019}""", RedeemOutcome.RateLimited)]
    [InlineData(429, "Too many", RedeemOutcome.RateLimited)]
    [InlineData(200, """{"code":1,"msg":"CAPTCHA CHECK ERROR.","err_code":40103}""", RedeemOutcome.NeedsManual)]
    [InlineData(200, """{"code":1,"msg":"NOT LOGIN.","err_code":40009}""", RedeemOutcome.Failed)]
    [InlineData(502, "<html>Bad gateway</html>", RedeemOutcome.Failed)]
    [InlineData(200, "<html>maintenance</html>", RedeemOutcome.Failed)]
    [InlineData(200, """{"code":1,"msg":"STOVE LV ERROR.","err_code":40006}""", RedeemOutcome.Rejected)]
    public void Answers_map_to_outcomes(int status, string body, RedeemOutcome expected) =>
        Assert.Equal(expected, CenturyGamesRedeemer.Interpret(status, body).Outcome);

    [Fact]
    public async Task Posts_signed_form_to_the_configured_endpoint()
    {
        var web = new RoutingHttpHandler().On(
            "https://kingshot-giftcode.centurygame.com/api/gift_code",
            HttpStatusCode.OK,
            """{"code":0,"msg":"SUCCESS","err_code":20000}""",
            "application/json"
        );
        using var f = new SiteFactory()
            .WithConfig("Jobs:Enabled", "false")
            .ConfigureTestServices(s => s.AddHttpClient(CenturyGamesRedeemer.ClientName).ConfigurePrimaryHttpMessageHandler(() => web));
        var redeemer = f.Services.GetRequiredService<IGiftCodeRedeemer>();

        var answer = await redeemer.RedeemAsync("123456789", 1241, "VIP777", RedeemExit.Direct, CancellationToken.None);

        Assert.Equal(RedeemOutcome.Success, answer.Outcome);
        var request = Assert.Single(web.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        var form = Assert.Single(web.Bodies);
        Assert.Contains("cdk=VIP777", form);
        Assert.Contains("fid=123456789", form);
        Assert.Contains("kid=1241", form);
        Assert.Contains("sign=", form);
    }

    [Fact]
    public async Task Network_error_is_a_failure_not_an_exception()
    {
        using var f = new SiteFactory().WithConfig("Jobs:Enabled", "false"); // the offline handler throws
        var answer = await f
            .Services.GetRequiredService<IGiftCodeRedeemer>()
            .RedeemAsync("123456789", 1241, "VIP777", RedeemExit.Direct, CancellationToken.None);
        Assert.Equal(RedeemOutcome.Failed, answer.Outcome);
    }
}
