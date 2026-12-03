namespace Kingshot_Utils.Tests.Js;

public class NodeRuntimeTests
{
    [Fact]
    public void Missing_node_fails_in_ci()
    {
        Assert.Equal(NodeDecision.Fail, NodeRuntime.Decide(null, ci: true));
    }

    [Fact]
    public void Missing_node_skips_on_a_developer_machine()
    {
        Assert.Equal(NodeDecision.Skip, NodeRuntime.Decide(null, ci: false));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Installed_node_runs_the_tests(bool ci)
    {
        Assert.Equal(NodeDecision.Run, NodeRuntime.Decide("/usr/bin/node", ci));
    }
}
