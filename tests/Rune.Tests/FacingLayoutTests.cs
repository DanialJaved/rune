using Rune.Engine;

namespace Rune.Tests;

public class FacingLayoutTests
{
    private static readonly (float Width, float Height)[] Sizes =
        [(100, 200), (150, 100), (120, 300), (50, 80)];

    [Theory]
    [InlineData(0, 0, 0, 0, 1)]
    [InlineData(2, 1, 2, 0, 3)]
    [InlineData(3, 3, 4, 1, 5)]
    [InlineData(5, 5, 5, 3, 5)]
    public void PagedCoverExposesJustOneSpread(int page, int first, int last, int previous, int next)
    {
        var layout = new PageLayout([.. Sizes, (130, 180), (200, 150)], 1.25, 1, 900, 600,
            ReadingLayout.FacingWithCover, page);
        Assert.Equal((first, last), layout.PagesInVerticalRange(-100, 1000));
        Assert.Equal(previous, layout.AdjacentSpread(-1));
        Assert.Equal(next, layout.AdjacentSpread(1));
        Assert.Equal(first, layout.PageAt(0));
        Assert.Equal(last, layout.PageAt(layout.GetPageRect(last).X + 3, 200));
        Assert.Equal(600, layout.TotalHeight);
    }

    [Fact]
    public void PagedSingleIgnoresOtherWidths()
    {
        var layout = new PageLayout(Sizes, 1, 0, activePage: 3);
        Assert.Equal(98, layout.TotalWidth);
        Assert.Equal((3, 3), layout.PagesInVerticalRange(0, 500));
        Assert.Equal(2, layout.AdjacentSpread(-1));
    }

    [Fact]
    public void RowsUseTallestPageAndIncludeBothPagesWhenRepainting()
    {
        var layout = new PageLayout(Sizes, 1.25, 0, mode: ReadingLayout.Facing);
        var left = layout.GetPageRect(0);
        var right = layout.GetPageRect(1);
        Assert.Equal(left.Right + 20, right.X);
        Assert.Equal(left.Y, right.Y);
        Assert.Equal(left.Bottom + 20, layout.GetPageRect(2).Y);
        Assert.Equal((0, 1), layout.PagesInVerticalRange(right.Bottom, left.Bottom));
        Assert.Equal((0, -1), layout.PagesInVerticalRange(left.Bottom, layout.GetPageRect(2).Y));
        Assert.Equal((2, 3), layout.PagesInVerticalRange(layout.GetPageRect(2).Y, layout.TotalHeight));
        Assert.Equal(0, layout.PageAt(left.Right - 1, left.Y));
        Assert.Equal(1, layout.PageAt(right.X, right.Y));
    }

    [Fact]
    public void CoverAndFinalUnpairedPageAreCentered()
    {
        var layout = new PageLayout(Sizes, 1, 0, 900, mode: ReadingLayout.FacingWithCover);
        foreach (int i in new[] { 0, 3 })
        {
            var r = layout.GetPageRect(i);
            Assert.Equal(450, r.X + r.Width / 2);
            Assert.Equal((i, i), layout.PagesInVerticalRange(r.Y, r.Bottom));
        }
        Assert.Equal((1, 2), layout.PagesInVerticalRange(layout.GetPageRect(1).Y, layout.GetPageRect(2).Bottom));
        Assert.Equal(3, layout.PageAt(0, layout.GetPageRect(3).Y));
    }

    [Theory]
    [InlineData(1200, 1, -24)]
    [InlineData(482, 0.5, -138)]
    public void AutomaticZoomFitsSpreadWithoutEnlargingIt(double viewport, double expected, double top)
    {
        var fit = PageLayout.FitRow([(450, 684), (450, 684)], 1, 0, ReadingLayout.Facing,
            viewport, 480, wholePage: false, automatic: true);
        Assert.Equal(expected, fit.Zoom);
        Assert.Equal(new PageAnchor(0, 458, top), fit.Anchor);
    }

    [Fact]
    public void ContinuousWidthCentersCurrentPageDespiteWiderFoldout()
    {
        (float Width, float Height)[] sizes = [(900, 600), (450, 684), (450, 684)];
        var (zoom, anchor) = PageLayout.FitRow(sizes, 1, 0, ReadingLayout.Single, 996, 600, false, 350);
        var layout = new PageLayout(sizes, zoom, 0, 996, 600);
        var (x, y) = ZoomAnchor.Restore(layout, anchor, 498, 0);
        var rect = layout.GetPageRect(1);
        Assert.Equal(2, zoom);
        Assert.Equal(48, rect.X - x);
        Assert.Equal(48, x + 996 - rect.Right);
        Assert.Equal(350, (y + 600 * PageLayout.ReadingFraction - rect.Y) / zoom, 6);

        var start = PageLayout.FitRow(sizes, 0, 0, ReadingLayout.Single, 996, 600, false);
        Assert.Equal(-PageLayout.Margin, start.Anchor.LocalY);
    }

    [Theory]
    [InlineData(ReadingLayout.Facing, 3, 0, 2)]
    [InlineData(ReadingLayout.FacingWithCover, 2, 1, 1)]
    [InlineData(ReadingLayout.Single, 2, 0, 2)]
    public void FitPageCentersEntireCurrentRowRegardlessOfScroll(ReadingLayout mode, int page, int rotation, int first)
    {
        (float Width, float Height)[] sizes = [.. Sizes, (900, 1000), (600, 700)];
        var fit = PageLayout.FitRow(sizes, page, rotation, mode, 800, 400, true, 80);
        Assert.Equal(fit, PageLayout.FitRow(sizes, page, rotation, mode, 800, 400, true, 10));
        var layout = new PageLayout(sizes, fit.Zoom, rotation, 800, 400, mode);
        var (x, y) = ZoomAnchor.Restore(layout, fit.Anchor, 400, 0);
        var left = layout.GetPageRect(first);
        var right = layout.GetPageRect(page);
        Assert.Equal(first, layout.PageAt(y + 400 * PageLayout.ReadingFraction));
        Assert.Equal(left.X - x, x + 800 - right.Right, 6);
        Assert.Equal(left.Y - y, y + 400 - Math.Max(left.Bottom, right.Bottom), 6);
        Assert.True(left.X >= x && left.Y >= y);
        Assert.Equal(PageLayout.Margin * fit.Zoom, Math.Min(left.Y - y, left.X - x), 6);
    }

    [Fact]
    public void WidthLimitedSpreadCanRefitWithoutChangingZoom()
    {
        (float Width, float Height)[] sizes = [(450, 684), (450, 684), (450, 684), (450, 684)];
        var fit = PageLayout.FitRow(sizes, 3, 0, ReadingLayout.Facing, 964, 800, true);
        Assert.Equal(1, fit.Zoom);
        var layout = new PageLayout(sizes, 1, 0, 964, 800, ReadingLayout.Facing);
        var (x, y) = ZoomAnchor.Restore(layout, fit.Anchor, 482, 0);
        Assert.Equal(0, x);
        Assert.Equal(58, layout.GetPageRect(2).Y - y);
        Assert.True(layout.GetPageRect(3).Bottom <= Math.Min(y + 800, layout.TotalHeight));
    }

    [Fact]
    public void RotatedFitAndZoomUseTheRightPage()
    {
        const ReadingLayout mode = ReadingLayout.FacingWithCover;
        Assert.Equal(416, PageLayout.WidestRow(Sizes, 1, mode));
        Assert.Equal((416d, 150d, 2), PageLayout.MeasureRow(Sizes, 2, 1, mode));
        var before = new PageLayout(Sizes, 1, 1, mode: mode);
        var after = new PageLayout(Sizes, 2, 1, mode: mode);
        var r = before.GetPageRect(2);
        var anchor = ZoomAnchor.Capture(before, r.X, r.Y, 10, 20);
        Assert.Equal(new PageAnchor(2, 10, 20), anchor);
        var target = after.GetPageRect(2);
        Assert.Equal((target.X + 10, target.Y + 20), ZoomAnchor.Restore(after, anchor, 10, 20));
    }
}
