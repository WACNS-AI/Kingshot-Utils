using System.Net;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;

namespace Kingshot_Utils.Tests.GiftCodes;

/// <summary>The forms of a player's own gift-code page, posted as the page renders them, with the effect read back.</summary>
public class MeRenderedFormsTests
{
    private const string Gid = "183828662";

    [Fact]
    public async Task Register_form_registers_the_linked_id()
    {
        using var env = new RedeemEnv();
        await env.PublishAsync("VIP777");
        env.KnowPlayer(Gid);
        var s = await env.PlayerAsync(Gid);

        var page = await (await s.GetAsync("/gift-codes/me")).Content.ReadAsStringAsync();
        var register = RenderedForm.One(page, "/gift-codes/me/register");
        Assert.Empty(register.Offered); // the ID is the signed-in player's own: no box to type one
        var res = await register.SubmitAsync(s);

        Assert.Equal("/gift-codes/me?done=registered", res.Headers.Location!.OriginalString);
        Assert.NotNull(await env.Players.GetAsync(Gid));
    }

    [Fact]
    public async Task Redeem_form_of_a_code_row_starts_a_run_and_remove_asks_then_removes()
    {
        using var env = new RedeemEnv();
        var code = await env.PublishAsync("VIP777");
        env.KnowPlayer(Gid);
        await env.Players.RegisterSelfAsync(Gid);
        var s = await env.PlayerAsync(Gid);

        var page = await (await s.GetAsync("/gift-codes/me")).Content.ReadAsStringAsync();
        var redeem = RenderedForm.One(page, "/gift-codes/me/redeem");
        Assert.Equal(["codeId", "governorId"], redeem.Offered);
        Assert.Equal(Gid, redeem.ValueOf("governorId"));
        Assert.Equal(code.ToString(), redeem.ValueOf("codeId"));
        var started = await redeem.SubmitAsync(s);
        Assert.StartsWith("/gift-codes/me?run=", started.Headers.Location!.OriginalString);
        Assert.True(await Eventually.UntilAsync(async () => await env.StatusAsync(code, Gid) == "success"));

        var after = await (await s.GetAsync("/gift-codes/me")).Content.ReadAsStringAsync();
        var remove = RenderedForm.One(after, "/gift-codes/me/remove");
        Assert.Matches("<button[^>]*k-danger[^>]*data-me-remove|<button[^>]*data-me-remove[^>]*k-danger", after); // the last confirm looks dangerous
        // The form sits in a closed k-confirm, so the first press only asks; the second press submits.
        var removeAt = after.IndexOf("action=\"/gift-codes/me/remove\"", StringComparison.Ordinal);
        var confirm = after.LastIndexOf("<details", removeAt, StringComparison.Ordinal);
        Assert.DoesNotContain("</details>", after[confirm..removeAt]);
        Assert.StartsWith("<details class=\"k-confirm k-confirm--danger\"", after[confirm..]);
        Assert.DoesNotContain(" open", after[confirm..after.IndexOf('>', confirm)]);
        Assert.Equal(Gid, remove.ValueOf("governorId"));
        var removed = await remove.SubmitAsync(s);
        Assert.Equal(HttpStatusCode.Redirect, removed.StatusCode);
        Assert.Equal("/gift-codes/me?done=removed", removed.Headers.Location!.OriginalString);
        Assert.Null(await env.Players.GetAsync(Gid));
    }
}
