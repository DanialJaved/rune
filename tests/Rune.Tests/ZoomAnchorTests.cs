using Rune.Engine;

namespace Rune.Tests;

/// <summary>
/// Zoom must keep the point under the cursor stationary.
///
/// Optical preview and committed layout must keep the same page-space
/// anchor; fixed viewport filling can change the canvas centring.
public class ZoomAnchorTests
{
    private const double ViewportW = 1200;
    private const double ViewportH = 800;

    private static PageLayout Layout(double zoom, int pages = 1000, float w = 612, float h = 792)
        => new([.. Enumerable.Repeat((w, h), pages)], zoom, rotation: 0, ViewportW, ViewportH);

    /// <summary>
    /// Zooms while holding a viewport point fixed, and returns where the
    /// anchored page point actually lands afterwards. Should be the point we
    /// started from.
    /// </summary>
    private static (double X, double Y) RoundTrip(
        double fromZoom, double toZoom, int page, double localX, double localY,
        double viewportX, double viewportY, int pages = 1000)
    {
        var before = Layout(fromZoom, pages);

        // Put the chosen page point exactly under the viewport position.
        var rect = before.GetPageRect(page);
        double scrollX = rect.X + localX * fromZoom - viewportX;
        double scrollY = rect.Y + localY * fromZoom - viewportY;

        var anchor = ZoomAnchor.Capture(before, scrollX, scrollY, viewportX, viewportY);

        var after = Layout(toZoom, pages);
        var (newScrollX, newScrollY) = ZoomAnchor.Restore(after, anchor, viewportX, viewportY);

        // Where does the page point now sit relative to the viewport position?
        var newRect = after.GetPageRect(page);
        return (newRect.X + localX * toZoom - newScrollX - viewportX,
                newRect.Y + localY * toZoom - newScrollY - viewportY);
    }

    [Theory]
    // Zoom pairs across in, out, and a non-integer ratio...
    [InlineData(1.0, 2.0, 0)]
    [InlineData(1.0, 2.0, 1)]
    [InlineData(1.0, 2.0, 40)]
    [InlineData(1.0, 2.0, 999)]
    [InlineData(0.5, 1.0, 40)]
    [InlineData(2.0, 0.75, 40)]
    [InlineData(2.0, 0.75, 999)]
    [InlineData(1.0, 6.4, 500)]
    [InlineData(6.4, 0.1, 500)]
    public void AnchoredPoint_StaysUnderTheCursor(double fromZoom, double toZoom, int page)
    {
        var (dx, dy) = RoundTrip(fromZoom, toZoom, page, localX: 300, localY: 400,
            viewportX: 640, viewportY: 380);

        Assert.True(Math.Abs(dx) < 0.5, $"horizontal drift {dx:0.###} DIP at page {page}");
        Assert.True(Math.Abs(dy) < 0.5, $"vertical drift {dy:0.###} DIP at page {page}");
    }

    [Theory]
    [InlineData(0, 0)]           // top-left corner of the viewport
    [InlineData(1200, 800)]      // bottom-right corner
    [InlineData(640, 380)]       // middle
    public void AnyViewportPosition_Anchors(double viewportX, double viewportY)
    {
        var (dx, dy) = RoundTrip(1.0, 2.5, page: 40, localX: 200, localY: 500, viewportX, viewportY);

        Assert.True(Math.Abs(dx) < 0.5, $"horizontal drift {dx:0.###}");
        Assert.True(Math.Abs(dy) < 0.5, $"vertical drift {dy:0.###}");
    }

    [Fact]
    public void ShortDocument_VerticalCentringDoesNotBreakTheAnchor()
    {
        // One page at low zoom is shorter than the viewport, so PageLayout
        // shifts every page down to centre it. That shift is a constant the
        // old ratio maths had no way to account for.
        var (dx, dy) = RoundTrip(0.3, 1.2, page: 0, localX: 300, localY: 400,
            viewportX: 500, viewportY: 300, pages: 1);

        Assert.True(Math.Abs(dx) < 0.5, $"horizontal drift {dx:0.###}");
        Assert.True(Math.Abs(dy) < 0.5, $"vertical drift {dy:0.###}");
    }

    [Fact]
    public void NarrowDocument_HorizontalCentringDoesNotBreakTheAnchor()
    {
        // At low zoom the page is narrower than the viewport, so TotalWidth is
        // pinned to the viewport and the page is centred inside it. Zooming in
        // past the viewport width switches which term wins — the transition the
        // ratio maths got most wrong.
        var (dx, dy) = RoundTrip(0.5, 3.0, page: 10, localX: 306, localY: 396,
            viewportX: 600, viewportY: 400);

        Assert.True(Math.Abs(dx) < 0.5, $"horizontal drift {dx:0.###}");
        Assert.True(Math.Abs(dy) < 0.5, $"vertical drift {dy:0.###}");
    }

    [Fact]
    public void LandscapePages_Anchor()
    {
        var before = new PageLayout([.. Enumerable.Repeat((720f, 540f), 50)], 1.0, 0, ViewportW, ViewportH);
        var rect = before.GetPageRect(20);
        var anchor = ZoomAnchor.Capture(before, rect.X + 100 - 400, rect.Y + 200 - 300, 400, 300);

        var after = new PageLayout([.. Enumerable.Repeat((720f, 540f), 50)], 2.2, 0, ViewportW, ViewportH);
        var (sx, sy) = ZoomAnchor.Restore(after, anchor, 400, 300);
        var newRect = after.GetPageRect(20);

        Assert.True(Math.Abs(newRect.X + 100 * 2.2 - sx - 400) < 0.5);
        Assert.True(Math.Abs(newRect.Y + 200 * 2.2 - sy - 300) < 0.5);
    }

    [Fact]
    public void AnchorPastEndOfDocument_IsClampedNotThrown()
    {
        // Pages can be deleted between capture and restore.
        var after = Layout(1.0, pages: 3);
        var stale = new PageAnchor(900, 100, 100);

        var (x, y) = ZoomAnchor.Restore(after, stale, 100, 100);
        Assert.True(double.IsFinite(x) && double.IsFinite(y));
    }

    [Fact]
    public void OldPureScaleFormula_DriftsInViewportFilledCanvas()
    {
        var before = Layout(0.2);
        var after = Layout(0.4);
        double x = ViewportW / 2;
        double oldDocumentX = before.GetPageRect(40).X + 306 * before.Zoom;
        double newDocumentX = after.GetPageRect(40).X + 306 * after.Zoom;
        double incorrectlyScaledX = oldDocumentX * 2;
        Assert.True(Math.Abs(newDocumentX - incorrectlyScaledX) > 100);
        var anchor = ZoomAnchor.Capture(before, oldDocumentX - x, before.GetPageRect(40).Y, x, 0);
        var (sx, _) = ZoomAnchor.Restore(after, anchor, x, 0);
        Assert.Equal(x, newDocumentX - sx, precision: 6);
    }

    [Theory]
    [InlineData(0.1, 1.0, 6.4)]
    [InlineData(0.2, 0.5, 6.4)]
    [InlineData(1.0, 0.1, 6.4)]
    [InlineData(3.2, 0.1, 2.0)]
    [InlineData(6.4, 0.1, 1.0)]
    public void OpticalLimits_AlwaysStayInsideAbsoluteZoomBounds(
        double committed, double expectedMin, double expectedMax)
    {
        var (min, max) = ZoomAnchor.OpticalPreviewLimits(committed, 0.1, 6.4);
        Assert.Equal(expectedMin, min, 5);
        Assert.Equal(expectedMax, max, 5);
        Assert.InRange(committed * min, 0.1 - 1e-6, 6.4);
        Assert.InRange(committed * max, 0.1, 6.4 + 1e-6);
    }

    [Theory]
    [InlineData(0.2, 2.5, 30)] // viewport-filled width
    [InlineData(1.0, 2.0, 40)] // wider than viewport after zoom
    [InlineData(3.0, 0.4, 40)] // narrower than viewport after zoom
    [InlineData(0.3, 0.8, 999)]
    public void OpticalFrame_CentreSurvivesRebase(double committed, double factor, int page)
    {
        var before = Layout(committed);
        const double localX = 306, localY = 350;
        double x = ViewportW / 2, y = ViewportH / 2;
        var rect = before.GetPageRect(page);
        double scaledScrollX = (rect.X + committed * localX) * factor - x;
        double scaledScrollY = (rect.Y + committed * localY) * factor - y;
        var anchor = ZoomAnchor.CaptureOpticalPreview(before,
            scaledScrollX, scaledScrollY, x, y, factor);
        Assert.Equal(page, anchor.PageIndex);
        Assert.Equal(localX, anchor.LocalX, precision: 6);
        Assert.Equal(localY, anchor.LocalY, precision: 6);

        var after = Layout(committed * factor);
        var (sx, sy) = ZoomAnchor.Restore(after, anchor, x, y);
        var newRect = after.GetPageRect(page);
        Assert.Equal(x, newRect.X + anchor.LocalX * after.Zoom - sx, precision: 6);
        Assert.Equal(y, newRect.Y + anchor.LocalY * after.Zoom - sy, precision: 6);
    }

    [Theory]
    [InlineData(0.1, 2.0)]
    [InlineData(1.0, 2.0)]
    [InlineData(4.0, 0.5)]
    public void OpticalFrame_PageSpacingMatchesCommittedLayout(double committed, double factor)
    {
        var before = Layout(committed);
        var after = Layout(committed * factor);
        int page = 38;
        var oldPage = before.GetPageRect(page);
        var newPage = after.GetPageRect(page);
        Assert.Equal(oldPage.Height * factor, newPage.Height, precision: 6);
        double oldGap = before.GetPageRect(page + 1).Y - oldPage.Bottom;
        double newGap = after.GetPageRect(page + 1).Y - newPage.Bottom;
        Assert.Equal(oldGap * factor, newGap, precision: 6);
        Assert.Equal(before.ScaledMargin * factor, after.ScaledMargin, precision: 6);
    }
}
