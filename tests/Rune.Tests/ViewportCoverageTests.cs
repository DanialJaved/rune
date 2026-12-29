using Rune.Engine;

namespace Rune.Tests;

public class ViewportCoverageTests
{
    [Fact]
    public void PortraitSecondary_TailBelowLandscapeMonitorIsUncovered()
    {
        var viewport = ViewportCoverage.ContentViewport(0, 1250, 1080, 1750, 1, 1000, 10000);
        var visible = new DipRect(0, 1250, 1000, 1000);
        var missing = ViewportCoverage.MissingBands(viewport, visible);

        Assert.Single(missing);
        Assert.Equal(new DipRect(0, 2250, 1000, 750), missing[0]);
    }

    [Fact]
    public void FullCoverage_NoFallbackNeeded()
    {
        var viewport = new DipRect(200, 1250, 1080, 1750);
        var reported = new DipRect(190, 1249, 1090, 1750);
        Assert.Empty(ViewportCoverage.MissingBands(viewport, reported));
    }

    [Fact]
    public void SmallerRegionMayBeClippedAtAllFourEdges()
    {
        var viewport = new DipRect(100, 200, 500, 700);
        var reported = new DipRect(120, 230, 460, 640);
        var bands = ViewportCoverage.MissingBands(viewport, reported);

        Assert.Equal(4, bands.Count);
        Assert.Equal(viewport.Width * viewport.Height - reported.Width * reported.Height,
            bands.Sum(x => x.Width * x.Height));
        Assert.All(bands, x => Assert.False(x.Intersects(reported)));
        for (int i = 0; i < bands.Count; ++i)
            for (int j = i + 1; j < bands.Count; ++j)
                Assert.False(bands[i].Intersects(bands[j]));
    }

    [Fact]
    public void SubpixelRoundingDoesNotAllocateAFallback()
    {
        var viewport = new DipRect(100, 200, 500, 700);
        Assert.Empty(ViewportCoverage.MissingBands(viewport, new DipRect(100.2, 200.5, 499.1, 699)));
    }

    [Fact]
    public void NativeOpticalFactorConvertsTheViewportToContentCoordinates()
    {
        var viewport = ViewportCoverage.ContentViewport(400, 2000, 1200, 1800, 2, 1800, 10000);
        Assert.Equal(new DipRect(200, 1000, 600, 900), viewport);
    }

    [Fact]
    public void ClampsToTheActualDocumentExtent()
    {
        var viewport = ViewportCoverage.ContentViewport(600, 800, 900, 1200, 1, 800, 1100);
        Assert.Equal(new DipRect(600, 800, 200, 300), viewport);
    }

    [Fact]
    public void StaleOrEmptyNativeReportingIsNotMistakenForClipping()
    {
        var viewport = new DipRect(100, 200, 500, 700);
        Assert.Empty(ViewportCoverage.MissingBands(viewport, default));
        Assert.Empty(ViewportCoverage.MissingBands(viewport, new DipRect(100, 10000, 500, 700)));
    }
}
