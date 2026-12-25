using Rune.PdfiumInterop;

namespace Rune.Engine;

public sealed record HighlightHit(int Page, int Index, AnnotationSpec Spec, TextRect[] Lines, bool Editable);

public sealed partial class PdfDocument
{
    // PDFium generates a normal appearance on first render. Its color API then
    // refuses reads and writes. Keep the source RGBA for highlights we can regenerate.
    private const string HighlightColorKey = "RuneHighlightRGBA";

    private static void RememberHighlightColor(IntPtr annot, (byte R, byte G, byte B, byte A) color)
        => PdfiumNative.SetAnnotString(annot, HighlightColorKey, $"{color.R:X2}{color.G:X2}{color.B:X2}{color.A:X2}");

    private static (byte R, byte G, byte B, byte A)? SavedHighlightColor(IntPtr annot)
    {
        string hex = PdfiumNative.GetAnnotString(annot, HighlightColorKey);
        return hex.Length == 8 && uint.TryParse(hex, System.Globalization.NumberStyles.HexNumber,
            System.Globalization.CultureInfo.InvariantCulture, out uint rgba)
            ? ((byte)(rgba >> 24), (byte)(rgba >> 16), (byte)(rgba >> 8), (byte)rgba) : null;
    }

    // Match individual marked lines, never the white space inside a multiline bounding box.
    public HighlightHit? FindHighlight(int pageIndex, double x, double y)
    {
        lock (PdfiumLibrary.Lock)
        {
            var candidates = GetAnnotations(pageIndex).Where(a => a.Subtype == PdfiumNative.AnnotHighlight &&
                x >= a.X - 1 && x <= a.X + a.Width + 1 && y >= a.Y - 1 && y <= a.Y + a.Height + 1);
            foreach (var a in candidates.Reverse())
            {
                if (CaptureAnnotation(pageIndex, a.Index) is not { } spec) continue;
                var page = AcquirePageLocked(pageIndex);
                if (page == IntPtr.Zero) return null;
                try
                {
                    var (w, h) = _pageSizes[pageIndex];
                    int sx = Math.Max(1, (int)Math.Round(w)), sy = Math.Max(1, (int)Math.Round(h));
                    var lines = spec.Quads.Select(q =>
                    {
                        var (l, t) = PdfiumNative.PageToDevice(page, sx, sy, 0, q.L, q.T);
                        var (r, b) = PdfiumNative.PageToDevice(page, sx, sy, 0, q.R, q.B);
                        return new TextRect(Math.Min(l, r), Math.Min(t, b), Math.Abs(r - l), Math.Abs(b - t));
                    }).ToArray();
                    if (!lines.Any(line => x >= line.X && x <= line.X + line.Width &&
                        y >= line.Y && y <= line.Y + line.Height)) continue;
                    var annot = PdfiumNative.GetAnnot(page, a.Index);
                    if (annot == IntPtr.Zero) continue;
                    try
                    {
                        bool editable = SavedHighlightColor(annot) != null ||
                            PdfiumNative.GetAnnotColor(annot, out _, out _, out _, out _);
                        return new(pageIndex, a.Index, spec, lines, editable);
                    }
                    finally { PdfiumNative.CloseAnnot(annot); }
                }
                finally { ReleasePageLocked(pageIndex); }
            }
            return null;
        }
    }

    // Undoing a delete can append the original at a different index. Verify identity
    // before editing so a stale selection cannot change a different annotation.
    public bool EditHighlight(HighlightHit hit, (byte R, byte G, byte B, byte A)? color)
    {
        if (!hit.Editable) return false;
        lock (PdfiumLibrary.Lock)
        {
            var index = GetAnnotations(hit.Page).Where(a => a.Subtype == PdfiumNative.AnnotHighlight)
                .OrderByDescending(a => a.Index == hit.Index)
                .FirstOrDefault(a => CaptureAnnotation(hit.Page, a.Index) is { } current &&
                    current.Quads.SequenceEqual(hit.Spec.Quads) && current.Contents == hit.Spec.Contents &&
                    current.Color == hit.Spec.Color)?.Index;
            if (index is null) return false;
            if (color is not { } value) return RemoveAnnotation(hit.Page, index.Value);
            var page = AcquirePageLocked(hit.Page);
            if (page == IntPtr.Zero) return false;
            try
            {
                var annot = PdfiumNative.GetAnnot(page, index.Value);
                if (annot == IntPtr.Zero) return false;
                try
                {
                    if (SavedHighlightColor(annot) != null && !PdfiumNative.ClearNormalAppearance(annot)) return false;
                    if (!PdfiumNative.SetAnnotColor(annot, value.R, value.G, value.B, value.A)) return false;
                    RememberHighlightColor(annot, value);
                    IsDirty = true;
                    return true;
                }
                finally { PdfiumNative.CloseAnnot(annot); }
            }
            finally { ReleasePageLocked(hit.Page); }
        }
    }
}
