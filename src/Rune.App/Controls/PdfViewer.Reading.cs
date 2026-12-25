using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Rune.Engine;
using Windows.Foundation;
using Windows.System;

namespace Rune.Controls;

public sealed partial class PdfViewer
{
    // Independent of annotation tools. Esc returns to this tab's reading tool.
    private bool _hand = true;
    private (uint Id, Point Start, double X, double Y, PdfLink? Link)? _pan;
    private bool _moved;

    internal void SetReadingTool(bool hand)
    {
        _hand = hand;
        ClearPendingStamp();
        ActiveTool = AnnotationTool.None;
        _pointerOverLink = false;
        ProtectedCursor = InputSystemCursor.Create(CursorFor(ActiveTool));
    }

    private bool StartPan(PointerRoutedEventArgs e, Point documentPoint)
    {
        if (!_hand || e.Pointer.PointerDeviceType != PointerDeviceType.Mouse ||
            !Canvas.CapturePointer(e.Pointer)) return false;

        // Measure the drag against the viewport. The canvas moves during a drag.
        _pan = (e.Pointer.PointerId, e.GetCurrentPoint(Scroller).Position,
            Scroller.HorizontalOffset, Scroller.VerticalOffset, HitTestLink(documentPoint));
        _moved = false;
        if (HasSelection)
        {
            ClearSelectionState();
            Canvas.Invalidate();
        }
        return true;
    }

    private bool MovePan(PointerRoutedEventArgs e)
    {
        if (_pan is not { } pan || e.Pointer.PointerId != pan.Id) return false;
        var point = e.GetCurrentPoint(Scroller).Position;
        double dx = point.X - pan.Start.X, dy = point.Y - pan.Start.Y;
        _moved |= dx * dx + dy * dy >= 16;
        if (_moved)
            Scroller.ChangeView(Math.Max(0, pan.X - dx), Math.Max(0, pan.Y - dy), null, true);
        return true;
    }

    private void ActivateLink(PdfLink link)
    {
        if (link.IsInternal) GoToPage(link.TargetPageIndex, recordHistory: true);
        else if (link.Uri is { } uri) LinkActivated?.Invoke(this, uri);
    }

    // The flyout owns shortcuts while visible. For instance Ctrl+C on a link
    // must copy that URI even if text elsewhere was previously selected.
    private MenuFlyout? _pageMenu;

    private static void BindShortcut(MenuFlyoutItem item, string shortcut, Action action)
    {
        if (shortcut.Length == 0) return;
        item.Tag = action;
        item.KeyboardAcceleratorTextOverride = shortcut;
    }

    private void OpenPageMenu(MenuFlyout menu, Point position)
    {
        _pageMenu?.Hide();
        _pageMenu = menu;
        menu.Closed += (_, _) =>
        {
            if (ReferenceEquals(_pageMenu, menu)) _pageMenu = null;
        };
        menu.ShowAt(Canvas, position);
    }

    internal bool TryPageMenuShortcut(VirtualKey key, VirtualKeyModifiers modifiers)
    {
        if (_pageMenu is not { IsOpen: true } menu) return false;
        string shortcut = (modifiers.HasFlag(VirtualKeyModifiers.Control) ? "Ctrl+" : "") +
            (modifiers.HasFlag(VirtualKeyModifiers.Menu) ? "Alt+" : "") +
            (modifiers.HasFlag(VirtualKeyModifiers.Shift) ? "Shift+" : "") +
            (key == VirtualKey.Number6 ? "6" : key.ToString());
        var item = menu.Items.OfType<MenuFlyoutItem>()
            .FirstOrDefault(i => i.KeyboardAcceleratorTextOverride == shortcut);
        menu.Hide();
        if (item?.Tag is not Action command) return key is VirtualKey.Delete or VirtualKey.Escape;
        command();
        return true;
    }

    private void AddReadingTools(MenuFlyout menu)
    {
        void Tool(string label, IconElement icon, string shortcut, bool active, Action choose)
        {
            var item = new ToggleMenuFlyoutItem
            {
                Text = label,
                Icon = icon,
                IsChecked = active,
            };
            BindShortcut(item, shortcut, choose);
            item.Click += (_, _) => choose();
            menu.Items.Add(item);
        }

        var palm = (PathIcon)((DataTemplate)Resources["OpenPalm"]).LoadContent();
        Tool("Hand", palm, "Alt+H", _hand && ActiveTool == AnnotationTool.None, () => SetReadingTool(true));
        Tool("Select text", new FontIcon { Glyph = "\uE933" }, "Alt+V",
            !_hand && ActiveTool == AnnotationTool.None, () => SetReadingTool(false));
        Tool("Highlighter", new FontIcon { Glyph = "\uE7E6" }, "Ctrl+Shift+H", ActiveTool == AnnotationTool.Highlighter, () =>
        {
            ClearPendingStamp();
            ActiveTool = AnnotationTool.Highlighter;
        });
    }

    internal void ShowReadingMenu()
    {
        if (_layout == null || _document == null) return;
        var p = new Point(Scroller.HorizontalOffset + ViewportW / 2, Scroller.VerticalOffset + ViewportH / 2);
        if (_selection is { Count: > 0 } sel && sel.Rects.Any())
        {
            var r = sel.Rects.First();
            p = ToDocumentPoint(sel.PageIndex, r.X + r.Width / 2, r.Y + r.Height / 2);
        }
        else if (_selected is { } stamp)
            p = ToDocumentPoint(stamp.Page, stamp.Local.X + stamp.Local.Width / 2, stamp.Local.Y + stamp.Local.Height / 2);
        ShowPageMenu(p);
    }
}
