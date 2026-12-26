namespace Rune.Engine;

public static class ViewerGeometry
{
    public const double MinZoom = 0.1;
    public const double MaxZoom = 6.4;

    // The ScrollViewer's reported viewport can lag an arrange pass. Prefer the
    // new size during resize, then the actual bounds of this window's scroller.
    public static double Extent(double resizing, double actual, double reported)
        => resizing > 0 ? resizing : actual > 0 ? actual : reported;

    // Shared by the hover preview, drag preview and final insertion.
    public static DipRect StampBox(DipRect page, double x, double y, double dx, double dy,
        double width, double aspect, double threshold)
    {
        bool drag = Math.Max(Math.Abs(dx), Math.Abs(dy)) >= threshold;
        if (drag)
        {
            // Small perpendicular wobbles must not flip the preview over the anchor.
            if (Math.Abs(dx) < threshold) dx = 0;
            if (Math.Abs(dy) < threshold) dy = 0;
            // Project the pointer onto the aspect-locked diagonal in any direction.
            width = Math.Max(16, (Math.Abs(dx) + aspect * Math.Abs(dy)) / (1 + aspect * aspect));
            double roomX = dx < 0 ? x - page.X : page.Right - x;
            double roomY = dy < 0 ? y - page.Y : page.Bottom - y;
            width = Math.Min(width, Math.Max(16, Math.Min(roomX, roomY / aspect)));
        }
        width = Math.Min(width, Math.Min(page.Width, page.Height / aspect));
        double height = width * aspect;
        if (drag && dx < 0) x -= width;
        if (drag && dy < 0) y -= height;
        return new DipRect(Math.Max(page.X, Math.Min(x, page.Right - width)),
            Math.Max(page.Y, Math.Min(y, page.Bottom - height)), width, height);
    }

    public enum HighlightSide { Top, Bottom, Left, Right }

    // Work in the same canvas DIPs as the marked lines, including scroll offsets.
    public static (double X, double Y, HighlightSide Side, double Space) HighlightAnchor(
        DipRect viewport, double x, double y, DipRect mark, bool picker)
    {
        const double gap = 4;
        const double pickerWidth = 360, pickerHeight = 510;
        double above = mark.Y - gap - viewport.Y;
        double below = viewport.Bottom - mark.Bottom - gap;
        double left = mark.X - gap - viewport.X;
        double right = viewport.Right - mark.Right - gap;

        // Leave room for the opacity slider and Apply button beside the text
        // when neither vertical position can show the full picker.
        if (picker && Math.Max(above, below) < pickerHeight && Math.Max(left, right) >= pickerWidth)
        {
            double centerY = viewport.Y + Center(y - viewport.Y, viewport.Height, pickerHeight);
            return left > right
                ? (mark.X - gap, centerY, HighlightSide.Left, viewport.Height)
                : (mark.Right + gap, centerY, HighlightSide.Right, viewport.Height);
        }

        // If a selection spans most of the viewport, anchor near the clicked line.
        if (Math.Max(above, below) < (picker ? 240 : 72))
        {
            above = y - gap - viewport.Y;
            below = viewport.Bottom - y - gap;
        }
        bool useTop = above >= below || (!picker && above >= 72);
        double space = Math.Max(0, useTop ? above : below);
        double centerX = viewport.X + Center(x - viewport.X, viewport.Width, picker ? pickerWidth : 300);
        return (centerX, useTop ? viewport.Y + space : viewport.Bottom - space,
            useTop ? HighlightSide.Top : HighlightSide.Bottom, space);

        static double Center(double position, double extent, double size) =>
            extent <= size ? extent / 2 : Math.Clamp(position, size / 2, extent - size / 2);
    }

    // WinUI rejects MinZoomFactor below 0.1. Limit a single gesture to the
    // native 0.1–10 range and recompute after each rebase for the full range.
    public static (float Min, float Max) PinchLimits(double zoom)
        => (Math.Max(0.1f, (float)(MinZoom / zoom)), Math.Min(10f, (float)(MaxZoom / zoom)));

    // Native offsets and the viewport centre are both in scaled DIPs.
    public static PageAnchor PinchAnchor(PageLayout layout, DipRect viewport, double factor)
        => ZoomAnchor.Capture(layout, viewport.X / factor, viewport.Y / factor,
            viewport.Width / (2 * factor), viewport.Height / (2 * factor));
}
