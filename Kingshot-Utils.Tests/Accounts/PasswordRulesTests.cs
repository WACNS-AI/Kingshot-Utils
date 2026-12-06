using Kingshot_Utils.Diagnostics;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Traffic;
using Microsoft.AspNetCore.Http;
using static Kingshot_Utils.Tests.Accounts.PasswordKit;

namespace Kingshot_Utils.Tests.Accounts;

/// <summary>The pure rules: what an email looks like, what a password must be, and where a token is hidden.</summary>
public class PasswordRulesTests
{
    [Theory]
    [InlineData("  Person@Example.COM ", "person@example.com")]
    [InlineData("a.b+tag@sub.example.org", "a.b+tag@sub.example.org")]
    [InlineData("سارة@example.com", "سارة@example.com")]
    public void Emails_are_trimmed_and_lower_cased(string raw, string expected) => Assert.Equal(expected, EmailAddress.Normalize(raw));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("plain")]
    [InlineData("a@b")]
    [InlineData("@example.com")]
    [InlineData("a@@example.com")]
    [InlineData("a@b@example.com")]
    [InlineData("a b@example.com")]
    [InlineData("a@exa mple.com")]
    [InlineData(".a@example.com")]
    [InlineData("a.@example.com")]
    [InlineData("a..b@example.com")]
    [InlineData("a@example..com")]
    [InlineData("a@.example.com")]
    [InlineData("a@example.com.")]
    [InlineData("Name <a@example.com>")]
    [InlineData("a@example.com,b@example.com")]
    [InlineData("a\r\n@example.com")]
    public void Things_that_are_not_an_address_are_refused(string? raw) => Assert.Null(EmailAddress.Normalize(raw));

    [Fact]
    public void An_address_over_254_characters_or_a_local_part_over_64_is_refused()
    {
        Assert.Null(EmailAddress.Normalize(new string('a', 250) + "@b.co"));
        Assert.Null(EmailAddress.Normalize(new string('a', 65) + "@example.com"));
        Assert.NotNull(EmailAddress.Normalize(new string('a', 64) + "@example.com"));
    }

    [Fact]
    public void The_strength_rule_is_length_a_common_list_and_not_the_email_and_nothing_else()
    {
        Assert.Equal(PasswordProblem.TooShort, PasswordPolicy.Check(null, null, 12));
        Assert.Equal(PasswordProblem.TooShort, PasswordPolicy.Check("", null, 12));
        Assert.Equal(PasswordProblem.TooShort, PasswordPolicy.Check(new string('x', 11), null, 12));
        Assert.Equal(PasswordProblem.None, PasswordPolicy.Check(new string('x', 12), null, 12)); // no composition rule: all lower case, no digit
        Assert.Equal(PasswordProblem.TooLong, PasswordPolicy.Check(new string('x', 129), null, 12));
        Assert.Equal(PasswordProblem.None, PasswordPolicy.Check(new string('x', 128), null, 12));
        Assert.Equal(PasswordProblem.None, PasswordPolicy.Check("correct horse battery staple", null, 12)); // spaces are fine
        Assert.Equal(PasswordProblem.Common, PasswordPolicy.Check("PassWord1234", null, 12)); // the list ignores case
        Assert.Equal(PasswordProblem.Common, PasswordPolicy.Check("qwertyuiop12", null, 12));
        Assert.Equal(PasswordProblem.TooShort, PasswordPolicy.Check("password1234", null, 13)); // shorter than the minimum is a length problem, not a list one
        Assert.Equal(PasswordProblem.SameAsEmail, PasswordPolicy.Check("someone.special@example.com", "someone.special@example.com", 12));
        Assert.Equal(PasswordProblem.SameAsEmail, PasswordPolicy.Check("someone.special", "someone.special@example.com", 12));
        Assert.Equal(PasswordProblem.None, PasswordPolicy.Check(NewPassword(), "someone.special@example.com", 12));
    }

    [Fact]
    public void The_common_list_holds_the_obvious_choices_and_is_not_empty_junk()
    {
        foreach (var p in new[] { "password123", "12345678", "qwerty123", "iloveyou", "letmein123", "kingshot123" })
            Assert.True(CommonPasswords.Contains(p), p);
        Assert.True(CommonPasswords.Contains("  QWERTY123 ")); // trimmed and case-insensitive, as before the list became hashes
        Assert.False(CommonPasswords.Contains(NewPassword()));
        Assert.True(CommonPasswords.Count > 200);
    }

    // ------------------------------------------------------------ redaction --
    [Theory]
    [InlineData("/account/set-password/AbC-_123", "/account/set-password/***")]
    [InlineData("/ACCOUNT/Set-Password/AbC-_123", "/ACCOUNT/Set-Password/***")]
    [InlineData("/account/set-password/AbC123?x=1", "/account/set-password/***?x=1")]
    [InlineData("https://kingshot.example/account/set-password/AbC123", "https://kingshot.example/account/set-password/***")]
    [InlineData("GET /account/set-password/AbC123 responded 404", "GET /account/set-password/*** responded 404")]
    [InlineData("/account/set-password/", "/account/set-password/")]
    [InlineData("/players/123", "/players/123")]
    public void The_set_password_token_is_replaced_wherever_a_path_is_recorded(string path, string expected) =>
        Assert.Equal(expected, SensitivePaths.Redact(path));

    [Fact]
    public void Redaction_keeps_null_and_empty_and_covers_the_free_text_redactor()
    {
        Assert.Null(SensitivePaths.Redact(null));
        Assert.Equal("", SensitivePaths.Redact(""));
        var token = new string('Q', 43);
        Assert.DoesNotContain(token, Redact.Text($"Request starting HTTP/1.1 GET http://h/account/set-password/{token} - -"));
        Assert.DoesNotContain(token, Redact.Text($"System.Exception at /account/set-password/{token}?x=1\n at Foo()"));
    }

    [Fact]
    public void The_request_log_stores_the_path_and_the_referer_without_the_token()
    {
        var token = new string('Z', 43);
        var c = new DefaultHttpContext();
        c.Request.Path = $"/account/set-password/{token}";
        c.Request.Headers.Referer = $"https://kingshot.example/account/set-password/{token}";
        var entry = RequestLogMiddleware.Build(c, new SiteSettings(), DateTime.UtcNow, TimeSpan.Zero, failed: false)!;
        Assert.Equal("/account/set-password/***", entry.Path);
        Assert.Equal("https://kingshot.example/account/set-password/***", entry.Referer);
        Assert.DoesNotContain(token, entry.Path + entry.Referer);
    }
}
