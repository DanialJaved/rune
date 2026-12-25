namespace Rune;

/// <summary>
/// The single source of truth for every keyboard shortcut Rune ships. The
/// shortcuts dialog renders it; keep it in sync when adding accelerators
/// (PROJECT.md §5 mirrors this table).
/// </summary>
internal static class ShortcutCatalog
{
    internal sealed record Shortcut(string Name, string Keys);
    internal sealed record Group(string Title, Shortcut[] Shortcuts);

    internal static readonly Group[] Groups =
    [
        new("Navigation",
        [
            new("Scroll", "↑ / ↓"),
            new("Previous / next page", "← / → or Ctrl+PgUp / PgDn"),
            new("Jump ten pages", "Shift+PgUp / PgDn"),
            new("Screen up / down", "PgUp / PgDn"),
            new("Screen down / up", "Space / Shift+Space"),
            new("First / last page", "Home / End or Ctrl+Home / End"),
            new("Back / forward", "Alt+← / Alt+→"),
            new("Go to page", "Ctrl+G / Ctrl+Shift+N"),
            new("Bookmark current page", "Ctrl+B"),
        ]),
        new("View",
        [
            new("Zoom in / out", "Ctrl++ / Ctrl+-"),
            new("Actual size", "Ctrl+1"),
            new("Fit width / fit page", "Ctrl+2 / Ctrl+0"),
            new("Rotate right / left", "Ctrl+R / Ctrl+Shift+R"),
            new("Night mode", "Ctrl+I"),
            new("Sidebar", "F9"),
            new("Full screen", "F11"),
            new("Presentation while reading", "Ctrl+L"),
            new("Dismiss or exit the current mode", "Esc"),
        ]),
        new("Find",
        [
            new("Find in document", "Ctrl+F"),
            new("Next / previous match", "F3 / Shift+F3"),
        ]),
        new("Annotate",
        [
            new("Pen, highlighter, note, text, picture, sign, eraser", "toolbar"),
            new("Hand / select text", "Alt+H / Alt+V"),
            new("Rename selected bookmark", "F2"),
            new("Underline / strike out selection", "Ctrl+U / Ctrl+Shift+X"),
            new("Page menu", "Shift+F10"),
            new("Toggle highlighter", "Ctrl+Shift+H"),
            new("Highlight selection", "Ctrl+H"),
            new("Sticky note", "Ctrl+6"),
            new("Draw with the pen", "Ctrl+E"),
            new("Type on the page", "Text tool"),
            new("Move or resize what you placed", "click it"),
            new("Resize a picture before dropping it", "Ctrl+wheel"),
            new("Delete what you placed", "Delete"),
            new("Put the tool away", "Esc"),
            new("Select current page text / copy", "Ctrl+A / Ctrl+C"),
        ]),
        // These take over from the document's own chords while a text box is
        // open or a form field has the caret, and hand them straight back on
        // Esc. Both halves matter, so both are listed.
        new("Formatting text (in a text box or a form field)",
        [
            new("Bold / italic / underline", "Ctrl+B / Ctrl+I / Ctrl+U"),
            new("Bigger / smaller", "Ctrl+Shift+> / Ctrl+Shift+<"),
            new("Left / centre / right / justify", "Ctrl+L / Ctrl+E / Ctrl+R / Ctrl+J"),
            new("Finish the box and free the shortcuts", "Esc"),
            new("Reflow a text box (its type stays the same size)", "drag a corner"),
        ]),
        new("File & window",
        [
            new("Open in a tab", "Ctrl+O / Ctrl+T"),
            new("Save / save as", "Ctrl+S / Ctrl+Shift+S"),
            new("Print", "Ctrl+P"),
            new("Document properties", "Ctrl+D"),
            new("Next / previous tab", "Ctrl+Tab / Ctrl+Shift+Tab"),
            new("Close tab", "Ctrl+W / Ctrl+F4"),
            new("Reopen closed tab", "Ctrl+Shift+T"),
            new("Command palette", "Ctrl+K"),
            new("Keyboard shortcuts", "F1"),
        ]),
        new("Pages (thumbnail sidebar)",
        [
            new("Select pages", "Click / Ctrl / Shift"),
            new("Reorder pages", "Drag"),
            new("Copy / cut pages", "Ctrl+C / Ctrl+X"),
            new("Paste pages (works across tabs)", "Ctrl+V"),
            new("Delete pages", "Delete"),
            new("Undo / redo", "Ctrl+Z / Ctrl+Y"),
        ]),
        new("Vim keys (Settings toggle)",
        [
            new("Scroll", "j / k / h / l"),
            new("First / last page", "gg / G"),
            new("Next match or page / previous page", "n / p"),
        ]),
    ];
}
