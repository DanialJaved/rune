# Rune reader performance decision

## Decision at 00e0391

Continue the C# and WinUI application on the development branch. Keep
development at 0.8.0. The next Store release is 1.0, subject to the
[readiness checklist](road-to-1.0.md). No intermediate releases, uploads or tags.

The original five-tab benchmark dropped from 1,225–1,232 MiB private to
414 MiB after bounding tile retention and recycling thumbnails. Cumulative
CPU rose from 8.06–8.09 to 10.11 seconds. The later secondary-screen run
reached 440 MiB private and 536 MiB working set. Reopening at page 941 took
116 ms. At 100% on page 1 of the 1,000-page book, Rune measured 164.6 MiB
private and 263.5 MiB working set. PDF-XChange Editor 11.1.2 measured
133.9 and 169.4 MiB respectively. These historical figures did not establish
which reader displayed a requested page faster.

## Would Rust help?

The separate Rust prototype uses native Windows APIs and the same PDFium
engine. A lighter window and control layer could reduce startup work,
managed heap use and runtime loading. PDF decoding, native allocations,
raster surfaces, graphics drivers and cache policy would still matter.
The language alone does not determine the size or lifetime of those images.
Replacing WinUI also means revalidating keyboard and screen reader access,
input methods, DPI transitions, editing, rendering, packaging and updates.
There is no measured Rust advantage yet. Keep that prototype unchanged.
Reconsider only with matched builds, workloads, hardware and feature coverage
and a repeatable advantage large enough to justify migration.

## Targets and test rules

| Metric | Target |
|---|---:|
| One book, private memory | <100 MiB |
| One book, working set | <150 MiB |
| Five tabs, private memory | <300 MiB |
| Launch to visible document | <1 second |
| Head-to-head | Lower memory and faster navigation than PDF-XChange |

- Use the secondary display only. Check bounds before showing a test window.
  Keep the same monitor, zoom, window dimensions and sidebar state across
  readers. Record differences in usable document area. Never close personal tabs.
- Compare x64 Release builds with the same PDFium, disposable state and corpus
  book-1000.pdf. For the live comparison use 100% zoom with sidebars hidden,
  page 1 and page 1,000. Repeat the same navigation in both directions. Use
  the same input and observation method. Report medians and sample counts.
  Distinguish page number updates, tile availability, visible content and
  full composition. Do not equate any of these with cold launch.
- Measure foreground private bytes and working set in MiB for each isolated
  process. Check helper processes. Record CPU deltas for the same workload.
  Avoid builds during timing. Report cold and warm runs separately. Do not
  trim working sets, force garbage collection or lower rendering quality.
- Repeat the five-tab protocol in the readiness document on the secondary
  screen using the same 1200 × 800 window, sidebar enabled and default fit.
  Check return, close and reopen. Track rendering work and retained caches.
  Keep internal polling measurements separate from cross-reader UI timings.
- Retain changes only after checking memory, responsiveness and correctness.
  Validate x64 and ARM64 Release builds and regression tests before syncing.

## Follow-up experiments

The first pass published the thumbnail collection in one operation, reused
detached same-size thumbnail buffers and reduced the preview cache to 24.
Five-tab private memory was 390 and 399 MiB. The next pass deferred creating
the palette and presentation controls, hid the thumbnail strip when closed
and adjusted the full-resolution tile budget to the requested area plus two
1024 × 1024 tiles, with 16 and 256 MiB bounds. It reached 366 and 372 MiB.
The third pass reused matching full-resolution surfaces at eviction and
applied the saved zoom before rendering. Median private use was 372 MiB.
The single-book counter still recorded 12 render completions. No reduction
in duplicate work on launch was demonstrated by the zoom change.

Manual testing exposed a null reference when creating the deferred palette
through XAML name lookup. The final implementation creates both overlays
explicitly and attaches each to a grid on first use. Closing the palette
also drops command closures that could otherwise keep the last viewer alive.

For the single-book internal run use the same test directory protocol as
the five-tab run plus an empty `single.bench` file. The `single` row records
time from process creation to the first observed non-preview tile drawn
by Win2D, polled at 5 ms, in the latency column. It includes startup work
and excludes the one-second settling interval before memory sampling.
It is a proxy for first display, not a physical scan-out timestamp. The
five-tab rows record first available tile, polled at 10 ms. The median
for 20 jumps is the lower middle sample and p95 is the 19th sample.
The counters sum render callbacks, previews and drawn regions over open
viewers only. Counts reset as tabs close. The GC figures describe managed
memory only and are not additive with process counters.

## Results on DISPLAY2

The table uses per-metric medians of three independent x64 Release sessions
for each build. Both runs used the same sample files and automatic jumps.
The baseline was 00e0391 with diagnostic counters. The updated build includes
explicit overlay creation. A later sidebar positioning fix runs only when
opening an already populated strip, outside this workload.

| Metric | Baseline | Updated |
|---|---:|---:|
| Empty private / working set, MiB | 110 / 202 | 97 / 181 |
| First small document tile, ms | 163 | 219 |
| Five tabs private / working set, MiB | 435 / 532 | 365 / 456 |
| Five tabs CPU through last p95 sample, seconds | 10.80 | 9.59 |
| Last book median / p95 tile wait, ms | 15 / 19 | 16 / 30 |
| Retained tiles / managed heap, MiB | 31 / 30 | 14 / 19 |
| Renders / previews included in renders | 515 / 170 | 515 / 170 |
| Return to prior tab, ms | 26 | 48 |
| One second after closing books, private / working MiB | 430 / 526 | 357 / 447 |
| Reopen at page 941, ms | 82 | 87 |

Five-tab private memory fell by 16% and cumulative CPU by 11%. Tail latency,
first small-document tile and return latency worsened. The new build traded
some cached work for lower memory. All three reopen trials restored page 941.
Private memory stayed high after closing tabs despite only 3 MiB in tiles.
The process counters do not identify which native allocations remained live.
The 19 MiB managed heap alone cannot explain the five-tab footprint.

Separate single-book launches used a 1200 × 800 window with the sidebar
closed. Median private memory was 159 MiB and the working set was 249 MiB.
First draw took 5,818, 1,135 and 968 ms in order. The first run was much
slower. No diagnostic trace established the cause. The median misses one second.

### Live reader comparison

The Windows app test used separate foreground sessions on the same display,
1600 × 1152 windows, 100% in each app, closed sidebars and book-1000.pdf.
The two applications scale PDF points differently and have different toolbar
heights. PDF-XChange was already running. A comparable cold-start measurement
was unavailable. These are individual samples, not peak memory or guarantees.

| Private / working MiB | Rune | PDF-XChange Editor |
|---|---:|---:|
| Page 1 before scrolling | 161.1 / 252.6 | 119.9 / 100.5 |
| Page 1 after six wheel inputs | 165.1 / 257.5 | 124.2 / 142.3 |
| Page 1,000 confirmed onscreen | 169.1 / 261.8 | 130.9 / 145.1 |

Three pairs of +600 and −600 wheel inputs at the same point produced
input-to-screenshot times of 176, 155, 217, 162, 147 and 153 ms for Rune
and 474, 498, 467, 479, 463 and 473 ms for PDF-XChange. Median observations
were 158.5 and 473.5 ms. Process CPU increased 2.67 and 3.14 seconds over
these manually paced sequences including idle intervals. Capture and input
overhead are included. Rune was often still moving in the screenshot and
scrolled further per input. This cannot establish a rendering speed win.

### Decision

All four absolute performance targets remain open. PDF-XChange used less
memory. Keep the 1.0 hold. Before further cache reductions, trace native
graphics resources and WinUI allocations over repeated tab cycles, isolate
time spent loading runtime and UI components, and measure equal-distance
movement with a frame trace. Include scanned pages and mixed page sizes.

The regression checks passed on the secondary display. Ctrl+K opened the
palette and Esc dismissed it. Ctrl+L presented page 1,000, Page Up displayed
999 and Esc returned to the reader on 999. Opening a previously collapsed
sidebar had shown page 1 there. After waiting for layout before scrolling,
the sidebar button and F9 both revealed the selected page 999 thumbnail.
Retest these cases on ARM64 hardware and include long idle presentations.
