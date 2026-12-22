namespace Rune;

// Keep routing independent of WinUI so the focus rules can be tested directly.
internal static class ReadingShortcuts
{
    internal static int AdjacentTab(int index, int count, bool previous)
        => count <= 0 ? -1 : index < 0 ? (previous ? count - 1 : 0)
            : (index + (previous ? count - 1 : 1)) % count;

    internal enum Target { Control, TextBox, Form, Document }

    internal static Target Route(bool editing, bool form, bool inputFocused,
        bool textAction, bool formAction, bool protectInput)
    {
        if (editing && textAction) return Target.TextBox;
        if (form && formAction) return Target.Form;
        if ((editing || form || inputFocused) && (protectInput || textAction || formAction))
            return Target.Control;
        return Target.Document;
    }
}
