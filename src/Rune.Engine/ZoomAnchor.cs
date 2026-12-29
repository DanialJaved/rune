namespace Rune.Engine;

/// <summary>
/// A point on the page, in PDF points from that page's top-left corner.
///
/// This is the one description of "where the user is looking" that survives a
/// zoom change untouched — which is exactly why zoom anchoring is expressed in
/// it rather than in document coordinates.
/// </summary>
public readonly record struct PageAnchor(int PageIndex, double LocalX, double LocalY);

/// <summary>
/// Keeps a chosen point stationary on screen across a zoom change.
///
/// A narrow or short document is centred within the viewport. This extra
/// whitespace does not scale with zoom, even though page gaps and margins do.
/// Capturing the anchor in page space sidesteps the whole problem: the page
/// rectangle is looked up fresh from the new layout, so margins, gaps and
/// centring are whatever that layout says they are.
/// </summary>
public static class ZoomAnchor
{
    /// <summary>
    /// Describes the document point currently under <paramref name="viewportX"/>,
    /// <paramref name="viewportY"/> (a position within the viewport, e.g. the
    /// mouse cursor) as a page-relative anchor.
    /// </summary>
    /// <param name="layout">The layout in effect right now.</param>
    /// <param name="scrollX">Current horizontal scroll offset.</param>
    /// <param name="scrollY">Current vertical scroll offset.</param>
    public static PageAnchor Capture(
        PageLayout layout, double scrollX, double scrollY, double viewportX, double viewportY)
    {
        double documentX = scrollX + viewportX;
        double documentY = scrollY + viewportY;

        int page = layout.PageAt(documentX, documentY);
        var rect = layout.GetPageRect(page);

        // Divide out the zoom so the result is in PDF points — the same
        // convention TextRect, AnnotationInfo and FormFieldInfo all use.
        return new PageAnchor(
            page,
            (documentX - rect.X) / layout.Zoom,
            (documentY - rect.Y) / layout.Zoom);
    }

    /// <summary>
    /// The scroll offsets that put <paramref name="anchor"/> back under
    /// <paramref name="viewportX"/>, <paramref name="viewportY"/> in a new
    /// layout. Offsets may fall outside the scrollable range; the caller is
    /// expected to let the ScrollViewer clamp them.
    /// </summary>
    public static (double X, double Y) Restore(
        PageLayout layout, PageAnchor anchor, double viewportX, double viewportY)
    {
        // Clamp: a page mutation between capture and restore can leave the
        // anchor pointing past the end of a now-shorter document.
        int page = Math.Clamp(anchor.PageIndex, 0, Math.Max(0, layout.PageCount - 1));
        var rect = layout.GetPageRect(page);

        return (rect.X + anchor.LocalX * layout.Zoom - viewportX,
                rect.Y + anchor.LocalY * layout.Zoom - viewportY);
    }
}
