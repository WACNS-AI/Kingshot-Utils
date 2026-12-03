namespace Kingshot_Utils.Tests.Speed;

public class SpeedCeilingsTests
{
    [Theory]
    [InlineData(8, 100, 12, 250)]
    [InlineData(1, 400, 3, 600)]
    [InlineData(40, 10, 60, 250)]
    public void From_adds_half_again_with_the_floors(int queries, int ms, int ceilingQueries, int ceilingMs)
    {
        Assert.Equal(new Ceiling(ceilingQueries, ceilingMs), SpeedCeilings.From(queries, ms));
    }
}
