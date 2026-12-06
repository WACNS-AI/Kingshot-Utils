using Kingshot_Utils.Tests.Infrastructure;
using static Kingshot_Utils.Tests.ViewAs.ViewAsHarness;

namespace Kingshot_Utils.Tests.ViewAs;

public class ViewAsBannerTests
{
    [Fact]
    public async Task The_arabic_banner_renders_right_to_left_with_arabic_text()
    {
        using var f = NewFactory();
        var target = await AddUserAsync(f, "target", UserName);
        var owner = await OwnerAsync(f);
        owner.SetCookie(".AspNetCore.Culture", "c=ar|uic=ar");
        await StartOkAsync(owner, target);

        var html = await PageAsync(owner, "/");
        Assert.Contains("dir=\"rtl\"", html);
        Assert.Contains("data-viewas=\"readonly\"", html);
        Assert.Contains("تعرض الموقع بصفة", html);
        Assert.Contains("للقراءة فقط", html);
        Assert.Contains("ينتهي خلال", html);
        Assert.Contains(">إيقاف<", html);
        // The name keeps its own direction inside the sentence.
        Assert.Contains("<bdi>" + UserName + "</bdi>", html);

        // The explanation page is Arabic too.
        var blocked = await BodyAsync(await owner.GetAsync("/admin/users"));
        Assert.Contains("غير متاح أثناء العرض بصفة مستخدم", blocked);
    }

    [Fact]
    public async Task The_banner_stylesheet_uses_logical_properties_and_tokens_only()
    {
        var css = await File.ReadAllTextAsync(Path.Combine(RepoPaths.AppRoot(), "wwwroot", "css", "v2", "app", "61-viewas.css"));
        Assert.DoesNotMatch(@"(left|right)", css.Replace("RTL-safe", "")); // logical properties only
        Assert.DoesNotContain("#", css.Replace("/* ", "").Split('\n')[0] == "" ? css : css); // no hex colours
        Assert.DoesNotMatch(@"#[0-9a-fA-F]{3,8}\b", css);
        Assert.DoesNotMatch(@"rgba?\(", css);
    }
}
