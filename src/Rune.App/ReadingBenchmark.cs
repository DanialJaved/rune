#if RUNE_BENCHMARK
using System.Diagnostics;
using Microsoft.UI.Xaml.Controls;
using Rune.Controls;

namespace Rune.Controls
{
    public sealed partial class PdfViewer
    {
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

        private async Task MeasureAsync(string dir)
        {
            using var process = Process.GetCurrentProcess();
            using var output = new StreamWriter(Path.Combine(dir, "metrics.csv")) { AutoFlush = true };
            output.WriteLine("phase,privateMiB,workingMiB,cpuMs,firstTileMs,tileMiB,thumbnails");
            void Sample(string phase, long latency = 0)
            {
                process.Refresh();
                var views = AllDocumentViews().ToArray();
                output.WriteLine($"{phase},{process.PrivateMemorySize64 >> 20},{process.WorkingSet64 >> 20},{(long)process.TotalProcessorTime.TotalMilliseconds},{latency},{views.Sum(v => v.Viewer.BenchmarkBytes) >> 20},{views.Sum(v => v.ThumbnailCount)}");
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
