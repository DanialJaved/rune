namespace Rune.Engine;

public static class ViewerGeometry
{
    public const double MinZoom = 0.1;
    public const double MaxZoom = 6.4;

    // The ScrollViewer's reported viewport can lag an arrange pass. Prefer the
    // new size during resize, then the actual bounds of this window's scroller.
    public static double Extent(double resizing, double actual, double reported)
        => resizing > 0 ? resizing : actual > 0 ? actual : reported;

    // WinUI rejects MinZoomFactor below 0.1. Limit a single gesture to the
    // native 0.1–10 range and recompute after each rebase for the full range.
    public static (float Min, float Max) PinchLimits(double zoom)
        => (Math.Max(0.1f, (float)(MinZoom / zoom)), Math.Min(10f, (float)(MaxZoom / zoom)));

    // Native offsets and the viewport centre are both in scaled DIPs.
    public static PageAnchor PinchAnchor(PageLayout layout, DipRect viewport, double factor)
        => ZoomAnchor.Capture(layout, viewport.X / factor, viewport.Y / factor,
            viewport.Width / (2 * factor), viewport.Height / (2 * factor));
}
