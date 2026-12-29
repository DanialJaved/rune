namespace Rune.Engine;

/// <summary>Finds non-overlapping document-space bands that the native virtual
/// surface did not report as visible. The result is independent of monitor
/// topology, DPI, or the initial top-level window size.</summary>
public static class ViewportCoverage
{
    /// <summary>Convert the live ScrollViewer viewport into content DIPs.</summary>
    public static DipRect ContentViewport(double scrollX, double scrollY,
        double width, double height, double nativeFactor, double contentWidth, double contentHeight)
    {
        if (nativeFactor <= 0 || width <= 0 || height <= 0)
            return default;

        double left = Math.Clamp(scrollX / nativeFactor, 0, contentWidth);
        double top = Math.Clamp(scrollY / nativeFactor, 0, contentHeight);
        double right = Math.Clamp((scrollX + width) / nativeFactor, left, contentWidth);
        double bottom = Math.Clamp((scrollY + height) / nativeFactor, top, contentHeight);
        return new DipRect(left, top, right - left, bottom - top);
    }

    /// <summary>Returns only genuinely missing bands. A small tolerance
    /// prevents a new GPU surface for ordinary fractional-DPI rounding.</summary>
    public static IReadOnlyList<DipRect> MissingBands(DipRect viewport, DipRect reported,
        double tolerance = 2)
    {
        if (viewport.Width <= 0 || viewport.Height <= 0
            || reported.Width <= 0 || reported.Height <= 0)
            return [];
        if (reported.X <= viewport.X + tolerance
            && reported.Y <= viewport.Y + tolerance
            && reported.Right >= viewport.Right - tolerance
            && reported.Bottom >= viewport.Bottom - tolerance)
            return [];

        double left = Math.Clamp(reported.X, viewport.X, viewport.Right);
        double top = Math.Clamp(reported.Y, viewport.Y, viewport.Bottom);
        double right = Math.Clamp(reported.Right, left, viewport.Right);
        double bottom = Math.Clamp(reported.Bottom, top, viewport.Bottom);

        // A stale native region completely outside the actual viewport cannot
        // tell us whether the surface is clipped; wait for its next event.
        if (left >= right || top >= bottom)
            return [];

        // Paint just the uncovered rectangles, not the existing virtual image.
        var bands = new List<DipRect>(4);
        Add(viewport.X, viewport.Y, viewport.Width, top - viewport.Y);
        Add(viewport.X, bottom, viewport.Width, viewport.Bottom - bottom);
        Add(viewport.X, top, left - viewport.X, bottom - top);
        Add(right, top, viewport.Right - right, bottom - top);
        return bands;

        void Add(double x, double y, double w, double h)
        {
            if (w > 0 && h > 0)
                bands.Add(new DipRect(x, y, w, h));
        }
    }
}
