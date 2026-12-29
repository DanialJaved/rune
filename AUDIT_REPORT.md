# Rune PDF Reader release audit

26 December 2026 · Windows x64 · .NET 10.0.401 · Release, unpackaged

**No ship.** Ordinary tab clicks no longer create windows in the tested build. Closed documents still accumulate. The clean build retained all 100 closed views through forced garbage collection.

Scope covers the WinUI release branch from 87330dc plus local changes present at handoff. The popup was in those local multi-window changes. Commit 2c57e0b includes the necessary window ownership, transfer and event-wiring changes from that work. Unrelated local edits remain unstaged. The separate Rust checkout was untouched. See [audit notes](AUDIT_NOTES.md) for architecture, commands and reproduction modes.

## 1. Critical (blocks release)

**C1 · Closed document views remain alive. Open.** Run lifetime.bench, leaving hello.pdf open. Create and close 40 unselected tabs, then load and close a 1,000-page book 100 times. Only one tab remains. In an isolated build from the commits, private memory rose from 182 to 589 MiB and handles from 973 to 1,821. After two explicit collections and awaiting finalizers, 100/100 weak references to closed DocumentViews remained alive, with 578 MiB and 1,812 handles. Between cycles 60 and 100 alone the process gained 123 MiB and 313 handles.

The lazy worker and thumbnail fixes below reduced resource use. A diagnostic heap snapshot showed many WinRT references but no unique managed root for sampled closed views. Clearing tab tags and detaching control content in an experiment still retained 100 views. Unhooking additional pointer events also retained 100. Those experiments were excluded. The remaining owner is unresolved. Handle counts are process-wide and do not establish that PDF files stayed locked. Track native XAML references and handle types during lifetime.bench. Require a plateau and collection of old views before release.

## 2. High

**H1 · Empty windows appear during tab selection. Verified correction.** Open hello.pdf and book-1000.pdf. Click alternately on the two labels without moving the pointer. Four clicks created four extra windows. Keyboard-style index changes alone did not reproduce it.

The original TabView enabled native tear-out. Its window request constructed a complete MainWindow with a new XAML tree and registered it before an actual tab transfer. WinUI activated that candidate even during a stationary press. The apparent disappearance was a focus change. The candidates had no Closed event until explicitly cleaned up by the test. This matches the upstream [WinUI click-flicker report](https://github.com/microsoft/microsoft-ui-xaml/issues/10883).

| Elapsed ms in baseline probe | Observed event |
| ---: | --- |
| 1764 | Begin stationary click on tab 1 |
| 1829 | Selection changed to 1 |
| 1870 | Candidate window registered |
| 1882 | Tear-out window request observer ran after Rune's handler |
| 1885, 1888, 1889 | Source deactivated, candidate activated, candidate visible |
| 1900, 1905 | Candidate deactivated, source reactivated |
| 1908, 1910, 1967, 1971 | Focus bounced to the candidate and back again |
| 5268 | After four clicks and 20 rapid selection changes, five registered windows, zero stale search hits |

There was no tab transfer on those clicks. Activation updates the main-window reference. Form blur ends editing. The search debounce, render timer, hold gesture, toolbar flyouts, context menus, tooltips and serialized ContentDialogs have separate paths. No IPC is involved. The observed window constructor and activation sequence accounts for the popup without a dialog or timer.

**Behavior change.** Standard drag and drop now creates a window on an outside drop. The native live tear-out preview is gone. Five ordinary clicks kept one window. A real drag started at 8964 ms, created a window at 9626 ms during drop processing, and left two windows and one tab in the source. Twelve further switches with both windows open and a programmatic transfer back closed the empty source. Physical drag back into another strip and Escape during a drag remain unverified.

**H2 · Each never-shown tab leaked a worker. Verified correction.** Restore background tabs and close them before showing them. A render thread started in the constructor, while its only shutdown path depended on Unloaded. A never-loaded viewer never raised that event. Forty tabs added 40 threads. On-demand startup reduced the increase to zero.

## 3. Medium

* **M1 · Misleading load errors.** Open corrupt.pdf, then a readable scan. The error stayed over the scan because failed loads used the window notice. The affected view now owns a filename-specific error. The live test saw the error only in failed tabs.
* **M2 · Empty document.** Open tests/corpus/empty.pdf. PDFium accepted a zero-page tree and Rune displayed a blank reader with page controls. Rune now rejects it with “This PDF contains no pages.” The app showed the message and the new test reopened the file exclusively after rejection.
* **M3 · Save cleared page selection.** Select page 1 of hello.pdf, add a note, undo, redo, save and extract. Rebuilding the thumbnail source lost the selection, and extraction returned false. Restoring the page ring and selection made extraction succeed. A separate two-page selection survived save. Independent parsing confirmed one and two output pages respectively.
* **M4 · Inaccessible item names.** Windows UI Automation exposed Rune.Controls.RecentCard and Rune.Controls.ThumbnailItem on focusable rows. The objects now supply readable string values. A fresh production run returned hello.pdf, linked.pdf and Page 1 through Page 3.
* **M5 · Dialog scope needs review.** Open a modal in one window and request a dialog or shortcut in another. DialogHost.IsOpen is process-wide and the accelerator handlers consult it. This is a source-level risk. The safe cancel path protects dirty documents. Simultaneous modal behavior was not verified.

## 4. Low

* Formatting verification reported the same 54 WHITESPACE diagnostics before and after across six files. No broad formatting rewrite was applied to the supplied working tree.
* README advertises 4 GB files. FileAccessAdapter rejects lengths greater than 4,294,967,295 bytes. Clarify the exact bound before advertising 4 GiB support. No multi-gigabyte file was tested.
* DialogHost still describes a single-window app. Review that documentation when deciding M5.

## 5. Performance results

Single-machine observations on the supplied working tree, with separate app launches and isolated state. Times fluctuate with startup and filesystem caches. The first launch was much slower than subsequent launches. No startup or search speedup is attributed to the patches.

| Measure | Before | After |
| --- | ---: | ---: |
| Process start to first book draw, sidebar off | 4781 ms | 743 ms |
| hello.pdf to first sharp tile | 215 ms | 188 ms |
| 1,000-page first tile, four copies in order | 78 / 51 / 67 / 49 ms | 35 / 35 / 35 / 31 ms |
| First book, 20 jumps, median / p95 | 15 / 31 ms | 14 / 24 ms |
| Return to loaded book, page 941 | 30 ms | 24 ms |
| Reopen closed book at page 941 | 112 ms | 73 ms |
| 100 two-line scroll steps, elapsed / draw callbacks | 1660 ms / 49 | 1660 ms / 51 |
| Zoom-in to observed sharp tile | 7 ms | 7 ms |
| Search “Page 555”, 1,000 pages, 21 hits | 516 ms | 483 ms |
| Extra windows after four ordinary clicks | 4 | 0 |
| Extra threads after closing 40 lazy tabs | 40 | 0 |
| Private memory after 100 loaded-tab closes | 763 MiB | 573 MiB |
| Handles after 100 loaded-tab closes | 1932 | 1799 |

The search measurement uses the viewer queue and excludes 200 ms of typing debounce. Sharp tile checks poll the cache and do not measure display presentation. Draw callbacks are not FPS. Each book jump advanced 47 pages with an 85 ms pause. The 100-cycle run stresses churn over about a minute, not a multi-hour soak.

Intermediate runs ended at 756 MiB after lazy scheduling, 753 MiB after canvas teardown alone on top of it, and 584 MiB after also clearing thumbnail collections. The full teardown, including timer unsubscription, ended at 573 MiB. Most of the observed reduction came with thumbnail cleanup. Small differences between runs are inconclusive. The [Win2D lifetime guidance](https://learn.microsoft.com/en-us/windows/apps/develop/win2d/avoiding-memory-leaks) informed the permanent close path. Temporary tab unload still allows reattachment.

## 6. Fixed (with commit references)

| Commit | Verified change |
| --- | --- |
| 2c57e0b | H1, create a window on completed outside drop and transfer live views |
| 097ee09 | H2, start workers only when work arrives |
| 46d7d8e | M1, isolate PDF load errors |
| 6815f4a | M2, reject empty page trees and clean up failed opens |
| 78f1b64 | M3, preserve thumbnail selection after saving |
| 996a4ec | C1 partial mitigation, release thumbnails and detach canvas and timer on close |
| fd6aa3f | M4, expose meaningful accessible names |
| eeca691 | Add repeatable real-app checks and retained-view counts |

No PDF format, settings schema or product dependency changed. User-visible differences are the drag timing, file-specific errors, empty-file rejection, selection after save and accessible names. Microsoft dotnet-dump was installed only in ignored audit artifacts for local diagnosis. The sample process dump was deleted.

## 7. Not fixed, and why

C1 remains reproducible. The exact native owner is unknown. M5 needs a two-window modal test. A global change to dialog serialization could affect save prompts. The following evidence distinguishes exercised paths from outstanding release checks.

| Area | Evidence and limits |
| --- | --- |
| Builds and tests | Clean Release x64 and ARM64 builds passed with zero warnings/errors. Clean tests 512/512. Supplied tree 513/513 after changes versus 512/512 before. One pre-existing stamp test is local. Both builds passed all seven reader.bench checks. ARM64 was compiled only. |
| File opening | Actual CLI hello.pdf with --page 2 --zoom 1.25 persisted index 1 and zoom 1.25. Relaunch restored it. Invoked a recent card, opened linked.pdf through Menu and the Windows picker, and dropped slides.pdf from a Windows file-list source. The manifest declares .pdf. Installed Store activation and default-handler takeover were not tested. |
| Reading | Exercised jumps, scroll, facing paged layout, single continuous layout, fit page/width, rotation, zoom, bookmark, sidebar, thumbnails and search. Verified a selected word read Hello. Text extraction, links, outline, forms, highlights, undo, save recovery and flattening have automated coverage. Clipboard round trip, all toolbar variants, touch, stylus, presentation and every shortcut were not exercised end to end. |
| Edge files | Protected file produced a password notice. Truncated and corrupt files gave errors. A bad startxref recovered two pages. A raster-only page, forms, embedded Hebrew and Chinese fonts rendered. Glyphs appeared in the viewer and thumbnails. RTL reading order, CJK copy fidelity, password entry and complex form interactions remain unverified. |
| Output and safety | Verified note save, undo/redo and extraction on disposable files. Opened Windows print preview and canceled without printing. No spooler output, real printer, signed publication, external share or full unsaved-close prompt matrix. Close paths check pending text and dirty state, with cancel on dialog failure. |
| UI and accessibility | Inspected Home, light/dark, night, error and reduced window layouts at 150% scaling. Checked UI Automation names and focusable controls. XAML captures omit the native backdrop. Full contrast measurement, hover/focus traversal, Narrator and mixed-monitor DPI remain open. |
| Security | NuGet transitive advisory scan reported no vulnerable packages. PDFium runs in-process, with no HTML injection path, browser preload or renderer sandbox. Web destinations pass HTTP(S) filtering and confirmation. App-level exception handlers log unobserved tasks and mark UI exceptions handled. Native PDFium advisory coverage and recovery after arbitrary faults are not established by these checks. |

## 8. Questions for me

1. Should dragging outside show a live window while dragging, or is detaching on release acceptable?
2. Should password-protected documents remain read-only errors or offer a password-entry workflow?
3. Should simultaneous windows allow independent dialogs? Should reopening an already-open PDF activate its other window?
4. Which installed Store package and ARM64 device should be used for final association and hardware checks?

## 9. Ship or no-ship recommendation with reasoning

**No ship.** The popup and dormant worker defects are corrected, but memory and handle growth persists on a clean build. Require the lifetime test to demonstrate collection and stable resource usage, then repeat cross-window drag cancellation, unsaved close, packaged association and output checks on the actual candidate. A green test suite alone did not expose the original popup or retained views.
