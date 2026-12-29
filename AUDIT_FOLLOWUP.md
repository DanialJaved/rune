# Rune PDF Reader release follow-up

## 1. Tab drag and window transfer

The starting tree differed from 2c57e0b. HEAD was 4b8aa04, with 097ee09, 46d7d8e, 6815f4a, 78f1b64, 996a4ec, fd6aa3f, eeca691 and 4b8aa04 on top. The drag logic was unchanged. Local changes were also present. The exact starting tracked diff against 2c57e0b and status are in local artifacts/follow/start.patch and start.txt. Under src/Rune.App the modified files were App.xaml.cs, Controls/{DocumentView.xaml, DocumentView.xaml.cs, PdfViewer.ObjectSelection.cs, PdfViewer.StampPlacement.cs, PdfViewer.xaml, PdfViewer.xaml.cs}, MainWindow.Tools.cs, MainWindow.xaml, MainWindow.xaml.cs and Services/SignatureStore.cs. Other edits were src/Rune.PdfiumInterop/{NativeMethods.cs, PdfiumNative.cs} and tests/Rune.Tests/StampTests.cs. Untracked files were Assets/{ClosedHand.cur, OpenHand.cur}, Controls/HandCursors.cs and EditingCheck.cs in the app, plus two PDFs in test_files. Tests included these local edits. Commits exclude them.

### What happened

Release x64, local .NET 10 SDK, single build worker, RuneBenchmark off. Windows mouse input was injected at screen coordinates through the OS, with actual press, movement and release. UI Automation read back the windows and their tabs. No programmatic tab selection was used for this matrix. A physical mouse operated by a person remains unverified.

The reported absence of a window did not reproduce on the tested surfaces. We did reproduce a wrong document transfer. With hello, linked and slides open, select linked, then drag it out. The temporary observer recorded the following times in artifacts/follow/selected/events.

| Time | Observation |
|---|---|
| 00:12:55.378 | Press at 272.67, 24 on selected index 1, linked.pdf |
| 00:12:55.491 | TabDragStarting identified hello.pdf, index 0 |
| 00:12:56.270 | Drag completed with None |
| 00:12:56.320 | New window registered, WindowsById count 2 |
| 00:12:56.355 | Outside observer saw hello.pdf after the app handler ran |

TabView enables CanDragTabs, CanReorderTabs and AllowDropTabs. These are the tab equivalents of the item settings. Native tear-out is off. TabDragStarting packages the tab for a move. TabStripDragOver and TabStripDrop handle transfers from other windows. TabDroppedOutside constructs and registers a MainWindow, transfers the view with TakeTab and activates it. Closure of an emptied source is deferred.

The document lives in DocHost and the view in Tag, so all tabs shared null Content. The [WinUI TabView implementation](https://raw.githubusercontent.com/microsoft/microsoft-ui-xaml/main/controls/dev/TabView/TabView.cpp) can resolve a drag by matching Content. Giving each tab a distinct collapsed element in deb37b1 corrected the identity for selected and background tabs. No document is duplicated. Escape also yielded None at 00:12:06.226, registration at .280 and an outside notification at .312. In 5161f0e the outside handler checks Escape and the still-held left button before creating a window. This changes cancellation behavior. No temporary logging shipped.

### Regression results

| OS pointer action | Result | Observed state |
|---|---|---|
| Click linked then hello | Pass | One window, correct title after each click |
| Drag hello to end of source strip | Pass | linked, slides, hello |
| Drag linked outside and press Escape | Pass | Same order, one window |
| Release slides over document area | Pass | Exactly one new slides window, source kept linked and hello |
| Release linked beyond a short window | Pass | Exactly one new linked window, source kept hello and slides |
| Click source after transfer | Pass | Source responded and accepted another drag |
| Move linked onto slides in other strip | Pass | Destination held slides and linked |
| Transfer final hello | Pass | Source closed, all three in destination |

Local evidence is in artifacts/follow/{matrix,desktop}/trace. An early uncontrolled pointer run detached a tab during an intended click. This did not repeat with coordinate checks. Risks include swapped buttons, releasing Escape and the mouse together, and targets that consume the drop. The tests establish window creation on the tested targets only.

## 2. Closed document lifetime

Run the lifetime benchmark from AUDIT_NOTES.md with hello.pdf open, 40 unopened tabs closed in batches, then 100 opens and closes of book-1000.pdf copied as book1.pdf. The reader stays open with one tab. The benchmark forces collection, waits for finalizers off the UI thread, collects again and samples weak references.

The original heap contained 141 DocumentViews. Sample 01d30220e848 was closed with a null document. Its ViewerControl (1d302215138) referenced Scroller (1d302215c58) and Canvas (1d302216cf0). CurrentPageChanged and AnnotationEdited delegates (1d302221fa0 and 1d302222060) targeted that same closed view. SOS gcroot found zero ordinary managed roots for the sample. This dump does not identify a particular native GC handle.

Isolated lifetime probes narrowed the owner to the Win2D canvas and its XAML references. Ordinary controls released, while five of five closed viewers survived RemoveFromVisualTree. Removing either the Scroller content reference or the generated Canvas field alone still left five alive. Removing both released all five. Disconnecting viewer callbacks alone released the parent views but left the viewers alive. Clearing tab tags alone was insufficient.

CloseViewer now disconnects scrolling callbacks, releases both canvas references and removes handlers capturing the document view. Late theme, load, scale, ink and search callbacks tolerate teardown. This runs on permanent close only. Canvas cleanup alone left 1/100 views in one run and a changing tail of recent views in a longer run. The event cleanup addresses that remaining path.

### Measurements for 4a0eec2

The standard Release x64 benchmark built with zero warnings and errors. The same build without benchmark markers accepted pointer clicks on linked and slides, Find, the slides close button, the linked close button and Fit Page. Only hello remained. Local traces are in artifacts/follow/{before,finalc1,pointer2}.

| Phase | Before private MiB | After private MiB | Before handles | After handles |
|---|---:|---:|---:|---:|
| Start | 179 | 168 | 972 | 956 |
| 20 | 379 | 315 | 1187 | 997 |
| 40 | 421 | 355 | 1336 | 1033 |
| 60 | 466 | 384 | 1489 | 1176 |
| 80 | 532 | 398 | 1637 | 1161 |
| 100 | 591 | 402 | 1776 | 1145 |
| After collection | 586 | 400 | 1770 | 1008 |

Closed DocumentViews surviving collection fell from 100/100 to 0/100. Managed memory after collection fell from 34 to 12 MiB. Both runs ended with 58 threads, one window and one tab.

In the extended diagnostic run (artifacts/follow/steady), private memory after collection was 404, 418, 511, 528, 542, 537 and 577 MiB at 50-cycle intervals from 100 through 400. Corresponding handle counts were 984, 1026, 1010, 1024, 1043, 1051 and 1053. Managed memory stayed at 12 MiB. The last sample retained six recent PdfViewer controls, no closed DocumentViews, no closed tab items, no canvases and no PDF documents among the tracked references. Two additional collections still left those viewers alive. Some long runs overlapped in separate processes on the second display. These numbers measure process private bytes, not a tally of live native allocations.

The [Win2D reference cycle guidance](https://microsoft.github.io/Win2D/WinUI3/html/RefCycles.htm) explains why explicit canvas references matter. Rune also needs to keep background tabs functional across temporary unloads. The standard test suite passed 513/513 with the local SDK.

### Long sessions and remaining risk

The first 800-cycle run (trend) forced collection every 50 cycles. At cycles 650, 700, 750 and 800, private memory was 641, 631, 642 and 637 MiB, with 1072, 1071, 1080 and 1065 handles. All checkpoints had zero surviving closed views. The final extra collection gave 633 MiB and 1064 handles. This is a late plateau over a short interval, with substantial growth after cycle 100.

Additional experiments used isolated benchmark copies. They change timing or workload and are diagnostic only.

* With shorter delays, 300 never-displayed tabs ended at 143 MiB. Another 300 with PDF open and viewer setup skipped ended at 243 MiB. Adding 300 with the normal viewer and sidebar reached 556 MiB. Only 40 MiB was committed to the managed heap at that point. Forcing large object heap compaction in a separate run did not stop growth. No forced collections were added to production.
* With SidebarOpenByDefault false, the normal 400-cycle diagnostic retained zero DocumentViews but rose from 1178 handles at 100 to 1739 at 400. A heap sample during this run had just 12 SafeFileHandles and 11 PdfDocuments before collection. At the end, ten recent viewers and zero closed PDF documents survived the final collections.
* To isolate handle types, a diagnostic build sampled its own handles with the sidebar closed, using 95 ms open and 75 ms closed delays. At 20 cycles there were 42 DxgkSharedResource handles, 58 sections and 51 files. After collection at 300, there were 512 shared graphics handles, 300 sections and 51 files. After another 18 seconds idle and collection, all three counts were unchanged, even though managed memory fell from 7 to 2 MiB. The process still held 1715 handles. This identifies the resource classes. It does not establish which native component owns them or whether the driver will eventually reuse them.

### Graphics resource investigation and candidate

Commit a8fc175 adds an optional extended benchmark. Follow the lifetime instructions above with both lifetime.bench and lifetime-long.bench present. The extended mode writes retention.csv alongside lifetime.csv every 50 cycles. Run once with defaults and once with a fresh state.json containing `{"Settings":{"SidebarOpenByDefault":false}}`. Preserve the two output folders separately.

| 800-cycle benchmark before surface reuse | 100 cycles | 400 cycles | 800 cycles | After final collection |
|---|---:|---:|---:|---:|
| Default private MiB | 373 | 538 | 587 | 587 |
| Default handles | 1025 | 1039 | 1056 | 1046 |
| Sidebar off private MiB | 303 | 401 | 470 | 470 |
| Sidebar off handles | 1170 | 1792 | 2673 | 2673 |

Both runs had zero retained closed DocumentViews at all checkpoints (repeat and sidelong). The sidebar-off run rules out a general handle plateau. The weak-reference test alone misses this problem.

| Sidebar off, 300 cycles after collection | Graphics handles | Total handles | Private MiB |
|---|---:|---:|---:|
| Control | 512 | 1718 | 386 |
| Trim the shared graphics device periodically | 540 | 1769 | 372 |
| Detach DocHost before closing | 524 | 1760 | 406 |
| Defer Win2D removal to unload | 514 | 1730 | 406 |
| Unsubscribe pointer handlers alone | 498 | 1678 | 369 |
| Prototype with one reusable canvas and pointer cleanup | 46 | 1000 | 388 |

The prototype isolated the effect of repeatedly creating and discarding graphics surfaces. It reduced handle growth, with no demonstrated private memory improvement. Local data is under artifacts/follow/{handles,trim,detach,onunload,off,pool}. None of the native handle sampling code was committed.

**Candidate 5e73d44 is unverified in the running app.** It constructs the canvas in code, disconnects all pointer and drawing handlers, clears capture and manipulation state, removes the canvas from its parent and allows a later viewer on the same thread to take one unloaded surface. Extra surfaces are discarded. The prototype used a different initialization path. Its measurements cannot be attributed to the final implementation. Both benchmark and non-benchmark Release x64 builds passed with zero errors and warnings. All 513 automated tests passed. Windows reported only DISPLAY1 when live verification resumed. The placement guard prevented activation on the primary display. The three hidden attempts were stopped before they produced samples. No PDF format, settings schema or product dependency changed.

## 3. Polish status

The requested order requires live verification of both prior tasks. The graphics issue remains open, so the following groups are deferred. No polish commits have been made.

| Group | Remaining work | Running app verification |
|---|---|---|
| DialogHost | Correct the single-window comment and compare with window ownership | Pending |
| README | Reconcile the 4 GB statement with the 4,294,967,295 byte limit | Pending |
| Wording | Review empty, loading and error states together | Pending |
| Hover and focus | Traverse the strip and toolbar in both themes and check focus rings | Pending |
| Shortcuts | Compare every binding with menu labels and exercise conflicts | Pending |
| Clipboard | Select text, copy, paste into Notepad and compare | Pending |

Open and outside this run are Narrator, mixed-monitor DPI, touch and stylus, presentation mode and ARM64 hardware.

## 4. Questions

* Where did the missing-window drop end, over the document, desktop, another application or another display? Which mouse button and tab were used? The tested targets produced windows.
* Is there a private-memory budget for a sustained session on this hardware? A late flattening in one run does not establish an acceptable ceiling.

## 5. Release decision

**No ship.** The closed document count improved, but the sidebar-off handle growth is reproducible and the proposed change still needs live verification. The original missing-window report remains unconfirmed.

1. Restore the second display. Run the final build in isolated state. Close a document during Find, reopen it twice, switch between different PDFs and transfer tabs. Check the actual rendered page for blank or stale pixels, pointer response, focus, selection and correct document identity. Repeat the drag matrix with a physical mouse, including the original drop target.
2. Repeat the standard 100-cycle run and both 800-cycle runs on the final code. Require zero surviving closed views and sustained private-memory and handle plateaus in both sidebar configurations. If growth persists, profile the remaining graphics allocations and repeat the measurements before accepting the change.
3. Complete and verify the six polish groups in order, committing each separately. Rebuild without RuneBenchmark and repeat the pointer smoke tests against the intended release tree, including a decision on the pre-existing local changes.
