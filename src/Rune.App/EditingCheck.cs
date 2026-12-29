#if RUNE_BENCHMARK
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Rune.Engine;
using Windows.Foundation;

namespace Rune
{
    public sealed partial class MainWindow
    {
        // Run only with an isolated state directory containing a copy of hello.pdf.
        internal async Task CheckEditingAsync()
        {
            Activated -= MainWindow_FirstActivated;
            bool keepOpen = false;
            try
            {
                if (StateDirOverride is not { } dir) return;
                var displays = DisplayArea.FindAll();
                DisplayArea? area = null;
                for (int i = 0; i < displays.Count; i++)
                {
                    if (displays[i].IsPrimary) continue;
                    area = displays[i];
                    break;
                }
                if (area == null)
                {
                    File.WriteAllText(Path.Combine(dir, "check.txt"), "No secondary display");
                    return;
                }
                var bounds = GetScreenWorkArea(area);
                if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Maximized } presenter)
                    presenter.Restore();
                AppWindow.MoveAndResize(bounds);
                if (DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.None)?.IsPrimary != false)
                    throw new InvalidOperationException("Window placement failed");
                AppWindow.Show(false);
                await Task.Delay(350);
                if (Environment.GetEnvironmentVariable("RUNE_CHECK_EDITING") == "manual")
                {
                    await RestoreSessionAsync();
                    _startupComplete = true;
                    var display = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.None);
                    if (display?.IsPrimary != false || !AppWindow.IsVisible)
                        throw new InvalidOperationException("Secondary window not visible");
                    File.WriteAllText(Path.Combine(dir, "check.txt"),
                        $"Visible on secondary display, {bounds.Width}x{bounds.Height}, {Tabs.TabItems.Count} tabs");
                    keepOpen = true;
                    return;
                }
                await LoadDocumentAsync(Path.Combine(dir, "hello.pdf"), initialPage: 1);
                var view = CurrentView ?? throw new InvalidOperationException("Missing sample");
                await Task.Delay(350);
                using var log = new StreamWriter(Path.Combine(dir, "check.txt")) { AutoFlush = true };
                log.WriteLine($"Secondary work area {bounds.Width}x{bounds.Height}");
                await view.Viewer.CheckPictureAsync(log);
            }
            catch (Exception ex)
            {
                if (StateDirOverride != null) File.AppendAllText(Path.Combine(StateDirOverride, "check.txt"), ex.ToString());
            }
            finally
            {
                if (!keepOpen)
                {
                    _closeApproved = true;
                    Close();
                }
            }
        }
    }
}

namespace Rune.Controls
{
    public sealed partial class PdfViewer
    {
        internal async Task CheckPictureAsync(TextWriter log)
        {
            var open = HandCursors.Get(false);
            var closed = HandCursors.Get(true);
            log.WriteLine($"Cursor types {open.GetType().Name}, {closed.GetType().Name}");
            if (open is Microsoft.UI.Input.InputSystemCursor || closed is Microsoft.UI.Input.InputSystemCursor ||
                ReferenceEquals(open, closed)) throw new InvalidOperationException("Cursor fallback");
            var doc = _document ?? throw new InvalidOperationException("Document not loaded");
            var pixels = new byte[2048 * 512 * 4];
            for (int i = 0; i < pixels.Length; i += 4)
            {
                pixels[i] = (byte)(i / 4);
                pixels[i + 3] = 255;
            }
            int index = -1;
            var original = new Rect(50, 100, 200, 50);
            await RunOnRenderThreadAsync(PdfWorkPriority.Interactive, () =>
                doc.AddStamp(0, 50, 100, 200, 50, pixels, 2048, 512, out index));
            InvalidatePage(0);
            _selected = (0, index, original, StampKind.Image);
            BeginPicturePreview();
            var adjusted = new Rect(60, 110, 320, 80);
            _selected = (0, index, adjusted, StampKind.Image);
            ReviewPicture(original);
            for (int i = 0; i < 50 && _picturePreview == null; i++) await Task.Delay(50);
            await Task.Delay(200);
            if (_picturePreview == null || PictureActions.ActualWidth <= 0 ||
                PictureActions.Visibility != Visibility.Visible) throw new InvalidOperationException("No preview or buttons");
            CancelPicture_Click(this, null!);
            if (_selected?.Local != original || PictureActions.Visibility != Visibility.Collapsed)
                throw new InvalidOperationException("Cancel failed");
            log.WriteLine("Preview and cancel passed");
            _selected = (0, index, adjusted, StampKind.Image);
            ReviewPicture(original);
            var committed = new TaskCompletionSource();
            AnnotationEdited += (_, _) => committed.TrySetResult();
            ApplyPicture_Click(this, null!);
            await committed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            int updated = _selected!.Value.Index;
            var image = await RunOnRenderThreadAsync(PdfWorkPriority.Interactive, () => doc.TryReadStampImage(0, updated));
            if (image == null || !image.Bgra.SequenceEqual(pixels) ||
                Math.Abs(doc.GetAnnotations(0)[updated].Width - adjusted.Width) > 0.1)
                throw new InvalidOperationException("Resize failed");
            log.WriteLine("Apply preserved all 2048x512 source pixels");
        }
    }
}
#endif
