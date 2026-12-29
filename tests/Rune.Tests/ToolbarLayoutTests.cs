using Rune.Engine;

namespace Rune.Tests;

public class ToolbarLayoutTests
{
    [Theory]
    [InlineData(236, ToolbarLayout.Full)]
    [InlineData(235.5, ToolbarLayout.QuickTools)]
    [InlineData(134, ToolbarLayout.QuickTools)]
    [InlineData(133.5, ToolbarLayout.Menu)]
    [InlineData(32, ToolbarLayout.Menu)]
    [InlineData(31.5, ToolbarLayout.CompactReader)]
    [InlineData(-96, ToolbarLayout.CompactReader)]
    [InlineData(-96.5, ToolbarLayout.MinimalReader)]
    public void UsesTheLargestGroupThatFits(double gap, ToolbarLayout expected)
        => Assert.Equal(expected, ToolbarFit.Choose(gap, 32, 2));

    [Fact]
    public void ResizingBackRestoresTheSameGroupsWithLargerTargets()
    {
        double[] gaps = [304, 172, 40, 0, -180];
        ToolbarLayout[] modes = Enum.GetValues<ToolbarLayout>();
        Assert.Equal(modes, gaps.Select(g => ToolbarFit.Choose(g, 40, 4)));
        Assert.Equal(modes.Reverse(), gaps.Reverse().Select(g => ToolbarFit.Choose(g, 40, 4)));
    }
}
