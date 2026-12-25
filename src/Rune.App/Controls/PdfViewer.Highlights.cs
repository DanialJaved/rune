using Microsoft.Graphics.Canvas;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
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
                    item.Icon = new FontIcon { Glyph = "●", Foreground = dot.Fill };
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
        Option("Custom color and opacity…", new SymbolIcon(Symbol.More), () => CustomizeHighlight(hit));
        Option("Delete highlight", new SymbolIcon(Symbol.Delete), () => ApplyHighlight(hit, null));
        if (context)
        {
            menu.Closed += (_, _) => { if (_highlight == hit && _highlightBar is null) ClearHighlight(); };
            OpenPageMenu(menu, position);
            return true;
        }
        var boxes = hit.Lines.Select(line => HighlightRect(page, layout.GetPageRect(page), line)).ToArray();
        double top = boxes.Min(b => b.Top), bottom = boxes.Max(b => b.Bottom);
        bool above = top - Scroller.VerticalOffset >= 72;
        var bar = new Flyout
        {
            Content = row,
            OverlayInputPassThroughElement = Canvas,
            Placement = above ? Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.Top
                              : Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.Bottom
        };
        _highlightBar = bar;
        bar.Closed += (_, _) => { if (_highlightBar == bar) ClearHighlight(); };
        bar.ShowAt(Canvas, new Microsoft.UI.Xaml.Controls.Primitives.FlyoutShowOptions
        {
            Placement = bar.Placement,
            Position = new Point(position.X, above ? top - 4 : bottom + 4)
        });
        return true;
    }

    private void CustomizeHighlight(HighlightHit hit)
    {
        if (_highlight != hit) return;
        _highlightBar?.Hide();
        var old = hit.Spec.Color;
        var picker = new ColorPicker { Color = Color.FromArgb(old.A, old.R, old.G, old.B), IsAlphaEnabled = true };
        var apply = new Button { Content = "Apply color and opacity" };
        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(picker);
        panel.Children.Add(apply);
        var flyout = new Flyout { Content = panel };
        _highlightBar = flyout;
        apply.Click += (_, _) =>
        {
            var color = picker.Color;
            ApplyHighlight(hit, (color.R, color.G, color.B, Math.Max((byte)1, color.A)));
        };
        flyout.Closed += (_, _) => { if (_highlightBar == flyout) ClearHighlight(); };
        flyout.ShowAt(this);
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
