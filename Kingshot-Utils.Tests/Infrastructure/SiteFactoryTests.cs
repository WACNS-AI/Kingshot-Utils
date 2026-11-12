using Kingshot_Utils.Data;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Infrastructure;

public class SiteFactoryTests
{
    [Fact]
    public async Task Factory_database_is_a_throwaway_test_database()
    {
        using var f = new SiteFactory();
        var name = await f.Services.GetRequiredService<IMySqlDb>().ExecuteScalarAsync<string>("SELECT DATABASE()");
        Assert.StartsWith("kingshot_test_", name);
    }
}
