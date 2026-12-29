#if RUNE_BENCHMARK
using System.Diagnostics;
using Microsoft.UI.Xaml.Controls;
using Rune.Controls;

namespace Rune.Controls
{
    public sealed partial class PdfViewer
    {
        internal int RenderCount, PreviewCount, DrawCount;
        internal int LastDrawnPage = -1;
        internal long BenchmarkBytes => _tileBytes;
        internal bool HasTile(int page) => _tiles.Keys.Any(k => k.PageIndex == page && !k.IsPreview);

        internal bool SelectFirstWord()
        {
            if (_layout is null || !_pageTexts.TryGetValue(0, out var page) || page is not { Count: > 0 }) return false;
            var box = page.CharBoxes[0];
            return SelectWordAt(ToDocumentPoint(0, box.X + box.Width / 2, box.Y + box.Height / 2));
        }
    }

    public sealed partial class DocumentView
    {
        internal int ThumbnailCount => _thumbnails.Count(t => t.IsRendered);
        internal bool HasNotice => Notice.OpenForCheck;
    }

    public sealed partial class NoticeHost
    {
        internal bool OpenForCheck => Bar.IsOpen;
    }
}

namespace Rune
{
    public sealed partial class MainWindow
    {
        // Dedicated test build only. Use a fresh directory with sample copies.
        private async Task BenchmarkAsync(string dir)
        {
            if (Tabs.TabItems.Count != 0 || !File.Exists(Path.Combine(dir, "run.bench"))) return;
            try { await MeasureAsync(dir); }
            catch (Exception ex)
            {
                File.WriteAllText(Path.Combine(dir, "failure.txt"), ex.GetType().Name);
            }
            finally { Close(); }
        }

        private async Task MeasureTabLifetimeAsync(string dir)
        {
            using var process = Process.GetCurrentProcess();
            using var log = new StreamWriter(Path.Combine(dir, "lifetime.csv")) { AutoFlush = true };
            log.WriteLine("phase,windows,tabs,threads,handles,privateMiB,managedMiB");
            async Task SampleAsync(string phase)
            {
                await Task.Delay(750);
                process.Refresh();
                log.WriteLine($"{phase},{WindowsById.Count},{Tabs.TabItems.Count},{process.Threads.Count}," +
                    $"{process.HandleCount},{process.PrivateMemorySize64 >> 20},{GC.GetTotalMemory(false) >> 20}");
            }

            await LoadDocumentAsync(Path.Combine(dir, "hello.pdf"), initialPage: 1);
            await SampleAsync("start");
            for (int batch = 1; batch <= 4; batch++)
            {
                // Restored background tabs can be closed before their first Loaded event.
                for (int i = 0; i < 10; i++) AddTab(Path.Combine(dir, $"unused{i}.pdf"), null, false);
                while (Tabs.TabItems.Count > 1) CloseTab((TabViewItem)Tabs.TabItems[1]);
                await SampleAsync($"lazy-{batch * 10}");
            }

            var closed = new List<WeakReference>();
            // Opt in to a longer run to distinguish warm-up from steady growth.
            // Preserve the original sampling schedule for lifetime.bench.
            bool extended = File.Exists(Path.Combine(dir, "lifetime-long.bench"));
            string retention = Path.Combine(dir, "retention.csv");
            if (extended) File.WriteAllText(retention, $"cycles,closedViewsAlive,gcCommittedMiB{Environment.NewLine}");
            int cycles = extended ? 800 : 100;
            for (int i = 1; i <= cycles; i++)
            {
                await LoadDocumentAsync(Path.Combine(dir, "book1.pdf"), initialPage: 1);
                await Task.Delay(150);
                closed.Add(new WeakReference(CurrentView!));
                CloseTab((TabViewItem)Tabs.TabItems[1]);
                await Task.Delay(100);
                if (!extended && i % 20 == 0) await SampleAsync($"opened-{i}");
                if (extended && i % 50 == 0)
                {
                    await CollectAsync();
                    await SampleAsync($"collected-{i}");
                    File.AppendAllText(retention,
                        $"{i},{closed.Count(reference => reference.IsAlive)},{GC.GetGCMemoryInfo().TotalCommittedBytes >> 20}{Environment.NewLine}");
                }
            }
            await CollectAsync();
            await SampleAsync("collected");
            File.WriteAllText(Path.Combine(dir, "retained.txt"), closed.Count(reference => reference.IsAlive).ToString());

            static async Task CollectAsync()
            {
                GC.Collect();
                await Task.Run(GC.WaitForPendingFinalizers);
                GC.Collect();
            }
        }

        private async Task CheckReaderAsync(string dir)
        {
            using var log = new StreamWriter(Path.Combine(dir, "checks.txt")) { AutoFlush = true };
            void Check(bool success, string description)
            {
                log.WriteLine($"{(success ? "PASS" : "FAIL")} {description}");
                if (!success) throw new InvalidOperationException(description);
            }
            async Task WaitAsync(Func<bool> ready, string description)
            {
                var timer = Stopwatch.StartNew();
                while (timer.ElapsedMilliseconds < 5000)
                {
                    if (ready()) return;
                    await Task.Delay(25);
                }
                Check(false, description);
            }

            string copy = Path.Combine(dir, $"{Guid.NewGuid():N}.pdf");
            File.Copy(Path.Combine(dir, "hello.pdf"), copy);
            await LoadDocumentAsync(copy, initialPage: 1);
            var view = CurrentView!;
            var viewer = view.Viewer;
            await WaitAsync(viewer.SelectFirstWord, "select a word");
            Check(viewer.SelectedText == "Hello", "selection hit testing");
            OpenOrActivate(Path.Combine(dir, "book1.pdf"));
            var book = CurrentView!;
            Tabs.SelectedIndex = 0;
            await book.EnsureLoadedAsync(null);
            Check(CurrentView == view && book.Viewer.PageCount == 1000, "switch during load");
            Tabs.SelectedIndex = 1;
            ShowFindBar();
            FindBox.Text = "Page";
            await WaitAsync(() => _searchHits.Count > 0, "start search");
            for (int i = 0; i < 20; i++)
            {
                Tabs.SelectedIndex = i % 2;
                await Task.Delay(25);
            }
            Check(_searchHits.Count == 0 && WindowsById.Count == 1, "switch during search");
            await LoadDocumentAsync(Path.Combine(dir, "corrupt.pdf"), initialPage: 1);
            Check(CurrentView!.HasNotice && !WindowNotice.OpenForCheck, "load error stays in its tab");
            Tabs.SelectedIndex = 0;
            await WaitAsync(() => viewer.HasTile(0), "return to valid PDF");
            Check(!view.HasNotice && !WindowNotice.OpenForCheck, "no stale error");
            viewer.AddNote(0, 100, 100, "Regression check");
            await WaitAsync(() => view.IsDirty, "add note");
            await view.SaveInPlaceAsync();
            Check(!view.IsDirty && view.SelectedPageCount == 1, "save keeps thumbnail selection");
            Check(await view.ExtractSelectedPagesAsync(Path.Combine(dir, $"{Guid.NewGuid():N}.pdf")), "extract after save");
        }

        private async Task MeasureAsync(string dir)
        {
            using var process = Process.GetCurrentProcess();
            if (File.Exists(Path.Combine(dir, "reader.bench")))
            {
                await CheckReaderAsync(dir);
                return;
            }
            if (File.Exists(Path.Combine(dir, "lifetime.bench")))
            {
                await MeasureTabLifetimeAsync(dir);
                return;
            }
            using var output = new StreamWriter(Path.Combine(dir, "metrics.csv")) { AutoFlush = true };
            output.WriteLine("phase,privateMiB,workingMiB,cpuMs,firstTileMs,tileMiB,thumbnails,managedMiB,gcCommittedMiB,renders,previews,draws");
            void Sample(string phase, long latency = 0)
            {
                process.Refresh();
                var views = AllDocumentViews().ToArray();
                output.WriteLine($"{phase},{process.PrivateMemorySize64 >> 20},{process.WorkingSet64 >> 20}," +
                    $"{(long)process.TotalProcessorTime.TotalMilliseconds},{latency},{views.Sum(v => v.Viewer.BenchmarkBytes) >> 20}," +
                    $"{views.Sum(v => v.ThumbnailCount)},{GC.GetTotalMemory(false) >> 20},{GC.GetGCMemoryInfo().TotalCommittedBytes >> 20}," +
                    $"{views.Sum(v => v.Viewer.RenderCount)},{views.Sum(v => v.Viewer.PreviewCount)},{views.Sum(v => v.Viewer.DrawCount)}");
            }
            async Task WaitTile(PdfViewer viewer, int page, Stopwatch watch)
            {
                while (!viewer.HasTile(page))
                {
                    if (watch.ElapsedMilliseconds > 10000) throw new TimeoutException("Missing tile");
                    await Task.Delay(10);
                }
            }
            AppWindow.Resize(new Windows.Graphics.SizeInt32(1200, 800));
            if (File.Exists(Path.Combine(dir, "single.bench")))
            {
                _state.Settings.SidebarOpenByDefault = false;
                await LoadDocumentAsync(Path.Combine(dir, "book1.pdf"), initialZoom: 1);
                var viewer = CurrentView!.Viewer;
                var timer = Stopwatch.StartNew();
                while (viewer.LastDrawnPage < 0 && timer.ElapsedMilliseconds < 10000)
                    await Task.Delay(5);
                if (viewer.LastDrawnPage < 0) throw new TimeoutException("No draw");
                long startup = (long)(DateTime.UtcNow - process.StartTime.ToUniversalTime()).TotalMilliseconds;
                await Task.Delay(1000);
                Sample("single", startup);
                return;
            }
            await Task.Delay(600);
            Sample("empty");
            string[] files = ["hello", "book1", "book2", "book3", "book4"];
            _restoringSession = true;
            foreach (string file in files) AddTab(Path.Combine(dir, file + ".pdf"), null, false);
            _restoringSession = false;
            UpdateStartPageVisibility();
            foreach (string file in files)
            {
                var clock = Stopwatch.StartNew();
                Tabs.SelectedIndex = Array.IndexOf(files, file);
                var view = CurrentView!;
                await LoadTabAsync(view);
                await WaitTile(view.Viewer, 0, clock);
                long first = clock.ElapsedMilliseconds;
                await Task.Delay(350);
                Sample(file, first);
                if (file == "hello") continue;
                var timings = new List<long>();
                for (int i = 1; i <= 20; i++)
                {
                    int page = i * 47;
                    clock.Restart();
                    view.Viewer.GoToPage(page);
                    await WaitTile(view.Viewer, page, clock);
                    timings.Add(clock.ElapsedMilliseconds);
                    await Task.Delay(85);
                }
                timings.Sort();
                Sample(file + "-median", timings[9]);
                Sample(file + "-p95", timings[18]);
            }
            Tabs.SelectedIndex = 1;
            var back = Stopwatch.StartNew();
            await WaitTile(CurrentView!.Viewer, 940, back);
            Sample("return", back.ElapsedMilliseconds);
            while (Tabs.TabItems.Count > 1) CloseTab((TabViewItem)Tabs.TabItems[1]);
            await Task.Delay(1000);
            Sample("closed");
            back.Restart();
            ReopenClosedTab();
            var reopened = CurrentView!.Viewer;
            try { await WaitTile(reopened, 940, back); }
            catch (TimeoutException)
            {
                Sample($"failed-reopen-page-{reopened.CurrentPage + 1}", back.ElapsedMilliseconds);
                throw;
            }
            long delay = back.ElapsedMilliseconds;
            await Task.Delay(350);
            Sample($"reopen-page-{reopened.CurrentPage + 1}", delay);
        }
    }
}
#endif
