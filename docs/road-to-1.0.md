# Rune 1.0 readiness

The next Microsoft Store release is **1.0**. Keep development at 0.8.0 until
the release candidate is approved. No intermediate Store releases, tags,
automatic publishing or uploads. Sync development on a review branch only.

The [performance decision and comparison protocol](reader-performance.md)
tracks the next optimization pass and the conditions for reconsidering Rust.
Verify [display sharpness](display-sharpness.md) across the available reading
layouts before returning to memory tuning.

1. Establish an x64 Release baseline with an isolated session, synthetic
   documents, repeated page jumps, multiple tabs, close and reopen. Compare
   private bytes, working set, CPU, first tile and navigation delay on the same PC.
2. Reduce retained images and redundant work. Keep full resolution for visible
   pages and verify that revisiting a tab never leaves a blank page.
3. Bound document-driven work and preview allocations. Verify link confirmation,
   local privacy and dependency advisories. Use benign fixtures and unit tests.
4. Make page navigation and reading actions easier to discover, following
   Preview and GNOME Papers while preserving Windows keys and the slim header.
5. Repeat the baseline, review regressions and run engine tests plus x64 and
   ARM64 Release builds. Record measured limits and remaining checks here.

## What changed

The viewer now sizes the tile cache for the visible area and prefetch band,
releases hidden tabs' tile surfaces, reconnects the renderer on return and
reuses detached thumbnail images. The 16 MiB minimum rises with the
viewport up to 256 MiB. This controls one cache, not total process memory.
The benchmark exposed two failures. A late tile could request an invalid
Win2D repaint, and sidebar layout could undo a restored reading position.
Both have fixes and repeatable checks in the reading benchmark.

The [Preview guide](https://support.apple.com/en-mide/guide/preview/prvw11470/mac)
informed the Go to page menu and thumbnail actions. The
[Papers navigation guide](https://help.gnome.org/papers/movingaround.html)
informed the Ctrl+Home/End, Ctrl+Page and Shift+Page shortcuts. Keep the
slim header. Use the existing zoom menu and command palette for more options.
F11 is full screen. Ctrl+L presents when reading and aligns left when typing.
F5 does not start a presentation. Presentation requests display and system
power automatically. Normal reading has a separate opt-in setting.

## Release measurements

These are local x64 Release observations on one Windows PC. Build the unpackaged
app with `-p:RuneBenchmark=true -p:WindowsPackageType=None` for the diagnostic
run only. Point `RUNE_STATE_DIR` at a new directory containing `run.bench`,
the corpus hello.pdf and copies of book-1000.pdf named book1.pdf through
book4.pdf. Set `RUNE_BENCH_SECONDARY=1` and supply `RUNE_BENCH_X` and
`RUNE_BENCH_Y` inside the secondary monitor to require placement there.
The test writes metrics.csv in that directory and closes its own window.
Check for failure.txt and require a final reopen-page-941 row.

The original comparison used a 1200 × 800 window, default sidebar, five
tabs and 20 jumps of 47 pages per book. Baseline includes the repaint fix
because the original crashed on tab two. Numbers are taken at the last
jump, before switching back. They are samples, not peak values.

| Metric | Baseline, two runs | First optimized run |
|---|---:|---:|
| Private memory, MiB | 1,225–1,232 | 414 |
| Working set, MiB | 1,313–1,321 | 507 |
| Retained tiles, MiB | 631 | 31 |
| Retained thumbnails | 453–467 | 27 |
| Cumulative CPU, seconds | 8.06–8.09 | 10.11 |
| Last book median / p95 first tile, ms | 14–15 / 25–28 | 15 / 21 |
| First tile, small document, ms | 175–187 | 243 |
| Return to prior tab, ms | 0 (cached) | 27 |
| Private / working MiB one second after closing books | 701–709 / 791–798 | 408 / 498 |

Memory fell by about two thirds. This run used more CPU and the first small
document took longer. First tile is polled every 10 ms and excludes full-page
completion and display composition. These synthetic text pages do not model
scan-heavy lectures. A separate secondary-display check after the restore fix
used 440 MiB private and 536 MiB working set. Returning took 75 ms and
reopening restored page 941 in 116 ms. Different display conditions preclude
pooling these timings. Compare sustained scrolling, CPU, first paint and
post-close retention again with mixed content before release.

### Installed reader comparison

Foreground process samples, same 1,000-page book at 100%, 1600 × 1152
windows on the same display, sidebars closed. PDF-XChange PRO 11.1.2.0
was installed. These figures are for its Editor process. Actual page areas
differ because of the ribbon. Working set includes shared resident memory.

| Private / working set, MiB | Rune | PDF-XChange Editor |
|---|---:|---:|
| Page 1 | 164.6 / 263.5 | 133.9 / 169.4 |
| Page 1,000 | 169.3 / 268.8 | 136.5 / 172.3 |

Rune used more memory on this single-document test. Neither cold launch
nor comparative scroll speed was measured. Do not compare this table with
the five-tab benchmark. The Editor ribbon exposes more tools, including
dedicated review and accessibility groups. Its [feature list](https://www.pdf-xchange.com/product/pdf-xchange-editor)
marks FreeSign as free and optimization enhancements as licensed. Evaluate
fit-to-visible-content and accessibility improvements before adding toolbar buttons.

## Reading controls verification

Page layout now exposes single and two-page reading with continuous scrolling
on or off. Search has Document and Commands tabs. Highlights created by this
build keep their source color so Rune can regenerate the visible mark after
PDFium renders it. Older and imported highlights whose appearance cannot be
recreated stay protected from recoloring. Test representative third-party
annotations before widening that support.

The local Release suite passed 489 tests. Both x64 and ARM64 built. A Windows
x64 check found 21 matches for “Page 500” after switching from Commands to
Document and confirmed forward and backward spread navigation. A two-line
highlight was recolored, undone, redone and saved in a disposable copy.
PDF-XChange Editor displayed both lines in green. The Ko-fi reminder and
persisted opt-out were checked with an isolated profile.

One diagnostic run on the synthetic five-tab corpus used 331 MiB private
and 424 MiB working set at the last book’s p95 sample. Its median and p95
first-tile times were 14 and 27 ms. Returning to the earlier tab took 23 ms.
Reopening restored page 941 in 93 ms. These are single-run observations.
Separate read-only engine checks sampled the first, middle and last pages of
the local textbook, article, slide deck and form for layout, rotation, rendering
and text search. Physical ARM64, touch, pen and multi-display checks remain open.

## Before release

- Confirm touch, pen, ARM64 devices, portrait displays, presentation idle
  behavior, clean install and long sessions. Verify editing round trips and
  compatibility with another reader. Review outstanding issues and PRs.
- Validate continuous and paged reading, single and facing pages, and
  optional separate cover on the remaining device and scale combinations.
  Exercise rotated pages, mixed paper sizes, selection, ink coordinates,
  bookmark remapping, form focus, text annotation round trips and print output.
  Text annotations do not replace existing typeset PDF paragraphs.
- Repeat dependency checks including transitive packages and review native
  PDFium separately. Check link confirmation, cancellation, thumbnail removal,
  disabled previews, damaged and password-protected documents, and large scans.
- Refresh screenshots and check the dependency disclosure, privacy URL and
  full-trust justification in Partner Center. Only after approval, align project
  and manifest versions to 1.0.0 and 1.0.0.0. Rebuild both architectures and run
  `tools/check-package.ps1` on the actual upload. Keep benchmark code out.
- Require a separate release decision before any tag, upload or publication.
