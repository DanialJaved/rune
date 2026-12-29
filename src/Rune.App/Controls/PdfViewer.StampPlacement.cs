using Microsoft.Graphics.Canvas;
using Microsoft.UI.Xaml.Input;
using Rune.Engine;
using Windows.Foundation;
using Windows.Graphics.DirectX;
using Windows.UI;

namespace Rune.Controls;

// Placing a picture on the page: a signature, or any image the user picked.
//
// The two are the same gesture and the same file format, and only the source
// differs — a signature comes from the pad with its paper keyed out, an image
// comes from the picker exactly as it was taken. So one pipeline serves both,
// and what it was armed with survives only as the label the undo entry carries.
//
// The gesture is deliberately dual: a plain click drops the picture at the size
// last used, which is what makes signing several fields (or stamping a logo on
// several pages) quick, while press-drag-release draws the box explicitly when
// the space is an odd size. Both keep the aspect ratio — a stretched signature
// looks wrong immediately, and so does a stretched photograph.
//
// Ctrl+wheel resizes what is armed; the plain wheel is left alone to scroll,
// because you almost always have to scroll to the spot before you can drop
// anything on it.
public sealed partial class PdfViewer
{
    private byte[]? _pendingBgra;
    private int _pendingPixelW;
    private int _pendingPixelH;
    private CanvasBitmap? _pendingGhost;

    /// <summary>What the undo entry calls this placement: "signature" or "image".</summary>
    private string _pendingLabel = "signature";

    private bool _placingStamp;
    private bool _savingStamp;
    private int _placementPage = -1;
    private Point _placementStart;
    private Point _placementEnd;

    /// <summary>
    /// Where the pointer is while a placement tool is armed but nothing has been
    /// pressed yet, so the ghost can show the landing spot *before* you commit
    /// to it. Null when the pointer is outside the canvas.
    /// </summary>
    private Point? _placementHover;

    /// <summary>Latched when the ghost bitmap can't be built, so it isn't retried every frame.</summary>
    private bool _ghostFailed;

    /// <summary>True while a tool that places a picture is armed.</summary>
    private bool IsPlacementTool => _activeTool is AnnotationTool.Signature or AnnotationTool.Image;

    /// <summary>
    /// Width in page points used by a plain click. Remembered across placements
    /// (and persisted by the shell, per kind) so repeat placing is consistent.
    /// </summary>
    public double PendingWidthPt { get; set; } = 180;

    /// <summary>Raised after a picture is placed, with the width actually used.</summary>
    public event EventHandler<double>? StampPlaced;

    /// <summary>Raised when the wheel resizes the pending picture, so the panel can show the size.</summary>
    public event EventHandler<double>? StampResized;

    public bool HasPendingStamp => _pendingBgra is not null;

    /// <summary>
    /// Arms a picture for placement. Pixels are straight BGRA, as produced by
    /// <see cref="SignaturePad"/> or <see cref="Services.SignatureStore"/>.
    /// </summary>
    /// <param name="label">What undo should call it: "signature" or "image".</param>
    public void SetPendingStamp(byte[] bgra, int width, int height, string label)
    {
        ClearObjectSelection();
        _placementHover = null;
        _pendingBgra = bgra;
        _pendingPixelW = width;
        _pendingPixelH = height;
        _pendingLabel = label;
        _pendingGhost?.Dispose();
        _pendingGhost = null;
        _ghostFailed = false;
        CancelStampPlacement();
    }

    public void ClearPendingStamp()
    {
        _placementHover = null;
        _pendingBgra = null;
        _pendingGhost?.Dispose();
        _pendingGhost = null;
        _ghostFailed = false;
        CancelStampPlacement();
    }

    /// <summary>
    /// Keep a new photo manageable even at high zoom or after a very large previous placement.
    /// </summary>
    public double PictureWidthPt(int width, int height, double remembered)
    {
        if (_layout is null) return 144;
        var page = _layout.GetPageRect(_currentPage);
        double cap = Math.Min(Math.Min(page.Width, ViewportW), Math.Min(page.Height, ViewportH) * width / height);
        double preferred = remembered > 0 ? remembered : width * 0.75;
        return Math.Min(Math.Max(72, preferred), cap * 0.5 / _zoom);
    }

    /// <summary>True when a placement drag was cancelled, so Esc can be consumed.</summary>
    public bool CancelStampPlacement()
    {
        if (!_placingStamp)
        {
            return false;
        }
        _placingStamp = false;
        _placementPage = -1;
        Canvas.Invalidate();
        return true;
    }

    // ---- hover preview ----

    /// <summary>
    /// Tracks the pointer so the pending picture can be previewed under it.
    /// Returns true when the ghost needs redrawing.
    /// </summary>
    private bool UpdateStampHover(Point? docPoint)
    {
        if (!HasPendingStamp || !IsPlacementTool)
        {
            bool had = _placementHover is not null;
            _placementHover = null;
            return had;
        }
        _placementHover = docPoint;
        return true;
    }

    /// <summary>
    /// Scales the pending picture before it is placed. Returns true when the
    /// wheel was consumed, which is what stops the page ZOOMING underneath a
    /// resize gesture — the caller only offers this the modifier-held wheel, so
    /// a plain wheel scrolls the page whether or not a picture is armed.
    /// </summary>
    public bool TryResizePendingStamp(int wheelDelta)
    {
        if (!HasPendingStamp || !IsPlacementTool)
        {
            return false;
        }

        // Multiplicative so each notch feels the same at any size; the range is
        // wide enough for an initial box and a full-page flourish alike.
        double factor = wheelDelta > 0 ? 1.1 : 1 / 1.1;
        PendingWidthPt = Math.Clamp(PendingWidthPt * factor, 24, 720);
        StampResized?.Invoke(this, PendingWidthPt);
        Canvas.Invalidate();
        return true;
    }

    // ---- gesture ----

    /// <summary>
    /// True while the placement in flight was begun by a finger, which decides
    /// how far it has to travel before it counts as a drag rather than a tap.
    /// </summary>
    private bool _placementFromTouch;

    private void BeginStampPlacement(Point docPoint, Pointer pointer, bool touch)
    {
        if (_savingStamp || _layout is null || _document is null || !HasPendingStamp)
        {
            return;
        }
        _placementPage = _layout.PageAt(docPoint.X, docPoint.Y);
        _placementStart = ClampToPage(_placementPage, docPoint);
        _placementEnd = _placementStart;
        _placingStamp = true;
        _placementFromTouch = touch;
        BeginExclusiveGesture(pointer);

        // Draw the ghost from the moment of contact. A mouse has already been
        // previewing it on hover for as long as it took to choose the spot; a
        // finger has no hover, so without this the first thing the user sees of
        // the picture is it landing.
        Canvas.Invalidate();
    }

    private void UpdateStampPlacement(Point docPoint)
    {
        _placementEnd = ClampToPage(_placementPage, docPoint);
        Canvas.Invalidate();
    }

    /// <summary>
    /// The placement box in document space, aspect-locked to the picture.
    /// A drag shorter than a few pixels in either axis counts as a click and
    /// uses the remembered width instead.
    /// </summary>
    private Rect PlacementBox() => PlacementBox(_placementPage, _placementStart, _placementEnd);

    private Rect PlacementBox(int page, Point start, Point end)
    {
        var box = ViewerGeometry.StampBox(_layout!.GetPageRect(page), start.X, start.Y,
            end.X - start.X, end.Y - start.Y, PendingWidthPt * _zoom,
            (double)_pendingPixelH / _pendingPixelW, TouchMetrics.PlacementDragThreshold(_placementFromTouch));
        return new Rect(box.X, box.Y, box.Width, box.Height);
    }

    private async void CommitStampPlacement()
    {
        _placingStamp = false;

        if (_document is not { } document || _layout is null || _placementPage < 0
            || _pendingBgra is not { } bgra)
        {
            Canvas.Invalidate();
            return;
        }

        var box = PlacementBox();
        int page = _placementPage;
        _placementPage = -1;

        // The box is where the picture was drawn; the file wants unrotated
        // page-local. Both corners go through the transform and are normalized,
        // so on a quarter turn the width and height swap along with the axes.
        var (cornerAX, cornerAY) = ToPageLocal(page, new Point(box.X, box.Y));
        var (cornerBX, cornerBY) = ToPageLocal(page, new Point(box.Right, box.Bottom));
        double localX = Math.Min(cornerAX, cornerBX);
        double localY = Math.Min(cornerAY, cornerBY);
        double widthPt = Math.Abs(cornerBX - cornerAX);
        double heightPt = Math.Abs(cornerBY - cornerAY);

        // Turn the pixels the other way so the view's rotation cancels out and
        // the picture reads upright against the content the user was looking at.
        var (stampBgra, pw, ph) = SignatureMatte.RotateQuarterTurns(
            bgra, _pendingPixelW, _pendingPixelH, 4 - _rotation);

        double onScreenWidthPt = box.Width / _zoom;
        string label = _pendingLabel;
        int index = -1;
        AnnotationSpec? spec;
        _savingStamp = true;
        try
        {
            spec = await _scheduler.RunAsync(PdfWorkPriority.Interactive,
                () => document.AddStamp(page, localX, localY, widthPt, heightPt, stampBgra, pw, ph, out index));
        }
        catch (Exception ex)
        {
            if (_document == document && ex is not OperationCanceledException)
            {
                Rune.Services.ErrorLog.Default.Write(nameof(CommitStampPlacement), ex);
                HighlightNotice.Message = $"Could not place the {label}. Try again or choose another image.";
                HighlightNotice.IsOpen = true;
            }
            Canvas.Invalidate();
            return;
        }
        finally
        {
            _savingStamp = false;
        }
        if (_document != document)
        {
            return;
        }

        if (spec is null) return;
        if (_pendingBgra == bgra && IsPlacementTool)
        {
            StampPlaced?.Invoke(this, onScreenWidthPt);
            ClearPendingStamp();
            ActiveTool = AnnotationTool.None;
            _selected = (page, index, new Rect(localX, localY, widthPt, heightPt), StampKind.Image);
            Canvas.Invalidate();
        }

        InvalidatePage(page);
        DocumentEdited?.Invoke(this, EventArgs.Empty);
        RaiseAnnotationAdded(label, page, spec);
    }

    // ---- ghost ----

    /// <summary>
    /// Draws the pending picture where it would land. Called from DrawRegion
    /// alongside DrawLiveInk, so it sits above the page but below nothing else.
    /// </summary>
    private void DrawStampGhost(CanvasDrawingSession session)
    {
        if (_pendingBgra is not { } bgra)
        {
            return;
        }

        // Two states share one preview: hovering before the press (so you can
        // see where it will land and how big it will be), and mid-drag. Without
        // the first, the preview only ever appeared once the spot had already
        // been chosen, which made placement a guess.
        Rect box;
        if (_placingStamp)
        {
            box = PlacementBox();
        }
        else if (_placementHover is { } hover)
        {
            if (_layout is null) return;
            box = PlacementBox(_layout.PageAt(hover.X, hover.Y), hover, hover);
        }
        else
        {
            return;
        }

        EnsureGhostBitmap(bgra);
        if (_pendingGhost is { } ghost)
        {
            session.DrawImage(ghost, box, ghost.Bounds, 0.75f);
        }

        // A dashed outline reads as "not placed yet" even where the picture
        // itself is faint — and it is drawn outside the bitmap's try/catch so a
        // failed ghost degrades to an outline rather than to nothing at all.
        session.DrawRectangle(box, Color.FromArgb(180, 0, 120, 215), 1,
            new Microsoft.Graphics.Canvas.Geometry.CanvasStrokeStyle
            {
                DashStyle = Microsoft.Graphics.Canvas.Geometry.CanvasDashStyle.Dash,
            });
    }

    /// <summary>
    /// Builds the ghost bitmap once per armed picture.
    ///
    /// PREMULTIPLIED, and converted here rather than stored that way: Direct2D
    /// rejects a straight-alpha bitmap outright with
    /// WINCODEC_ERR_UNSUPPORTEDPIXELFORMAT (0x88982F80), while PDFium needs the
    /// straight buffer this converts from. Asking for CanvasAlphaMode.Straight
    /// is what made the hover preview show nothing at all — the throw escaped
    /// DrawStampGhost and took the dashed outline with it, so the whole preview
    /// vanished rather than degrading.
    ///
    /// Failures are swallowed after logging: a preview that cannot be built is
    /// never a reason to take the page's draw pass down.
    /// </summary>
    private void EnsureGhostBitmap(byte[] bgra)
    {
        if (_pendingGhost is not null || _ghostFailed)
        {
            return;
        }

        try
        {
            _pendingGhost = CreatePicturePreview(bgra, _pendingPixelW, _pendingPixelH, 0);
        }
        catch (Exception ex)
        {
            // Latched so a broken buffer doesn't retry on every single frame.
            _ghostFailed = true;
            Rune.Services.ErrorLog.Default.Write(nameof(PdfViewer), ex);
        }
    }

    private CanvasBitmap CreatePicturePreview(byte[] bgra, int width, int height, int rotation)
    {
        // Only the interactive overlay needs to fit inside one Win2D tile.
        double scale = Math.Min(1, (double)TileMath.MaxSingleTilePx / Math.Max(width, height));
        int w = Math.Max(1, (int)Math.Round(width * scale));
        int h = Math.Max(1, (int)Math.Round(height * scale));
        if (scale < 1)
        {
            var preview = new byte[w * h * 4];
            for (int y = 0; y < h; y++)
            {
                int row = (int)((y + 0.5) / h * height) * width;
                for (int x = 0; x < w; x++)
                {
                    int src = row + (int)((x + 0.5) / w * width);
                    Buffer.BlockCopy(bgra, src * 4, preview, (y * w + x) * 4, 4);
                }
            }
            bgra = preview;
        }
        var (pixels, pw, ph) = SignatureMatte.RotateQuarterTurns(bgra, w, h, rotation);
        return CanvasBitmap.CreateFromBytes(Canvas, SignatureMatte.ToPremultiplied(pixels), pw, ph,
            DirectXPixelFormat.B8G8R8A8UIntNormalized, 96, CanvasAlphaMode.Premultiplied);
    }
}
