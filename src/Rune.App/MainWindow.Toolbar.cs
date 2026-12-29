using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Rune.Controls;
using Rune.Engine;

namespace Rune;

public sealed partial class MainWindow
{
    private ToolbarLayout? _toolbarLayout;

    private void Toolbar_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (Toolbar.ActualWidth <= 0 || PageGroup.ActualWidth <= 0) return;

        // Reserve the fixed reader buttons even when they are folded. Measuring
        // only visible controls would oscillate as the window crosses a threshold.
        double button = PenToolButton.Width;
        // At the smallest widths even the page count competes with the two
        // menus. Use the window width alone here so hiding the count cannot
        // cause a measurement loop. Keep Ctrl+G and the page field available.
        var resources = Application.Current.Resources;
        bool tiny = Toolbar.ActualWidth < 8 * button;
        PageCountLabel.Visibility = PageDivider.Visibility = Show(!tiny);
        Toolbar.ColumnSpacing = tiny ? 0 : (double)resources["ToolbarGap"];
        PageGroup.Margin = tiny ? new Thickness(0) : (Thickness)resources["PageGroupMargin"];
        double gap = Toolbar.ColumnSpacing;
        double inner = Toolbar.ActualWidth - Toolbar.Padding.Left - Toolbar.Padding.Right;
        double page = PageGroup.ActualWidth + PageGroup.Margin.Left + PageGroup.Margin.Right;
        double divider = tiny ? 0 : PageDivider.Width + PageDivider.Margin.Left + PageDivider.Margin.Right;
        double left = 6 * button + page + divider + 7 * gap;
        double right = 3 * button + 4 * gap;
        var mode = ToolbarFit.Choose(inner - left - right, button, EditTools.Spacing);

        // Centre across the whole header only when both sides clear the tools.
        bool centre = mode == ToolbarLayout.Full &&
            inner >= 2 * Math.Max(left, right) + 7 * button + 6 * EditTools.Spacing;
        Grid.SetColumn(EditTools, centre ? 0 : 7);
        Grid.SetColumnSpan(EditTools, centre ? 12 : 1);
        if (_toolbarLayout == mode) return;
        _toolbarLayout = mode;
        EditMenu.Hide();
        HideToolOptions();

        bool full = mode == ToolbarLayout.Full;
        bool quick = mode is ToolbarLayout.Full or ToolbarLayout.QuickTools;
        bool compact = mode is ToolbarLayout.CompactReader or ToolbarLayout.MinimalReader;
        bool minimal = mode == ToolbarLayout.MinimalReader;
        static Visibility Show(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;

        EditOverflow.Visibility = Show(!full);
        NoteToolButton.Visibility = TextToolButton.Visibility =
            ImageToolButton.Visibility = SignToolButton.Visibility = Show(full);
        PenToolButton.Visibility = HighlighterToolButton.Visibility = EraserToolButton.Visibility = Show(quick);
        PenOverflow.Visibility = HighlighterOverflow.Visibility = EraserOverflow.Visibility = Show(!quick);

        FitWidthButton.Visibility = FitPageButton.Visibility =
            RotateLeftButton.Visibility = RotateRightButton.Visibility = Show(!compact);
        ReaderOverflowDivider.Visibility = WidthOverflow.Visibility = PageOverflow.Visibility =
            LeftOverflow.Visibility = RightOverflow.Visibility = Show(compact);
        SidebarButton.Visibility = LayoutButton.Visibility =
            FindButton.Visibility = NightButton.Visibility = Show(!minimal);
        SidebarOverflow.Visibility = LayoutOverflow.Visibility =
            FindOverflow.Visibility = NightOverflow.Visibility = Show(minimal);
        SyncOverflow(_activeViewer?.ActiveTool ?? AnnotationTool.None);
    }

    private void SyncOverflow(AnnotationTool tool)
    {
        PenOverflow.IsChecked = tool == AnnotationTool.Pen;
        HighlighterOverflow.IsChecked = tool == AnnotationTool.Highlighter;
        NoteOverflow.IsChecked = tool == AnnotationTool.Note;
        TextOverflow.IsChecked = tool == AnnotationTool.Text;
        ImageOverflow.IsChecked = tool == AnnotationTool.Image;
        SignOverflow.IsChecked = tool == AnnotationTool.Signature;
        EraserOverflow.IsChecked = tool == AnnotationTool.Eraser;

        var active = tool switch
        {
            AnnotationTool.Pen => PenOverflow,
            AnnotationTool.Highlighter => HighlighterOverflow,
            AnnotationTool.Note => NoteOverflow,
            AnnotationTool.Text => TextOverflow,
            AnnotationTool.Image => ImageOverflow,
            AnnotationTool.Signature => SignOverflow,
            AnnotationTool.Eraser => EraserOverflow,
            _ => null
        };
        bool hidden = active?.Visibility == Visibility.Visible && EditOverflow.Visibility == Visibility.Visible;
        ActiveToolDot.Visibility = hidden ? Visibility.Visible : Visibility.Collapsed;
        string label = _toolbarLayout == ToolbarLayout.QuickTools ? "More editing tools" : "Editing tools";
        if (hidden) label += $" ({active!.Text} active)";
        AutomationProperties.SetName(EditOverflow, label);
        ToolTipService.SetToolTip(EditOverflow, label);
    }

    private void EditMenu_Opening(object sender, object e)
    {
        HideToolOptions();
        SyncOverflow(_activeViewer?.ActiveTool ?? AnnotationTool.None);
        WidthOverflow.IsChecked = FitWidthButton.IsChecked == true;
        PageOverflow.IsChecked = FitPageButton.IsChecked == true;
        NightOverflow.IsChecked = NightButton.IsChecked == true;
        SidebarOverflow.IsChecked = SidebarButton.IsChecked == true;
    }

    private void LayoutOverflow_Click(object sender, RoutedEventArgs e)
        => LayoutButton.Flyout.ShowAt(EditOverflow);
}
