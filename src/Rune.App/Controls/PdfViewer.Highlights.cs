using Microsoft.Graphics.Canvas;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Rune.Engine;
using Rune.Styles;
using Windows.Foundation;
using Windows.UI;

namespace Rune.Controls;

public sealed partial class PdfViewer
{
    private HighlightHit? _highlight;
    private Flyout? _highlightBar;
    internal bool HighlightControlsOpen => _highlightBar?.IsOpen == true ||
        (_highlight != null && _pageMenu?.IsOpen == true);
    private int _highlightRequest;
    private (uint Id, Point Start)? _highlightPress;

    private bool ClearHighlight()
    {
        _highlightRequest++;
        if (_highlight is null) return false;
        _highlight = null;
        _highlightBar?.Hide();
        _highlightBar = null;
        Canvas.Invalidate();
        return true;
    }

    private void DrawSelectedHighlight(CanvasDrawingSession session)
    {
        if (_highlight is not { } hit || _layout is null) return;
        var page = _layout.GetPageRect(hit.Page);
        foreach (var line in hit.Lines)
            session.DrawRectangle(HighlightRect(hit.Page, page, line), RuneColors.SelectedStampBorder(_nightMode), 1.5f);
    }

    private static readonly (string Name, byte R, byte G, byte B)[] MarkColors =
    [
        ("Yellow", 255, 210, 0), ("Green", 65, 205, 110), ("Blue", 70, 165, 255),
        ("Pink", 255, 105, 175), ("Orange", 255, 145, 30)
    ];

    private async Task<bool> SelectHighlightAsync(Point position, bool context)
    {
        ClearHighlight();
        if (_document is not { } doc || _layout is not { PageCount: > 0 } layout) return false;
        var request = _highlightRequest;
        int page = layout.PageAt(position.X, position.Y);
        var (x, y) = ToPageLocal(page, position);
        HighlightHit? hit;
        try { hit = await _scheduler.RunAsync(PdfWorkPriority.Interactive, () => doc.FindHighlight(page, x, y)); }
        catch (Exception) { return false; }
        if (doc != _document || layout != _layout || request != _highlightRequest) return true;
        if (hit is null) return false;
        ClearSelectionState();
        _highlight = hit;
        Canvas.Invalidate();
        if (!hit.Editable)
        {
            HighlightNotice.Message = "This highlight has a custom appearance that Rune cannot safely edit.";
            HighlightNotice.IsOpen = true;
            return true;
        }
        var menu = new MenuFlyout();
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3 };
        void Option(string name, FrameworkElement content, Action action)
        {
            if (context)
            {
                var item = new MenuFlyoutItem { Text = name };
                if (content is Microsoft.UI.Xaml.Shapes.Ellipse dot)
                    item.Icon = new FontIcon { Glyph = "●", FontFamily = new FontFamily("Segoe UI"), Foreground = dot.Fill };
                item.Click += (_, _) => action();
                menu.Items.Add(item);
                return;
            }
            var button = new Button { Content = content, Padding = new Thickness(6), MinWidth = 32 };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, name);
            ToolTipService.SetToolTip(button, name);
            button.Click += (_, _) => action();
            row.Children.Add(button);
        }
        foreach (var color in MarkColors)
        {
            var fill = Color.FromArgb(255, color.R, color.G, color.B);
            Option(color.Name, new Microsoft.UI.Xaml.Shapes.Ellipse
                { Width = 18, Height = 18, Fill = new SolidColorBrush(fill) },
                () => ApplyHighlight(hit, (color.R, color.G, color.B, hit.Spec.Color.A)));
        }
        Option("Custom color and opacity…", new SymbolIcon(Symbol.More), () => CustomizeHighlight(hit, position));
        Option("Delete highlight", new SymbolIcon(Symbol.Delete), () => ApplyHighlight(hit, null));
        if (context)
        {
            menu.Closed += (_, _) => { if (_highlight == hit && _highlightBar is null) ClearHighlight(); };
            OpenPageMenu(menu, position);
            return true;
        }
        ShowHighlightFlyout(hit, position, new Flyout
        {
            Content = row,
            OverlayInputPassThroughElement = Canvas,
        });
        return true;
    }

    private void ShowHighlightFlyout(HighlightHit hit, Point position, Flyout flyout, ScrollViewer? pickerScroll = null)
    {
        if (_layout is null || _highlight != hit) return;
        var page = _layout.GetPageRect(hit.Page);
        var boxes = hit.Lines.Select(line => HighlightRect(hit.Page, page, line)).ToArray();
        double left = boxes.Min(b => b.Left), top = boxes.Min(b => b.Top);
        var bounds = new DipRect(left, top, boxes.Max(b => b.Right) - left, boxes.Max(b => b.Bottom) - top);
        var anchor = ViewerGeometry.HighlightAnchor(
            new DipRect(Scroller.HorizontalOffset, Scroller.VerticalOffset, ViewportW, ViewportH),
            position.X, position.Y, bounds, pickerScroll != null);

        // Keep Apply outside the scrollable area, even in a short window.
        if (pickerScroll != null) pickerScroll.MaxHeight = Math.Max(64, anchor.Space - 96);

        var previous = _highlightBar;
        _highlightBar = flyout;
        previous?.Hide();
        flyout.Closed += (_, _) => { if (_highlightBar == flyout) ClearHighlight(); };
        flyout.ShowAt(Canvas, new FlyoutShowOptions
        {
            Placement = anchor.Side switch
            {
                ViewerGeometry.HighlightSide.Left => FlyoutPlacementMode.Left,
                ViewerGeometry.HighlightSide.Right => FlyoutPlacementMode.Right,
                ViewerGeometry.HighlightSide.Top => FlyoutPlacementMode.Top,
                _ => FlyoutPlacementMode.Bottom
            },
            Position = new Point(anchor.X, anchor.Y)
        });
    }

    private void CustomizeHighlight(HighlightHit hit, Point position)
    {
        if (_highlight != hit) return;
        var old = hit.Spec.Color;
        var picker = new ColorPicker
        {
            Color = Color.FromArgb(old.A, old.R, old.G, old.B),
            IsAlphaEnabled = true,
            IsMoreButtonVisible = true // Expand numeric inputs on demand.
        };
        var apply = new Button { Content = "Apply color and opacity" };
        var panel = new StackPanel { Spacing = 8 };
        var scroll = new ScrollViewer { Content = picker, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        panel.Children.Add(scroll);
        panel.Children.Add(apply);
        apply.Click += (_, _) =>
        {
            var color = picker.Color;
            ApplyHighlight(hit, (color.R, color.G, color.B, Math.Max((byte)1, color.A)));
        };
        ShowHighlightFlyout(hit, position, new Flyout { Content = panel }, scroll);
    }

    private async void ApplyHighlight(HighlightHit hit, (byte R, byte G, byte B, byte A)? color)
    {
        if (_highlight != hit || !hit.Editable || _document is not { } doc) return;
        ClearHighlight();
        if (color == hit.Spec.Color) return;
        bool edited;
        try { edited = await _scheduler.RunAsync(PdfWorkPriority.Interactive, () => doc.EditHighlight(hit, color)); }
        catch (Exception) { edited = false; }
        if (_document != doc) return;
        if (!edited)
        {
            HighlightNotice.Message = "Rune could not update this highlight. Select it again to retry.";
            HighlightNotice.IsOpen = true;
            return;
        }
        InvalidatePage(hit.Page);
        DocumentEdited?.Invoke(this, EventArgs.Empty);
        AnnotationEdited?.Invoke(this, new AnnotationEditEventArgs
        {
            Label = color is null ? "delete highlight" : "change highlight color",
            PageIndex = hit.Page,
            UndoAction = d =>
            {
                if (color is { } next)
                {
                    var updated = hit with { Spec = hit.Spec with { Color = next } };
                    if (!d.EditHighlight(updated, hit.Spec.Color)) throw new InvalidOperationException("Highlight changed");
                }
                else d.AddAnnotationFromSpec(hit.Spec);
            },
            RedoAction = d =>
            {
                if (!d.EditHighlight(hit, color)) throw new InvalidOperationException("Highlight changed");
            }
        });
    }
}
