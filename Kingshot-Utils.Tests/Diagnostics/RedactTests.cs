using System.Diagnostics;
using Kingshot_Utils.Diagnostics;

namespace Kingshot_Utils.Tests.Diagnostics;

public class RedactTests
{
    [Theory]
    [InlineData("redis://:s3cret@host:6379", "s3cret", "host:6379")]
    [InlineData("clone https://ghp_abc123@github.com/x.git failed", "ghp_abc123", "github.com/x.git")]
    [InlineData("socks5://user:pa/ss@proxy:1080 refused", "pa/ss", "proxy:1080")]
    [InlineData("socks5://user:p@ss@proxy:1080 refused", "p@ss", "proxy:1080")]
    [InlineData("http://user:pass@proxy:8080", "pass", "proxy:8080")]
    [InlineData("""{\"apiKey\":\"abc123\",\"page\":2}""", "abc123", "page")]
    [InlineData("""{"apiKey":"abc123","page":2}""", "abc123", "page")]
    [InlineData("client_secret=abc123&grant=x", "abc123", "grant=x")]
    [InlineData("api_key=abc123 access_token=def456", "abc123", "access_token=***")]
    [InlineData("access_token=def456", "def456", "access_token=***")]
    [InlineData("Authorization: Token xyz789 sent", "xyz789", "sent")]
    [InlineData("Authorization: Basic dXNlcjpwYXNz sent", "dXNlcjpwYXNz", "sent")]
    public void Credentials_are_hidden_and_the_rest_stays(string input, string secret, string kept)
    {
        var result = Redact.Text(input);

        Assert.DoesNotContain(secret, result);
        Assert.Contains(kept, result);
    }

    [Theory]
    [InlineData("https://host/path?email=a@b.c")]
    [InlineData("https://host?email=a@b.c")]
    [InlineData("https://host:8080/path?email=a@b.c")]
    [InlineData("https://host:8080/a/b@c")]
    [InlineData("Basic authentication failed")]
    public void Ordinary_text_with_an_at_sign_is_left_alone(string input) => Assert.Equal(input, Redact.Text(input));

    [Theory]
    [InlineData("Basic", " ")]
    [InlineData("Authorization:", " ")]
    [InlineData("Authorization: Basic", " ")]
    [InlineData("http://", "a:")]
    [InlineData("http://", "@")]
    [InlineData("key", " ")]
    [InlineData("\"token\"", ":")]
    [InlineData("a", "=")]
    [InlineData("Bearer", " ")]
    public void Long_hostile_input_finishes_quickly_and_never_throws(string head, string filler)
    {
        var input = head + string.Concat(Enumerable.Repeat(filler, 200_000)) + "!";
        var clock = Stopwatch.StartNew();

        var result = Redact.Text(input);

        Assert.NotNull(result);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), $"took {clock.Elapsed}");
    }

    [Fact]
    public void Time_out_gives_a_fixed_placeholder_never_the_original()
    {
        Assert.DoesNotContain("password", Redact.TimedOut, StringComparison.OrdinalIgnoreCase);
        Assert.NotEmpty(Redact.TimedOut);
    }
}
