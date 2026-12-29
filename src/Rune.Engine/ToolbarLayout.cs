namespace Rune.Engine;

/// <summary>Single-row reader layout. The gap excludes the normal reader controls.</summary>
public enum ToolbarLayout { Full, QuickTools, Menu, CompactReader, MinimalReader }

public static class ToolbarFit
{
    public static ToolbarLayout Choose(double gap, double button, double spacing)
    {
        if (gap >= 7 * button + 6 * spacing) return ToolbarLayout.Full;
        if (gap >= 4 * button + 3 * spacing) return ToolbarLayout.QuickTools;
        if (gap >= button) return ToolbarLayout.Menu;
        // Move fit and rotate into the menu before folding the other reader actions.
        return gap + 4 * button >= button ? ToolbarLayout.CompactReader : ToolbarLayout.MinimalReader;
    }
}
