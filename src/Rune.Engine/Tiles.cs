namespace Rune.Engine;

/// <summary>
/// Identity of one rendered tile. ScaleKey is the render scale in thousandths
/// (px per PDF point × 1000) so float scales compare exactly.
/// Row/Col are (0,0) for whole-page renders and previews.
/// </summary>
public readonly record struct TileKey(int PageIndex, int ScaleKey, int Rotation, int Row, int Col, bool IsPreview)
{
    public static int ToScaleKey(float scale) => (int)MathF.Round(scale * 1000f);
}

/// <summary>Everything the render thread needs to produce one tile.</summary>
public sealed record TileRequest(
    TileKey Key,
    float Scale,
    int SrcX, int SrcY,
    int WidthPx, int HeightPx);

public static class TileMath
{
    // Snap the page once, then add integral pixel offsets for every tile.
    // The logical layout remains unchanged for hit testing and zoom anchors.
    public static DipRect RasterBounds(DipRect page, int widthPx, int heightPx, double raster)
        => new(Math.Round(page.X * raster) / raster, Math.Round(page.Y * raster) / raster,
            widthPx / raster, heightPx / raster);

    // One viewport plus the prefetch band, with space for two additional
    // full 1024px BGRA tiles. Bound hostile sizes before adding headroom.
    public static long CacheBudget(long requestedBytes)
    {
        const long mib = 1024L * 1024;
        return Math.Clamp(requestedBytes, 8 * mib, 248 * mib) + 8 * mib;
    }

    /// <summary>
    /// Pages up to this size (px, either dimension) render as one bitmap.
    /// Kept equal to <see cref="TileSizePx"/>: bitmaps much wider than ~1.5k px
    /// silently fail to draw inside CanvasVirtualControl sessions on some
    /// devices (observed with 1763px-wide rotated pages), so no bitmap the
    /// viewer creates is allowed past the tile edge.
    /// </summary>
    public const int MaxSingleTilePx = 1024;

    /// <summary>Tile edge for pages that exceed <see cref="MaxSingleTilePx"/>.</summary>
    public const int TileSizePx = 1024;

    public static (int Cols, int Rows) GridFor(int pageWidthPx, int pageHeightPx)
    {
        if (pageWidthPx <= MaxSingleTilePx && pageHeightPx <= MaxSingleTilePx)
        {
            return (1, 1);
        }
        return (1 + (pageWidthPx - 1) / TileSizePx,
                1 + (pageHeightPx - 1) / TileSizePx);
    }

    // Half-open interval. A very large page must cost only the visible rows/columns.
    public static (int Start, int End) VisibleRange(double startPx, double endPx, int count)
        => ((int)Math.Clamp(Math.Floor(startPx / TileSizePx), 0, count),
            (int)Math.Clamp(Math.Ceiling(endPx / TileSizePx), 0, count));

    public static float PreviewScale(float width, float height, float targetWidth, float maxHeight)
    {
        return Math.Min(targetWidth / Math.Max(1f, width), maxHeight / Math.Max(1f, height));
    }

    /// <summary>Pixel window of a tile within its page.</summary>
    public static (int SrcX, int SrcY, int Width, int Height) TileWindow(
        int pageWidthPx, int pageHeightPx, int row, int col)
    {
        var (cols, rows) = GridFor(pageWidthPx, pageHeightPx);
        if (cols == 1 && rows == 1)
        {
            return (0, 0, pageWidthPx, pageHeightPx);
        }
        int x = col * TileSizePx;
        int y = row * TileSizePx;
        return (x, y, Math.Min(TileSizePx, pageWidthPx - x), Math.Min(TileSizePx, pageHeightPx - y));
    }
}
