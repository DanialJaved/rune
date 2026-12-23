using Rune.Engine;

namespace Rune.Tests;

public class ReadingSafetyTests
{
    [Theory]
    [InlineData("file:///sample.pdf")]
    [InlineData("mailto:example@example.org")]
    [InlineData("https://example.org@invalid.test/")]
    [InlineData("https://example.org/\u202etest")]
    [InlineData("https://example.org/\n")]
    [InlineData("https://example.org\\page")]
    [InlineData("/relative")]
    public void AmbiguousOrNonWebTargetsAreRejected(string url)
        => Assert.Null(WebLink.Parse(url));

    [Fact]
    public void ConfirmationUsesAsciiHostAndPreservesEscapes()
    {
        var uri = WebLink.Parse("https://bücher.example:8080/a%20b?q=a%2Fb#section");
        Assert.Equal("https://xn--bcher-kva.example:8080/a%20b?q=a%2Fb#section", uri?.AbsoluteUri);
        Assert.Null(WebLink.Parse("https://example.org/" + new string('a', 8192)));
    }

    [Theory]
    [InlineData(0, 16)]
    [InlineData(8, 16)]
    [InlineData(28, 36)]
    [InlineData(160, 168)]
    [InlineData(300, 256)]
    public void TileBudgetScalesWithRequiredArea(long requestedMiB, long expectedMiB)
        => Assert.Equal(expectedMiB << 20, TileMath.CacheBudget(requestedMiB << 20));

    [Fact]
    public void TileBudgetDoesNotOverflow()
        => Assert.Equal(256L << 20, TileMath.CacheBudget(long.MaxValue));

    [Fact]
    public void LargeGridOnlyVisitsIntersectingTiles()
    {
        var (cols, rows) = TileMath.GridFor(int.MaxValue, int.MaxValue);
        Assert.Equal(2097152, cols);
        Assert.Equal(cols, rows);
        Assert.Equal((0, 1), TileMath.VisibleRange(-12, 1024, cols));
        Assert.Equal((1, 3), TileMath.VisibleRange(1024, 2048.1, cols));
        Assert.Equal((cols - 1, cols), TileMath.VisibleRange(int.MaxValue - 32, 1e15, cols));
        Assert.Equal((0, 0), TileMath.VisibleRange(-2000, -1, rows));
    }

    [Theory]
    [InlineData(1, 10000000)]
    [InlineData(90000, 1)]
    [InlineData(612, 792)]
    public void PreviewHonoursBothEdges(float width, float height)
    {
        float scale = TileMath.PreviewScale(width, height, 252, 480);
        Assert.InRange(width * scale, 0, 252.001f);
        Assert.InRange(height * scale, 0, 480.001f);
    }
}
