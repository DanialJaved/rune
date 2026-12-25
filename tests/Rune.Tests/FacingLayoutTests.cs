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
