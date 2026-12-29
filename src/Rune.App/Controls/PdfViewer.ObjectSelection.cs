using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml;
using Rune.Engine;
using Rune.Styles;
using Windows.Foundation;

namespace Rune.Controls;

// Selecting something already placed on the page, so it can be moved or resized
// instead of erased and put back.
//
// Only stamps are selectable, and Rune writes two kinds of them: a picture (a
// signature, or an image the user placed) and a text box. Markup is anchored to
// the words it covers and dragging it off them would be wrong, and ink is a path
// rather than a rect.
//
// The two kinds select, move and delete identically. They differ in one place
// only, and it is the interesting one: a picture is resized by scaling its
// pixels, while a text box is resized by RE-FLOWING its words into the new
// width at the same point size. That is the whole reason for keeping text as
// text rather than as a picture of text.
//
// Which means only a picture is aspect-locked. Stretching a photograph looks
// wrong immediately, so its corner drag moves width and height together; a text
// box has no aspect to keep, because its height is not a thing anyone chooses —
// it is however tall the words come out once they have wrapped. So the drag
// sets the width and the height is read back from the document afterwards.
public sealed partial class PdfViewer
{
    /// <summary>
    /// What is selected: which page, which annotation, where it sits (page
    /// points), and which kind it is.
    /// </summary>
    private (int Page, int Index, Rect Local, StampKind Kind)? _selected;

    private Rect? _pictureOriginal;
    private CanvasBitmap? _picturePreview;
    private int _previewVersion;

    private async void BeginPicturePreview()
    {
        if (_selected is not { Kind: StampKind.Image } item || _document is not { } document ||
            _picturePreview != null) return;
        int version = ++_previewVersion;
        try
        {
            var image = await _scheduler.RunAsync(PdfWorkPriority.Interactive,
                () => document.TryReadStampImage(item.Page, item.Index));
            if (version != _previewVersion || image == null || document != _document) return;
            _picturePreview = CreatePicturePreview(image.Bgra, image.Width, image.Height, _rotation);
            Canvas.Invalidate();
        }
        catch (Exception ex) { Rune.Services.ErrorLog.Default.Write("Picture preview", ex); }
    }

    private bool ReviewPicture(Rect before)
    {
        if (_selected is not { Kind: StampKind.Image } item) return false;
        _resizeCorner = -1;
        _draggingStamp = false;
        _pictureOriginal ??= before;
        if (_pictureOriginal.Value.Equals(item.Local)) EndPicturePreview();
        else PictureActions.Visibility = Visibility.Visible;
        Canvas.Invalidate();
        return true;
    }

    private void EndPicturePreview()
    {
        _previewVersion++;
        _picturePreview?.Dispose();
        _picturePreview = null;
        _pictureOriginal = null;
        PictureActions.Visibility = Visibility.Collapsed;
    }

    private void ApplyPicture_Click(object sender, RoutedEventArgs e)
    {
        if (_pictureOriginal is not { } before || _selected is not { } item) return;
        EndPicturePreview();
        if (item.Local.Width == before.Width && item.Local.Height == before.Height) CommitStampDrag();
        else CommitStampResize();
    }

    private void CancelPicture_Click(object sender, RoutedEventArgs e)
    {
        if (_pictureOriginal is { } before && _selected is { } item)
            _selected = (item.Page, item.Index, before, item.Kind);
        EndPicturePreview();
        Canvas.Invalidate();
    }

    private bool _draggingStamp;
    private Point _stampDragStart;
    private Point _stampDragOffset;

    /// <summary>
    /// Where the object sat before a move or a resize started. Both previews
    /// mutate <c>_selected</c> live, so a gesture the system cancels — which on
    /// touch is routine — has to have something to put back, or the selection
    /// frame is left claiming a size and position the document never took.
    /// </summary>
    private Rect _dragBefore;
    private Rect _resizeBefore;

    // ---- resize ----

    /// <summary>Which corner is being dragged (0 TL, 1 TR, 2 BR, 3 BL), or -1.</summary>
    private int _resizeCorner = -1;

    /// <summary>The corner that stays put for the duration of a resize, in page points.</summary>
    private Point _resizeAnchor;

    /// <summary>Width ÷ height at the moment the resize started, so the drag cannot distort it.</summary>
    private double _resizeAspect = 1;

    /// <summary>
    /// Handle size in DIPs, as DRAWN. Big enough to grab with a mouse, small
    /// enough not to swamp a short signature. What a finger may grab it from is
    /// a separate and much larger number — see <see cref="TouchMetrics"/>.
    /// </summary>
    private const double HandleSizeDip = TouchMetrics.HandleDrawDip;

    /// <summary>No dimension below this, in page points — an object dragged to nothing cannot be grabbed again.</summary>
    private const double MinStampPt = 12;

    private bool IsResizingStamp => _resizeCorner >= 0;

    /// <summary>True while something placed is selected, so Esc and Delete can be claimed.</summary>
    public bool HasSelectedObject => _selected is not null || _highlight is not null;

    /// <summary>FPDF_ANNOT_SUBTYPE_STAMP.</summary>
    private const int StampSubtype = 13;

    /// <summary>
    /// Abandons a corner drag and puts the frame back where the document still
    /// has it. Nothing was written, so there is nothing to undo.
    /// </summary>
    private void CancelStampResize()
    {
        if (!IsResizingStamp)
        {
            return;
        }
        _resizeCorner = -1;
        if (_selected is { } selected)
        {
            _selected = (selected.Page, selected.Index, _resizeBefore, selected.Kind);
            Canvas.Invalidate();
        }
    }

    /// <summary>Abandons a move, same as above.</summary>
    private void CancelStampDrag()
    {
        if (!_draggingStamp)
        {
            return;
        }
        _draggingStamp = false;
        if (_selected is { } selected)
        {
            _selected = (selected.Page, selected.Index, _dragBefore, selected.Kind);
            Canvas.Invalidate();
        }
    }

    /// <summary>Drops the selection. Returns true when there was one, so Esc can be consumed.</summary>
    public bool ClearObjectSelection()
    {
        if (ClearHighlight()) return true;
        if (_selected is null)
        {
            return false;
        }
        EndPicturePreview();
        _selected = null;
        _draggingStamp = false;
        _resizeCorner = -1;
        Canvas.Invalidate();
        return true;
    }

    // ---- selection ----

    /// <summary>
    /// Handles a press with no tool armed: selects a placed object under the
    /// pointer, or starts dragging one that is already selected. Returns true
    /// when the press was consumed.
    ///
    /// Runs before links and text selection but is deliberately narrow — only
    /// a press actually inside an object's rect is taken, so ordinary text
    /// selection everywhere else on the page is untouched.
    /// </summary>
    private bool TryHandleStampPress(Point docPoint, Pointer pointer, bool touch)
    {
        if (_layout is null || _document is null)
        {
            return false;
        }

        // Dragging the current selection takes priority: no round-trip, and it
        // keeps the grab responsive on the very first move.
        if (_selected is { } selected && _layout.ContainsPage(selected.Page))
        {
            int page = selected.Page;
            var local = ToPageLocal(page, docPoint);

            // Handles are checked before the body: they overlap the corners, and
            // a press there means resize, not move.
            int corner = HitTestStampHandle(selected.Local, local, touch);
            if (corner >= 0)
            {
                _resizeCorner = corner;
                _resizeBefore = selected.Local;
                _resizeAspect = selected.Local.Width / Math.Max(1e-6, selected.Local.Height);
                // The corner diagonally opposite is what stays still.
                _resizeAnchor = corner switch
                {
                    0 => new Point(selected.Local.Right, selected.Local.Bottom),
                    1 => new Point(selected.Local.X, selected.Local.Bottom),
                    2 => new Point(selected.Local.X, selected.Local.Y),
                    _ => new Point(selected.Local.Right, selected.Local.Y),
                };
                BeginPicturePreview();
                BeginExclusiveGesture(pointer);
                return true;
            }

            // The body is widened for a finger the same way the handles are, so
            // grabbing a thin signature to move it does not need mouse aim.
            double slop = TouchSlopPt(touch);
            var body = new Rect(
                selected.Local.X - slop, selected.Local.Y - slop,
                selected.Local.Width + (slop * 2), selected.Local.Height + (slop * 2));
            if (body.Contains(new Point(local.X, local.Y)))
            {
                _draggingStamp = true;
                _dragBefore = selected.Local;
                _stampDragStart = docPoint;
                _stampDragOffset = new Point(local.X - selected.Local.X, local.Y - selected.Local.Y);
                BeginPicturePreview();
                BeginExclusiveGesture(pointer);
                return true;
            }
        }

        if (_pictureOriginal != null) return true;
        SelectStampAt(docPoint, TouchSlopPt(touch));

        // Never consume the press itself. The hit-test is asynchronous, so
        // claiming it here would swallow a click that turns out to have landed
        // on nothing — and with it the text selection the user meant to start.
        return false;
    }

    private async void SelectStampAt(Point docPoint, double slop = 0)
    {
        if (_layout is null || _document is not { } document)
        {
            return;
        }

        int page = _layout.PageAt(docPoint.X, docPoint.Y);
        var local = ToPageLocal(page, docPoint);

        // The kind comes back on the same hop as the hit test. Asking for it
        // separately would be a second round-trip on every click on a page.
        (AnnotationInfo? Hit, StampKind Kind) found;
        try
        {
            found = await _scheduler.RunAsync(PdfWorkPriority.Interactive, () =>
            {
                var hit = document.GetAnnotations(page).LastOrDefault(a =>
                    a.Subtype == StampSubtype &&
                    local.X >= a.X - slop && local.X <= a.X + a.Width + slop &&
                    local.Y >= a.Y - slop && local.Y <= a.Y + a.Height + slop);
                return (hit, hit is null ? StampKind.None : document.GetStampKind(page, hit.Index));
            });
        }
        catch
        {
            return;
        }
        if (_document != document)
        {
            return;
        }

        // A stamp Rune cannot edit is not worth selecting: the handles would
        // draw and then refuse every drag.
        var next = found.Hit is { } hit && found.Kind != StampKind.None
            ? (page, hit.Index, new Rect(hit.X, hit.Y, hit.Width, hit.Height), found.Kind)
            : ((int Page, int Index, Rect Local, StampKind Kind)?)null;

        if (next?.Index != _selected?.Index || next?.Page != _selected?.Page)
        {
            _selected = next;
            Canvas.Invalidate();
        }
    }

    // ---- resize ----

    /// <summary>
    /// Which corner handle a page-local point is on, or -1.
    ///
    /// The handles are drawn at a fixed size in DIPs so they stay grabbable at
    /// any zoom, which means the hit area has to be converted back into page
    /// points rather than being a constant. The tolerance is generous — a
    /// signature is often only a few points tall, and missing the handle to
    /// start a move instead is a worse outcome than the reverse.
    /// </summary>
    private int HitTestStampHandle(Rect local, (double X, double Y) point, bool touch)
    {
        double reach = TouchMetrics.HandleReachPt(touch, _zoom);

        var corners = new[]
        {
            new Point(local.X, local.Y),
            new Point(local.Right, local.Y),
            new Point(local.Right, local.Bottom),
            new Point(local.X, local.Bottom),
        };

        for (int i = 0; i < corners.Length; i++)
        {
            if (Math.Abs(point.X - corners[i].X) <= reach && Math.Abs(point.Y - corners[i].Y) <= reach)
            {
                return i;
            }
        }
        return -1;
    }

    /// <summary>
    /// Live preview of a corner drag.
    ///
    /// A picture is aspect-locked: the pointer's distance from the anchor sets
    /// the width and the height follows, so it keeps its proportions however the
    /// corner is dragged. A text box is not, because it has no proportions to
    /// keep — the drag sets the width alone and the preview holds the height it
    /// already had, since what the words will actually wrap to is not known
    /// until the document has re-laid them out on release.
    ///
    /// Committing happens on release either way.
    /// </summary>
    private void UpdateStampResize(Point docPoint)
    {
        if (!IsResizingStamp || _selected is not { } selected || _layout is null)
        {
            return;
        }

        var local = ToPageLocal(selected.Page, docPoint);
        var size = _pageSizes[selected.Page];
        bool isText = selected.Kind == StampKind.Text;

        // Keep the whole object on the page. The anchor is fixed, so the room
        // available is the distance from it to whichever edge the drag is
        // heading for.
        double roomX = local.X >= _resizeAnchor.X ? size.Width - _resizeAnchor.X : _resizeAnchor.X;
        double roomY = local.Y >= _resizeAnchor.Y ? size.Height - _resizeAnchor.Y : _resizeAnchor.Y;

        double width = Math.Min(Math.Abs(local.X - _resizeAnchor.X), roomX);
        double height;
        if (isText)
        {
            height = Math.Min(selected.Local.Height, roomY);
        }
        else
        {
            double ratio = _resizeAspect;
            double dy = Math.Abs(local.Y - _resizeAnchor.Y);
            double projected = (width * ratio + dy) / (ratio * ratio + 1);
            height = Math.Min(Math.Max(MinStampPt / Math.Min(1, ratio), projected), Math.Min(roomY, roomX / ratio));
            width = height * ratio;
            if (width <= 0 || height <= 0) return;
        }

        if (isText)
        {
            width = Math.Max(MinStampPt, width);
            height = Math.Max(MinStampPt, height);
        }

        double x = local.X >= _resizeAnchor.X ? _resizeAnchor.X : _resizeAnchor.X - width;
        double y = isText
            ? selected.Local.Y
            : local.Y >= _resizeAnchor.Y ? _resizeAnchor.Y : _resizeAnchor.Y - height;

        _selected = (selected.Page, selected.Index, new Rect(x, y, width, height), selected.Kind);
        Canvas.Invalidate();
    }

    private async void CommitStampResize()
    {
        _resizeCorner = -1;

        if (_selected is not { } selected || _document is not { } document)
        {
            return;
        }

        int page = selected.Page;
        int index = selected.Index;
        var box = selected.Local;
        var kind = selected.Kind;

        // A picture is re-created from its pixels; text is re-created from its
        // words, re-wrapped to the new width at the size it already had. Both
        // come back as the same pair — where it now lives, and how to put the
        // original back. Text passes no height: the wrap decides that.
        (int NewIndex, AnnotationSpec Before)? result;
        try
        {
            result = await _scheduler.RunAsync(PdfWorkPriority.Interactive, () => kind == StampKind.Text
                ? document.ResizeTextBox(page, index, box.X, box.Y, box.Width)
                : document.ResizeStamp(page, index, box.X, box.Y, box.Width, box.Height));
        }
        catch
        {
            return; // document swapped or closed mid-resize
        }
        if (_document != document || result is not { } resized)
        {
            // Nothing changed in the file, so put the on-screen box back rather
            // than leaving a selection that lies about the object's size.
            RefreshSelectedFromDocument(page, index, kind);
            return;
        }

        _selected = (page, resized.NewIndex, box, kind);

        if (kind == StampKind.Text)
        {
            // The height is whatever the words wrapped to, which the drag never
            // knew. Re-read rather than leave the selection frame sitting off
            // the block it belongs to.
            RefreshSelectedFromDocument(page, resized.NewIndex, kind);
        }

        InvalidatePage(page);
        DocumentEdited?.Invoke(this, EventArgs.Empty);

        // A resize is a remove-and-re-create, so undo is the same shape: drop
        // what is there now and rebuild the original from its spec. A picture's
        // pixels ride along in that spec, which is why SnapshotBytes is charged
        // for them here, unlike a move; text carries only its words.
        var before = resized.Before;
        int newIndex = resized.NewIndex;
        AnnotationEdited?.Invoke(this, new AnnotationEditEventArgs
        {
            Label = kind == StampKind.Text ? "resize text" : "resize image",
            PageIndex = page,
            SnapshotBytes = before.Stamp?.Bgra.Length ?? 0,
            UndoAction = d =>
            {
                d.RemoveAnnotation(page, newIndex);
                d.AddAnnotationFromSpec(before);
            },
            RedoAction = d =>
            {
                // Undo appended the original, so the thing to resize again is
                // the last annotation rather than the index it used to have.
                int last = d.GetAnnotations(page).Count - 1;
                if (kind == StampKind.Text)
                {
                    d.ResizeTextBox(page, last, box.X, box.Y, box.Width);
                }
                else
                {
                    d.ResizeStamp(page, last, box.X, box.Y, box.Width, box.Height);
                }
            },
        });
    }

    /// <summary>
    /// Re-reads the selected object's rect from the document, for when an edit
    /// changed it or did not go through and the preview has to be walked back.
    /// </summary>
    private async void RefreshSelectedFromDocument(int page, int index, StampKind kind)
    {
        if (_document is not { } document)
        {
            return;
        }
        IReadOnlyList<AnnotationInfo> annotations;
        try
        {
            annotations = await _scheduler.RunAsync(
                PdfWorkPriority.Interactive, () => document.GetAnnotations(page));
        }
        catch
        {
            return;
        }
        if (_document != document || annotations.ElementAtOrDefault(index) is not { } current)
        {
            ClearObjectSelection();
            return;
        }
        _selected = (page, index, new Rect(current.X, current.Y, current.Width, current.Height), kind);
        Canvas.Invalidate();
    }

    // ---- drag ----

    private void UpdateStampDrag(Point docPoint)
    {
        if (!_draggingStamp || _selected is not { } selected || _layout is null)
        {
            return;
        }

        var local = ToPageLocal(selected.Page, docPoint);
        // The object's rect is in the file's own axes, so the limits are the
        // page's unrotated size — the layout rect has them swapped on a
        // quarter turn, which would let a drag run off the short edge.
        var size = _pageSizes[selected.Page];
        double maxX = size.Width - selected.Local.Width;
        double maxY = size.Height - selected.Local.Height;

        // Keep it on the page: anything dragged past the edge would be clipped
        // by every reader that opens the file.
        double x = Math.Clamp(local.X - _stampDragOffset.X, 0, Math.Max(0, maxX));
        double y = Math.Clamp(local.Y - _stampDragOffset.Y, 0, Math.Max(0, maxY));

        _selected = (selected.Page, selected.Index,
            new Rect(x, y, selected.Local.Width, selected.Local.Height), selected.Kind);
        Canvas.Invalidate();
    }

    private async void CommitStampDrag()
    {
        _draggingStamp = false;

        if (_selected is not { } selected || _document is not { } document)
        {
            return;
        }

        int page = selected.Page;
        int index = selected.Index;
        double x = selected.Local.X, y = selected.Local.Y;

        (float L, float B, float R, float T)? previous;
        try
        {
            previous = await _scheduler.RunAsync(
                PdfWorkPriority.Interactive, () => document.MoveAnnotation(page, index, x, y));
        }
        catch
        {
            return;
        }
        if (_document != document || previous is not { } before)
        {
            return;
        }

        InvalidatePage(page);
        DocumentEdited?.Invoke(this, EventArgs.Empty);

        // Undo restores the rect the move captured; redo simply replays the
        // move. Neither retains a bitmap — unlike an erase, which has to keep
        // the pixels to rebuild a picture — so SnapshotBytes stays 0.
        AnnotationEdited?.Invoke(this, new AnnotationEditEventArgs
        {
            Label = "move",
            PageIndex = page,
            UndoAction = d => d.RestoreAnnotationRect(page, index, before),
            RedoAction = d => d.MoveAnnotation(page, index, x, y),
        });
    }

    /// <summary>Removes the selected object, reusing the eraser's capture-then-remove path.</summary>
    public void DeleteSelectedObject()
    {
        if (_highlight is { } hit) { ApplyHighlight(hit, null); return; }
        if (_selected is { } selected && _layout is not null)
        {
            // The eraser hit-tests from a document point, so the object's centre
            // has to come back out through the view rotation to reach one.
            var centre = ToDocumentPoint(selected.Page,
                selected.Local.X + selected.Local.Width / 2,
                selected.Local.Y + selected.Local.Height / 2);
            ClearObjectSelection();
            _ = EraseAnnotationAt(centre);
        }
    }

    // ---- painting ----

    /// <summary>
    /// Frames the selected object. Drawn after the page so it is never inverted
    /// by night mode along with the tiles.
    /// </summary>
    private void DrawStampSelection(CanvasDrawingSession session)
    {
        if (_selected is not { } selected || _layout is null || !_layout.ContainsPage(selected.Page))
        {
            return;
        }

        var pageRect = _layout.GetPageRect(selected.Page);
        var box = HighlightRect(selected.Page, pageRect, new TextRect(
            selected.Local.X, selected.Local.Y, selected.Local.Width, selected.Local.Height));

        if (_picturePreview is { } preview && (_pictureOriginal != null || _draggingStamp || IsResizingStamp))
            session.DrawImage(preview, box, preview.Bounds, 0.9f);
        else if (selected.Kind == StampKind.Text)
            session.FillRectangle(box, RuneColors.SelectedStampWash(_nightMode));
        session.DrawRectangle(box, RuneColors.SelectedStampBorder(_nightMode), 1.5f,
            new CanvasStrokeStyle { DashStyle = CanvasDashStyle.Dash });

        // Corner handles, in DIPs rather than page points so they stay the same
        // size on screen at any zoom. Drawn from the box's own corners, which
        // have already been through the view rotation, so they land on the
        // visible corners rather than the file's.
        var border = RuneColors.SelectedStampBorder(_nightMode);
        var fill = RuneColors.SelectedStampHandle(_nightMode);
        float half = (float)(HandleSizeDip / 2);
        foreach (var corner in new[]
        {
            new Point(box.Left, box.Top),
            new Point(box.Right, box.Top),
            new Point(box.Right, box.Bottom),
            new Point(box.Left, box.Bottom),
        })
        {
            var handle = new Rect(corner.X - half, corner.Y - half, HandleSizeDip, HandleSizeDip);
            session.FillRectangle(handle, fill);
            session.DrawRectangle(handle, border, 1f);
        }
    }
}
