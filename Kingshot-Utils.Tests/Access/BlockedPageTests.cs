using Kingshot_Utils.Features.Access;

namespace Kingshot_Utils.Tests.Access;

public class BlockedPageTests
{
    [Fact]
    public void Default_message_is_bilingual()
    {
        var html = BlockedPage.Render(null);

        Assert.Contains("data-ip-blocked", html);
        Assert.Contains("Access from your network has been blocked.", html);
        Assert.Contains("dir=\"rtl\" lang=\"ar\"", html);
        Assert.Contains("تم حظر الوصول من شبكتك.", html);
        Assert.Contains("#0E0F14", html);
        Assert.Contains("403", html);
    }

    [Fact]
    public void Custom_message_is_encoded()
    {
        var html = BlockedPage.Render("<b>x</b> مرحبا");

        Assert.Contains("&lt;b&gt;x&lt;/b&gt;", html);
        Assert.DoesNotContain("<b>x</b>", html);
        Assert.Contains("dir=\"auto\"", html);
        Assert.DoesNotContain("Access from your network has been blocked.", html);
    }

    [Fact]
    public void Is_self_contained()
    {
        var html = BlockedPage.Render(null);

        Assert.DoesNotContain("<script", html);
        Assert.DoesNotContain("<link", html);
        Assert.DoesNotContain("src=\"http", html);
        Assert.DoesNotContain("href=\"http", html);
        Assert.DoesNotContain("url(", html);
    }

    [Fact]
    public void Is_dark_and_responsive()
    {
        var html = BlockedPage.Render(null);

        Assert.StartsWith("<!doctype html>", html);
        Assert.Contains("<html lang=\"en\">", html);
        Assert.Contains("<meta charset=", html);
        Assert.Contains("color-scheme", html);
        Assert.Contains("width=device-width", html);
        Assert.Contains("<title>403</title>", html);
    }
}
