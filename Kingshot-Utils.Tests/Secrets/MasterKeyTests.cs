using Kingshot_Utils.Secrets;
using Microsoft.Extensions.Configuration;

namespace Kingshot_Utils.Tests.Secrets;

public class MasterKeyTests
{
    private static IConfiguration Config(string? key) =>
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Secrets:MasterKey"] = key }).Build();

    [Fact]
    public void Missing_key_throws_with_setup_command()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => MasterKey.FromConfiguration(Config(null)));
        Assert.Contains("dotnet user-secrets set \"Secrets:MasterKey\"", ex.Message);
        Assert.Contains("openssl rand -base64 32", ex.Message);
    }

    [Fact]
    public void Short_key_throws()
    {
        var key = Convert.ToBase64String(new byte[16]);
        var ex = Assert.Throws<InvalidOperationException>(() => MasterKey.FromConfiguration(Config(key)));
        Assert.DoesNotContain(key, ex.Message);
    }

    [Fact]
    public void Non_base64_throws() =>
        Assert.Throws<InvalidOperationException>(() => MasterKey.FromConfiguration(Config("not base64 !!!")));

    [Fact]
    public void Valid_32_byte_key_loads()
    {
        var raw = Enumerable.Range(1, 32).Select(i => (byte)i).ToArray();
        var key = MasterKey.FromConfiguration(Config(Convert.ToBase64String(raw)));
        Assert.Equal(32, key.Bytes.Length);
        Assert.True(key.Bytes.SequenceEqual(MasterKey.FromConfiguration(Config(Convert.ToBase64String(raw))).Bytes)); // deterministic
        Assert.False(key.Bytes.SequenceEqual(raw));
    }
}
