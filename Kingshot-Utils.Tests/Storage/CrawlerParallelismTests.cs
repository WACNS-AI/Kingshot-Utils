using Kingshot_Utils.Crawler;

namespace Kingshot_Utils.Tests.Storage;

public class CrawlerParallelismTests
{
    [Theory]
    [InlineData(128, 30, 24)]
    [InlineData(4, 30, 4)]
    [InlineData(64, 5, 1)]
    public void Parallelism_leaves_room_in_the_background_pool(int wanted, int backgroundPoolSize, int expected) =>
        Assert.Equal(expected, CrawlerJob.CapParallelism(wanted, backgroundPoolSize));
}
