# Rune release audit notes

Scope is D:\code\rune at 87330dc plus the supplied local edits on codex/rune-1-readiness. The sibling Rust prototype has its own dirty tree. CI, README, Rune.slnx, Directory.Build.props, project files and package manifest identify the Windows .NET 10 app as the release target.

* Rune.App is a WinUI 3 desktop process. App.OnLaunched activates MainWindow, then handles the first path and optional page/zoom arguments. Explorer association comes from Package.appxmanifest. There is no Electron, renderer process, HTML viewer, preload or IPC bridge.
* MainWindow owns title-bar TabView items, one DocHost, keyboard accelerators, search and dialogs. Each Tag holds a DocumentView with a memoized lazy load, undo stack, sidebar and PdfViewer. Local changes share AppState across windows via WindowsById. The original drag implementation allocates an entire MainWindow in RequestTabWindow.
* Rune.Engine queues PDF work by priority. Rune.PdfiumInterop calls native bblanchon PDFium 153.0.7988 under a shared lock. PdfDocument caches pages. PageLayout maps viewport to pages. PdfViewer requests previews and sharp tiles, draws via Win2D and limits cached tile bytes. DocumentSearch queues individual background pages after a UI debounce. Results return through DispatcherQueue. Home thumbnails have a separate cache.
* File picker, drop, recent and CLI converge on OpenOrActivate. DocumentView coordinates write, disposal and reopen, with staged output and recovery. AppStateStore loads local Rune/state.json and replaces via temp file. RUNE_STATE_DIR isolates test runs. Recents carry per-file layout, scroll, zoom and bookmarks. Session carries paths and selected index.
* Baseline on Windows x64, user-local SDK 10.0.401, Release unpackaged. System dotnet lacked the SDK. With cached restore, -m:1 build/type check passed with zero warnings and errors. dotnet test tests/Rune.Tests -c Release passed 512/512. No separate lint target found. dotnet format Rune.slnx --verify-no-changes --no-restore reported 54 WHITESPACE errors. dotnet list Rune.slnx package --vulnerable --include-transitive --no-restore reported none on nuget.org. Native binary coverage is separate.
* Ran RuneBenchmark=true Release with run.bench in isolated state, hello.pdf and four copies of book-1000.pdf. First draw 4781 ms on first launch, multi run reopened page 941. Raw local logs in artifacts/audit. This is a measurement on one machine.

## Repeatable app checks

Build with the local .NET 10 SDK using the commands below. Each mode uses a new empty directory and copies of tests/corpus fixtures. Do not use a normal profile for a benchmark. Set RUNE_STATE_DIR to the absolute directory, put an empty run.bench in it and launch the resulting x64 Rune.exe. The app closes on completion. Inspect failure.txt as well as output, since the benchmark catches exceptions.

```powershell
dotnet build src/Rune.App -c Release -p:Platform=x64 -p:WindowsPackageType=None -p:RuneBenchmark=true -m:1
dotnet test tests/Rune.Tests -c Release -m:1
dotnet format Rune.slnx --verify-no-changes --no-restore
dotnet list Rune.slnx package --vulnerable --include-transitive --no-restore
```

All modes use book-1000.pdf copied as book1.pdf. For reader.bench add hello.pdf and corrupt.pdf. Inspect checks.txt for seven PASS rows. For lifetime.bench add hello.pdf and inspect lifetime.csv and retained.txt. For single.bench inspect metrics.csv. For the default multi-file test add hello.pdf and three more book copies named book2.pdf through book4.pdf. Each mode marker is an empty file. Rebuild without RuneBenchmark for distribution.

The click trace used temporary test-only instrumentation on window construction, visibility, activation, close, tab selection, drag and tear-out events, with timestamps from a shared Stopwatch. The click test must use real pointer events. Programmatic selection alone did not exercise the defect. Rerun by alternating clicks on two tab labels, then dragging a tab below the strip. Expect one registered window until the drop, then two. Check that the source remains interactive, and move the tab back. The temporary input driver is excluded from production.
