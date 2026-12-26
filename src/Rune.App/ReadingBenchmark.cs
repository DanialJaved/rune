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
    }

    public sealed partial class DocumentView
    {
        internal int ThumbnailCount => _thumbnails.Count(t => t.IsRendered);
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

            for (int i = 1; i <= 100; i++)
            {
                await LoadDocumentAsync(Path.Combine(dir, "book1.pdf"), initialPage: 1);
                await Task.Delay(150);
                CloseTab((TabViewItem)Tabs.TabItems[1]);
                await Task.Delay(100);
                if (i % 20 == 0) await SampleAsync($"opened-{i}");
            }
            GC.Collect();
            await Task.Run(GC.WaitForPendingFinalizers);
            GC.Collect();
            await SampleAsync("collected");
        }

        private async Task MeasureAsync(string dir)
        {
            using var process = Process.GetCurrentProcess();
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
