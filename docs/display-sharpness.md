# Display sharpness

## What the comparison shows

Two captures of the same text showed softer strokes in Rune. The page was
about 2,368 pixels wide in Rune and 2,514 pixels in PDF-XChange. The zoom
labels use different conventions and fit width reserves different margins.
Compare actual page widths and settled text, with the same display scaling.
The reference also showed colored edges on black text, consistent with
subpixel rendering. Rune uses grayscale antialiasing. Keep that portable
across display orientations, night mode and different panel arrangements.

## Rendering rule

PDFium already produces antialiased pixels at the requested display scale.
Centering a page can place its origin between physical pixels. Filtering a
finished tile there blends neighboring samples again. Round the page origin
once in physical pixels and position every tile by its integer offset. Use
the same bounds for tile selection, drawing and repainting. Keep interpolation
for scaled previews. Use one-to-one sampling for final tiles, including night
mode and presentation. Discard presentation work from superseded sizes.
Keep the original zoom, logical layout and PDF coordinates. No additional
high-resolution bitmap, sharpening filter or changes to document data.

## Local measurements

On the secondary monitor, compare the pre-change and corrected x64 Release
viewers at 1.275 DIPs per point, 1053 × 761 captured window, sidebar closed.
For each settled screenshot, take horizontal differences in the green
channel inside the same rectangle (x 175–874, y 163–719). Sum the squared
differences and divide by the sum of absolute differences. Larger values
indicate steeper transitions. Compare rows only within each document.
This is a diagnostic for smoothing, not a standardized quality score.

| Sample | Before | Corrected |
|---|---:|---:|
| 69-page paper, page 2 | 59.3 | 104.7 |
| 1,048-page textbook, page 1,038 | 76.5 | 101.6 |
| 36-page slides, page 2 | 42.8 | 64.2 |
| Two-page form, page 1 | 92.2 | 100.8 |

These are local samples, not distributable fixtures. On the repository's
synthetic 1,000-page book, page 1, the same metric over x 208–824 and
y 175–634 rose from 87.4 to 120.3. Summed darkness changed by less than
0.4%. Window captures are compressed and can include small alignment
differences. The comparison measures Rune against itself.

The paper returned to the same score after toggling night mode and after
rotating right and back. Fit width was checked at 177% and 270%. Presentation
advanced from slide 2 to 3 and returned to page 3. Geometry tests cover five
display scale factors. Live validation was limited to the secondary screen.

## Regression checklist

- Compare the same synthetic book, zoom, window, page position and display
  before and after the change. Inspect after the preview has been replaced.
- Check thin strokes and lines across 1,024-pixel tile boundaries, fractional
  zoom, page centering, rotated pages, night mode and presentation resizing.
- Verify 100%, 125%, 150%, 175% and 200% Windows scale, including a display
  change. Inspect selection, links, pen and text alignment near page edges.
- Preserve this rule when adding single and facing pages, optional continuous
  scrolling and a separate cover. Align each page in a spread independently.
