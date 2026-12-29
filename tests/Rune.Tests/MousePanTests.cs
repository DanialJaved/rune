using System.Text.Json;
using Rune.Engine;
using Rune.Services;

namespace Rune.Tests;

public class MousePanTests
{
    [Theory]
    [InlineData(120, -30, 200, 150)]
    [InlineData(120, 30, 200, 90)]
    [InlineData(120, -200, 200, 200)]
    [InlineData(20, 200, 200, 0)]
    [InlineData(10, -20, 0, 0)]
    public void NextOffset_GrabsPageAndClampsToScrollRange(double offset, double delta, double extent, double expected)
        => Assert.Equal(expected, MousePan.NextOffset(offset, delta, extent));

    [Fact]
    public void NextOffset_ImmediatelyMovesAwayFromClampedEdgeWhenDragReverses()
    {
        var offset = MousePan.NextOffset(90, -70, 100);
        Assert.Equal(100, offset);
        Assert.Equal(95, MousePan.NextOffset(offset, 5, 100));
    }

    [Fact]
    public void MiddleMouseDragScroll_DefaultsOnForExistingSettings()
        => Assert.True(JsonSerializer.Deserialize<AppSettings>("{\"Theme\":\"Dark\"}")!.MiddleMouseDragScroll);

    [Fact]
    public void MiddleMouseDragScroll_DisabledPreferenceRoundTrips()
    {
        var json = JsonSerializer.Serialize(new AppSettings { MiddleMouseDragScroll = false });
        Assert.False(JsonSerializer.Deserialize<AppSettings>(json)!.MiddleMouseDragScroll);
    }
}
