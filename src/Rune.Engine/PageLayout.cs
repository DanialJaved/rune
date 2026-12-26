namespace Rune.Engine;

public enum ReadingLayout { Single, Facing, FacingWithCover }

/// <summary>
/// Immutable row layout of all pages or one active spread at a given zoom and rotation:
/// each page's rectangle in document space (DIPs), centered horizontally.
/// Rebuilt whenever zoom or rotation changes — construction is O(pages) and
/// allocation-light, so that's fine even for huge documents.
/// </summary>
public sealed class PageLayout
{
    // Spacing at 100%. Native pinch scales the entire canvas, including whitespace.
    public const double PageGap = 16;
    public const double Margin = 24;
    public const double ReadingFraction = 0.4;

    private readonly DipRect[] _pageRects;

    public int FirstPage { get; }
    public int LastPage { get; }
    public bool ContainsPage(int index) => index >= FirstPage && index <= LastPage;

    public int AdjacentSpread(int direction)
    {
        int next = direction > 0 ? LastPage + 1 : FirstPage - 1;
        return next < 0 || next >= PageCount ? FirstPage : RowStart(next, Mode);
    }

    public ReadingLayout Mode { get; }
    public double Zoom { get; }
    public int Rotation { get; }
    public double TotalWidth { get; }
    public double TotalHeight { get; }
    public int PageCount => _pageRects.Length;

    /// <param name="pageSizesPoints">Page sizes in PDF points.</param>
    /// <param name="zoom">DIPs per PDF point (1.0 ≈ 100% at 96 DPI).</param>
    /// <param name="rotation">View rotation in quarter turns clockwise (0–3).</param>
    /// <param name="minViewportWidth">Pages are centered within at least this width.</param>
    /// <param name="minViewportHeight">Pages are centered within at least this height, so the canvas always fills the viewport.</param>
    /// <param name="mode">Page grouping for continuous scrolling.</param>
    public PageLayout(IReadOnlyList<(float Width, float Height)> pageSizesPoints, double zoom, int rotation, double minViewportWidth = 0, double minViewportHeight = 0,
        ReadingLayout mode = ReadingLayout.Single, int? activePage = null)
    {
        Mode = mode;
        Zoom = zoom;
        Rotation = ((rotation % 4) + 4) % 4;

        _pageRects = new DipRect[pageSizesPoints.Count];

        double margin = Margin * zoom;
        double gap = PageGap * zoom;
        // Keep document indices stable for the renderer, history, links and search.
        bool paged = activePage.HasValue && PageCount > 0;
        FirstPage = paged ? RowStart(Math.Clamp(activePage.GetValueOrDefault(), 0, PageCount - 1), mode) : 0;
        var spread = paged ? MeasureRow(pageSizesPoints, FirstPage, Rotation, mode) : default;
        LastPage = paged ? spread.Last : PageCount - 1;
        var width = paged ? spread.Width : WidestRow(pageSizesPoints, Rotation, mode);
        TotalWidth = Math.Max(width * zoom + 2 * margin, minViewportWidth);

        double y = margin;
        for (int i = FirstPage; i <= LastPage;)
        {
            var row = MeasureRow(pageSizesPoints, i, Rotation, mode);
            double x = (TotalWidth - row.Width * zoom) / 2;
            for (; i <= row.Last; i++)
            {
                var size = Rotated(pageSizesPoints[i], Rotation);
                _pageRects[i] = new DipRect(x, y, size.Width * zoom, size.Height * zoom);
                x += size.Width * zoom + gap;
            }
            y += row.Height * zoom + gap;
        }
        double contentHeight = pageSizesPoints.Count > 0 ? y - gap + margin : 2 * margin;

        // When the whole document is shorter than the viewport (far zoom-out),
        // grow the layout to fill it and center the pages vertically — a canvas
        // smaller than the viewport shows a mismatched-background box.
        TotalHeight = Math.Max(contentHeight, minViewportHeight);
        double shift = (TotalHeight - contentHeight) / 2;
        if (shift > 0)
        {
            for (int i = FirstPage; i <= LastPage; i++)
            {
                var r = _pageRects[i];
                _pageRects[i] = new DipRect(r.X, r.Y + shift, r.Width, r.Height);
            }
        }
    }

    private static (double Width, double Height) Rotated((float Width, float Height) size, int rotation)
        => rotation % 2 == 0 ? (size.Width, size.Height) : (size.Height, size.Width);

    private static int RowStart(int page, ReadingLayout mode) => mode switch
    {
        ReadingLayout.Facing => page - page % 2,
        ReadingLayout.FacingWithCover when page > 0 => page - (page - 1) % 2,
        _ => page,
    };

    public static (double Width, double Height, int Last) MeasureRow(
        IReadOnlyList<(float Width, float Height)> sizes, int page, int rotation, ReadingLayout mode)
    {
        int first = RowStart(page, mode);
        var left = Rotated(sizes[first], rotation);
        if (first + 1 >= sizes.Count || RowStart(first + 1, mode) != first)
            return (left.Width, left.Height, first);

        var right = Rotated(sizes[first + 1], rotation);
        return (left.Width + PageGap + right.Width, Math.Max(left.Height, right.Height), first + 1);
    }

    public static double WidestRow(IReadOnlyList<(float Width, float Height)> sizes, int rotation, ReadingLayout mode)
    {
        double width = 0;
        for (int i = 0; i < sizes.Count;)
        {
            var row = MeasureRow(sizes, i, rotation, mode);
            width = Math.Max(width, row.Width);
            i = row.Last + 1;
        }
        return width;
    }

    /// <summary>
    /// Fit the current row, even when a wider row elsewhere sets the canvas width.
    /// Restore the anchor at the top centre of the viewport.
    /// </summary>
    public static (double Zoom, PageAnchor Anchor) FitRow(
        IReadOnlyList<(float Width, float Height)> sizes, int page, int rotation, ReadingLayout mode,
        double viewportWidth, double viewportHeight, bool wholePage, double? readingY = null, bool automatic = false)
    {
        var row = MeasureRow(sizes, page, rotation, mode);
        double zoom = viewportWidth / (row.Width + 2 * Margin);
        if (automatic) zoom = Math.Min(1, zoom);
        if (wholePage)
            zoom = Math.Min(zoom, viewportHeight / (row.Height + 2 * Margin));
        zoom = Math.Clamp(zoom, ViewerGeometry.MinZoom, ViewerGeometry.MaxZoom);

        double visibleHeight = viewportHeight / zoom;
        double top = (row.Height - visibleHeight) / 2;
        if (!wholePage && visibleHeight < row.Height + 2 * Margin)
        {
            // Keep the reading line under the same point used for page tracking.
            top = readingY.HasValue
                ? Math.Clamp(readingY.Value - visibleHeight * ReadingFraction, -Margin, row.Height + Margin - visibleHeight)
                : -Margin;
        }
        return (zoom, new PageAnchor(RowStart(page, mode), row.Width / 2, top));
    }

    public DipRect GetPageRect(int pageIndex) => _pageRects[pageIndex];

    /// <summary>Pages in rows intersecting the vertical span [top, bottom). Binary search — O(log n).</summary>
    public (int First, int Last) PagesInVerticalRange(double top, double bottom)
    {
        if (_pageRects.Length == 0 || bottom <= top)
        {
            return (0, -1);
        }

        int first = PageAt(top);
        int end = first + 1 < PageCount && RowStart(first + 1, Mode) == first ? first + 1 : first;
        if (Math.Max(_pageRects[first].Bottom, _pageRects[end].Bottom) <= top)
            first = end + 1;
        if (first > LastPage || _pageRects[first].Y >= bottom)
            return (0, -1);

        int last = first;
        while (last < LastPage && _pageRects[last + 1].Y < bottom)
        {
            last++;
        }
        return (first, last);
    }

    /// <summary>First page of the row at y. Gaps belong to the preceding row.</summary>
    public int PageAt(double y)
    {
        int lo = FirstPage, hi = LastPage;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (_pageRects[mid + 1].Y <= y)
                lo = mid + 1;
            else
                hi = mid;
        }
        return RowStart(lo, Mode);
    }

    public int PageAt(double x, double y)
    {
        int first = PageAt(y);
        if (first + 1 < PageCount && RowStart(first + 1, Mode) == first &&
            x >= _pageRects[first].Right + PageGap * Zoom / 2)
            return first + 1;
        return first;
    }
}
