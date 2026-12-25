using Rune.Engine;

namespace Rune.Tests;

public class HighlightPlacementTests
{
    [Theory]
    [InlineData(20, 40, 35, false, 44)]
    [InlineData(405, 470, 435, true, 401)]
    [InlineData(730, 810, 750, true, 726)]
    [InlineData(-40, 920, 200, false, 204)]
    [InlineData(-40, 920, 625, true, 621)]
    public void PickerUsesVisibleSideOfScrolledSelection(int top, int bottom, int click, bool above, int expectedY)
    {
        var viewport = new DipRect(1559, 30983, 1320, 800);
        var anchor = ViewerGeometry.HighlightAnchor(viewport, 2110, viewport.Y + click,
            new DipRect(viewport.X, viewport.Y + top, viewport.Width, bottom - top), picker: true);
        Assert.Equal(above ? ViewerGeometry.HighlightSide.Top : ViewerGeometry.HighlightSide.Bottom, anchor.Side);
        Assert.Equal(viewport.Y + expectedY, anchor.Y);
        Assert.Equal(2110, anchor.X);
        Assert.Equal(above ? expectedY : 800 - expectedY, anchor.Space);
    }

    [Theory]
    [InlineData(20, ViewerGeometry.HighlightSide.Right, 324)]
    [InlineData(650, ViewerGeometry.HighlightSide.Left, 646)]
    public void PickerFitsBesideShortMark(int left, ViewerGeometry.HighlightSide side, int anchorX)
    {
        var viewport = new DipRect(0, 1000, 980, 650);
        var mark = new DipRect(left, 1340, 300, 30);
        var picker = ViewerGeometry.HighlightAnchor(viewport, left + 10, 1350, mark, picker: true);
        Assert.Equal(side, picker.Side);
        Assert.Equal(anchorX, picker.X);
        Assert.Equal(1350, picker.Y);
        Assert.Equal(viewport.Height, picker.Space);
    }

    [Fact]
    public void PickerCanFlipBelowWhereSmallToolbarFitsAbove()
    {
        var viewport = new DipRect(200, 300, 800, 700);
        var mark = new DipRect(200, 400, 650, 30);
        var bar = ViewerGeometry.HighlightAnchor(viewport, 205, 405, mark, picker: false);
        var picker = ViewerGeometry.HighlightAnchor(viewport, 205, 405, mark, picker: true);
        Assert.Equal(ViewerGeometry.HighlightSide.Top, bar.Side);
        Assert.Equal(ViewerGeometry.HighlightSide.Bottom, picker.Side);
        Assert.Equal(434, picker.Y);
        Assert.Equal(380, picker.X);
    }
}

public class PageLayoutTests
{
    [Theory]
    [InlineData(1810, 900, 900, 1810)]
    [InlineData(0, 1810, 900, 1810)]
    [InlineData(900, 1810, 1810, 900)]
    [InlineData(0, 0, 900, 900)]
    public void Resize_UsesCurrentWindowForVisiblePages(int resizing, int actual, int reported, int expected)
    {
        double height = ViewerGeometry.Extent(resizing, actual, reported);
        Assert.Equal(expected, height);
        var layout = new PageLayout(ThreeLetterPages, 1, 0, 1000, height);
        Assert.Equal(expected == 1810 ? 2 : 1, layout.PagesInVerticalRange(0, height).Last);
    }

    private static readonly (float, float)[] ThreeLetterPages =
    [
        (612f, 792f), (612f, 792f), (612f, 792f),
    ];

    [Fact]
    public void Layout_StacksPagesWithGapsAndMargins()
    {
        var layout = new PageLayout(ThreeLetterPages, zoom: 1.0, rotation: 0);

        Assert.Equal(612 + 2 * PageLayout.Margin, layout.TotalWidth, precision: 3);
        Assert.Equal(2 * PageLayout.Margin + 3 * 792 + 2 * PageLayout.PageGap, layout.TotalHeight, precision: 3);

        var page1 = layout.GetPageRect(1);
        Assert.Equal(PageLayout.Margin, page1.X, precision: 3); // centered == margin when widths are uniform
        Assert.Equal(PageLayout.Margin + 792 + PageLayout.PageGap, page1.Y, precision: 3);
    }

    [Fact]
    public void Layout_ShorterThanViewport_FillsHeightAndCentersPages()
    {
        // One tiny page zoomed way out; viewport is much taller.
        var tiny = new (float, float)[] { (612f, 792f) };
        var layout = new PageLayout(tiny, zoom: 0.2, rotation: 0, minViewportWidth: 1000, minViewportHeight: 900);

        // Canvas grows to fill the viewport so no mismatched-background box shows.
        Assert.Equal(900, layout.TotalHeight, precision: 3);

        // The single page is centered vertically within that height.
        double pageHeight = 792 * 0.2;
        var rect = layout.GetPageRect(0);
        double expectedTop = (900 - (2 * PageLayout.Margin + pageHeight)) / 2 + PageLayout.Margin;
        Assert.Equal(expectedTop, rect.Y, precision: 3);
    }

    [Fact]
    public void Layout_TallerThanViewport_UsesContentHeight()
    {
        var pages = new (float, float)[] { (612f, 792f), (612f, 792f), (612f, 792f) };
        var layout = new PageLayout(pages, zoom: 1.0, rotation: 0, minViewportWidth: 800, minViewportHeight: 600);

        // Content is far taller than the viewport, so min-height doesn't apply.
        Assert.Equal(2 * PageLayout.Margin + 3 * 792 + 2 * PageLayout.PageGap, layout.TotalHeight, precision: 3);
        Assert.Equal(PageLayout.Margin, layout.GetPageRect(0).Y, precision: 3);
    }

    [Fact]
    public void Layout_Rotation90_SwapsPageDimensions()
    {
        var layout = new PageLayout(ThreeLetterPages, zoom: 1.0, rotation: 1);

        var page0 = layout.GetPageRect(0);
        Assert.Equal(792, page0.Width, precision: 3);
        Assert.Equal(612, page0.Height, precision: 3);
    }

    [Fact]
    public void Layout_Zoom_ScalesEverything()
    {
        var layout = new PageLayout(ThreeLetterPages, zoom: 2.0, rotation: 0);
        Assert.Equal(1224, layout.GetPageRect(0).Width, precision: 3);
    }

    [Fact]
    public void PagesInVerticalRange_FindsIntersectingPages()
    {
        var layout = new PageLayout(ThreeLetterPages, zoom: 1.0, rotation: 0);

        // A window straddling the boundary between page 0 and page 1.
        double boundary = layout.GetPageRect(0).Bottom + 1;
        var (first, last) = layout.PagesInVerticalRange(boundary - 100, boundary + 100);
        Assert.Equal(0, first);
        Assert.Equal(1, last);

        // A window entirely inside page 2.
        (first, last) = layout.PagesInVerticalRange(layout.GetPageRect(2).Y + 10, layout.GetPageRect(2).Y + 20);
        Assert.Equal(2, first);
        Assert.Equal(2, last);
    }

    [Fact]
    public void PageAt_ReturnsPageContainingY()
    {
        var layout = new PageLayout(ThreeLetterPages, zoom: 1.0, rotation: 0);
        Assert.Equal(0, layout.PageAt(100));
        Assert.Equal(1, layout.PageAt(layout.GetPageRect(1).Y + 10));
        Assert.Equal(2, layout.PageAt(layout.TotalHeight + 500)); // past the end clamps to last
    }
}

public class TileMathTests
{
    [Theory]
    [InlineData(1.0)]
    [InlineData(1.25)]
    [InlineData(1.5)]
    [InlineData(1.75)]
    [InlineData(2.0)]
    public void FinalTilesShareAPixelAlignedPageOrigin(double raster)
    {
        var logical = new DipRect(63.66, 1047.31, 1578.77, 2203.95);
        int w = (int)Math.Round(logical.Width * raster);
        int h = (int)Math.Round(logical.Height * raster);
        var page = TileMath.RasterBounds(logical, w, h, raster);
        Assert.Equal(Math.Round(logical.X * raster), page.X * raster, 8);
        Assert.Equal(Math.Round(logical.Y * raster), page.Y * raster, 8);
        Assert.Equal(w, page.Width * raster, 8);
        Assert.Equal(h, page.Height * raster, 8);
        var (cols, rows) = TileMath.GridFor(w, h);
        for (int row = 0; row < rows; row++)
        for (int col = 0; col < cols; col++)
        {
            var (x, y, width, height) = TileMath.TileWindow(w, h, row, col);
            Assert.Equal(Math.Round(logical.X * raster) + x + width,
                (page.X + x / raster + width / raster) * raster, 8);
            Assert.Equal(Math.Round(logical.Y * raster) + y + height,
                (page.Y + y / raster + height / raster) * raster, 8);
        }
    }

    [Fact]
    public void SmallPage_IsSingleTile()
    {
        Assert.Equal((1, 1), TileMath.GridFor(800, 1000));
        Assert.Equal((0, 0, 800, 1000), TileMath.TileWindow(800, 1000, 0, 0));
    }

    [Fact]
    public void NoTileEverExceedsTheEdgeLimit()
    {
        // Regression: bitmaps wider than ~1.5k px silently fail to draw in
        // CanvasVirtualControl sessions on some devices, so every produced
        // tile must stay within TileSizePx in both dimensions.
        foreach (var (w, h) in new[] { (1200, 1600), (1763, 1362), (1025, 800), (5000, 4000) })
        {
            var (cols, rows) = TileMath.GridFor(w, h);
            for (int r = 0; r < rows; r++)
            {
                for (int c = 0; c < cols; c++)
                {
                    var (_, _, tw, th) = TileMath.TileWindow(w, h, r, c);
                    Assert.True(tw <= TileMath.TileSizePx && th <= TileMath.TileSizePx,
                        $"page {w}x{h} tile {r},{c} is {tw}x{th}");
                }
            }
        }
    }

    [Fact]
    public void LargePage_SplitsIntoTileGrid()
    {
        var (cols, rows) = TileMath.GridFor(3000, 2500);
        Assert.Equal(3, cols);
        Assert.Equal(3, rows);

        // Last column/row tiles are clipped to the page edge.
        Assert.Equal((2048, 2048, 952, 452), TileMath.TileWindow(3000, 2500, 2, 2));
        Assert.Equal((1024, 0, 1024, 1024), TileMath.TileWindow(3000, 2500, 0, 1));
    }
}

public class RenderRegionTests
{
    private static string CorpusPath(string name) => Path.Combine(AppContext.BaseDirectory, "corpus", name);

    [Fact]
    public void RenderRegion_MatchesWindowOfFullRender()
    {
        using var doc = PdfDocument.Open(CorpusPath("hello.pdf"));

        var full = doc.RenderPage(0, scale: 1.0f);
        var tile = doc.RenderRegion(0, scale: 1.0f, rotation: 0, srcX: 200, srcY: 250, width: 100, height: 80);

        for (int y = 0; y < 80; y++)
        {
            var expected = full.Pixels.AsSpan((y + 250) * full.Stride + 200 * 4, 100 * 4);
            var actual = tile.Pixels.AsSpan(y * tile.Stride, 100 * 4);
            Assert.True(expected.SequenceEqual(actual), $"tile row {y} differs from full render");
        }
    }

    [Fact]
    public void RenderPage_Rotation90_SwapsOutputDimensions()
    {
        using var doc = PdfDocument.Open(CorpusPath("hello.pdf"));
        var bmp = doc.RenderPage(0, scale: 1.0f, rotation: 1);
        Assert.Equal(792, bmp.Width);
        Assert.Equal(612, bmp.Height);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void RenderPage_Rotated_ActuallyDrawsInk(int rotation)
    {
        using var doc = PdfDocument.Open(CorpusPath("hello.pdf"));

        var bmp = doc.RenderPage(0, scale: 1.0f, rotation);

        int nonWhite = 0;
        for (int y = 0; y < bmp.Height; y++)
        {
            for (int x = 0; x < bmp.Width; x++)
            {
                int i = y * bmp.Stride + x * 4;
                if (bmp.Pixels[i] != 0xFF || bmp.Pixels[i + 1] != 0xFF || bmp.Pixels[i + 2] != 0xFF)
                {
                    nonWhite++;
                }
            }
        }
        Assert.True(nonWhite > 100, $"rotation {rotation}: expected text ink, found {nonWhite} non-white pixels");
    }

    [Fact]
    public void RenderRegion_RotatedTile_MatchesWindowOfRotatedFullRender()
    {
        using var doc = PdfDocument.Open(CorpusPath("hello.pdf"));

        var full = doc.RenderPage(0, scale: 1.0f, rotation: 1);          // 792×612
        var tile = doc.RenderRegion(0, scale: 1.0f, rotation: 1, srcX: 100, srcY: 150, width: 120, height: 90);

        for (int y = 0; y < 90; y++)
        {
            var expected = full.Pixels.AsSpan((y + 150) * full.Stride + 100 * 4, 120 * 4);
            var actual = tile.Pixels.AsSpan(y * tile.Stride, 120 * 4);
            Assert.True(expected.SequenceEqual(actual), $"rotated tile row {y} differs from full render window");
        }
    }
}

public class RenderSchedulerTests
{
    private static string CorpusPath(string name) => Path.Combine(AppContext.BaseDirectory, "corpus", name);

    [Fact]
    public void Scheduler_RendersDesiredTilesInOrder()
    {
        using var doc = PdfDocument.Open(CorpusPath("hello.pdf"));

        var rendered = new List<TileKey>();
        using var done = new ManualResetEventSlim();
        using var scheduler = new RenderScheduler((request, bitmap) =>
        {
            lock (rendered)
            {
                rendered.Add(request.Key);
                if (rendered.Count == 2)
                {
                    done.Set();
                }
            }
        });

        scheduler.SetDocument(doc);
        scheduler.SetDesired(
        [
            MakeRequest(doc, pageIndex: 1),
            MakeRequest(doc, pageIndex: 0),
        ]);

        Assert.True(done.Wait(TimeSpan.FromSeconds(10)), "scheduler did not render both tiles in time");
        lock (rendered)
        {
            Assert.Equal(1, rendered[0].PageIndex); // priority order preserved
            Assert.Equal(0, rendered[1].PageIndex);
        }
    }

    [Fact]
    public void Scheduler_SurvivesDocumentSwapMidStream()
    {
        using var doc1 = PdfDocument.Open(CorpusPath("hello.pdf"));
        using var doc2 = PdfDocument.Open(CorpusPath("hello.pdf"));

        using var scheduler = new RenderScheduler((_, _) => { });
        scheduler.SetDocument(doc1);
        scheduler.SetDesired([MakeRequest(doc1, 0), MakeRequest(doc1, 1)]);
        scheduler.SetDocument(doc2); // must drop doc1's pending work without crashing
        scheduler.SetDesired([MakeRequest(doc2, 0)]);
        Thread.Sleep(200);
    }

    private static TileRequest MakeRequest(PdfDocument doc, int pageIndex)
    {
        const float scale = 0.5f;
        var (w, h) = doc.GetPagePixelSize(pageIndex, scale, rotation: 0);
        return new TileRequest(
            new TileKey(pageIndex, TileKey.ToScaleKey(scale), 0, 0, 0, IsPreview: false),
            scale, 0, 0, w, h);
    }
}

public class LargeDocumentTests
{
    private static string CorpusPath(string name) => Path.Combine(AppContext.BaseDirectory, "corpus", name);

    [Fact]
    public void Open_1000PageBook_IsFastAndRendersMidDocument()
    {
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        using var doc = PdfDocument.Open(CorpusPath("book-1000.pdf"));
        stopwatch.Stop();

        Assert.Equal(1000, doc.PageCount);
        // Budget: cold open of a 1000-page file, including all page sizes,
        // must stay well under the 300 ms target for typical files.
        Assert.True(stopwatch.ElapsedMilliseconds < 1500, $"open took {stopwatch.ElapsedMilliseconds} ms");

        var bmp = doc.RenderPage(499, scale: 1.0f);
        Assert.Equal(612, bmp.Width);
    }
}
