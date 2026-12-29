using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace Rune.Controls;

/// <summary>One executable entry in the command palette.</summary>
public sealed record PaletteCommand(string Label, string Shortcut, Action Execute)
{
    public override string ToString() => Shortcut.Length == 0 ? Label : $"{Label}, {Shortcut}";
    public string Group => Label switch
    {
        "Automatic zoom" or "Fit width" or "Fit page" or "Actual size" or "Zoom in" or "Zoom out" or "Rotate clockwise" or "Rotate counterclockwise"
            or "Single page" or "Two pages" or "Two pages with separate cover" or "Toggle continuous scrolling"
            or "Toggle full screen" or "Toggle night mode" or "Toggle sidebar" or "Presentation mode" => "View",
        "Next page" or "Previous page" or "First page" or "Last page" or "Find in document"
            or "Bookmark this page" or "Hand tool" or "Select text tool" => "Reading",
        "Underline selection" or "Strike out selection" or "Highlight selection" or "Undo" or "Redo"
            or "Draw (toggle pen)" or "Toggle sticky note" or "Toggle highlighter" or "Type on the page"
            or "Place a picture…" or "Place a signature…" or "Eraser tool" => "Editing",
        _ when Label.StartsWith("Open recent:") => "Recent files",
        _ => "File and tools"
    };
    private string? TemplateKey => Label switch
    {
        "Fit page" => "FitPageGlyph",
        "Fit width" => "FitWidthGlyph",
        "Rotate clockwise" => "RotateRightGlyph",
        "Rotate counterclockwise" => "RotateLeftGlyph",
        "Toggle sidebar" => "SidebarGlyph",
        "Toggle night mode" => "NightGlyph",
        "Two pages" or "Two pages with separate cover" => "LayoutGlyph",
        "Draw (toggle pen)" => "PenGlyph",
        "Toggle highlighter" or "Highlight selection" => "HighlighterGlyph",
        "Toggle sticky note" => "NoteGlyph",
        "Type on the page" => "TextGlyph",
        "Place a picture…" => "ImageGlyph",
        "Place a signature…" => "SignGlyph",
        "Eraser tool" => "EraserGlyph",
        "Find in document" => "FindGlyph",
        "Zoom in" => "ZoomInGlyph",
        "Zoom out" => "ZoomOutGlyph",
        "Bookmark this page" => "BookmarksGlyph",
        _ => null
    };
    public DataTemplate? IconTemplate => TemplateKey is { } key ? (DataTemplate)Application.Current.Resources[key] : null;
    public Visibility VectorVisibility => TemplateKey is null ? Visibility.Collapsed : Visibility.Visible;
    public Visibility FontVisibility => TemplateKey is null ? Visibility.Visible : Visibility.Collapsed;
    public string Glyph => Label switch
    {
        "Settings" => "\uE713",
        "Undo" => "\uE7A7", "Redo" => "\uE7A6", "Next page" => "\uE72A", "Previous page" => "\uE72B",
        _ => Group switch { "View" => "\uE890", "Editing" => "\uE70F", "Reading" => "\uE736", _ => "\uE8A5" }
    };
    public Visibility HeaderVisibility { get; init; } = Visibility.Collapsed;
    public Visibility ShortcutVisibility => Shortcut.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
}

/// <summary>
/// Sumatra-style Ctrl+K command palette: type-to-filter command list with a
/// dynamic "Go to page N" entry when the query is a number. The host supplies
/// a fresh command list on every <see cref="Show"/> so enablement is current.
/// </summary>
public sealed partial class CommandPalette : UserControl
{
    private IReadOnlyList<PaletteCommand> _commands = [];
    private Func<int, PaletteCommand?>? _goToPageFactory;

    public bool IsOpen => Visibility == Visibility.Visible;

    public event Action? Dismiss;
    public CommandPalette() => InitializeComponent();

    /// <param name="goToPageFactory">Builds a "Go to page N" command for numeric queries; null disables.</param>
    public void Show(IReadOnlyList<PaletteCommand> commands, Func<int, PaletteCommand?>? goToPageFactory)
    {
        _commands = commands;
        _goToPageFactory = goToPageFactory;

        Visibility = Visibility.Visible;
        Filter("");

    }

    public void Hide()
    {
        Visibility = Visibility.Collapsed;
        // Commands capture the active viewer. Do not retain a closed tab.
        _commands = [];
        _goToPageFactory = null;
        Results.ItemsSource = null;
    }

    public void Filter(string query)
    {
        query = query.Trim();

        var matches = new List<PaletteCommand>();
        if (query.Length > 0 && int.TryParse(query, out int page) && _goToPageFactory?.Invoke(page) is { } goTo)
        {
            matches.Add(goTo);
        }

        // Rank: prefix matches first, then substring, then in-order subsequence.
        matches.AddRange(_commands
            .Select(c => (Command: c, Rank: RankMatch(c.Label, query)))
            .Where(x => x.Rank >= 0)
            .OrderBy(x => x.Rank)
            .ThenBy(x => x.Command.Label, StringComparer.OrdinalIgnoreCase)
            .Select(x => x.Command)
            .GroupBy(command => command.Group)
            .SelectMany(group => group.Select((command, i) => command with
            {
                HeaderVisibility = i == 0 ? Visibility.Visible : Visibility.Collapsed
            })));
        Empty.Visibility = matches.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        Results.ItemsSource = matches;
        if (matches.Count > 0)
        {
            Results.SelectedIndex = 0;
        }
    }

    private static int RankMatch(string label, string query)
    {
        if (query.Length == 0)
        {
            return 2;
        }
        if (label.StartsWith(query, StringComparison.OrdinalIgnoreCase))
        {
            return 0;
        }
        if (label.Contains(query, StringComparison.OrdinalIgnoreCase))
        {
            return 1;
        }

        int qi = 0;
        foreach (char c in label)
        {
            if (qi < query.Length && char.ToLowerInvariant(c) == char.ToLowerInvariant(query[qi]))
            {
                qi++;
            }
        }
        return qi == query.Length ? 3 : -1;
    }

    public void HandleKey(KeyRoutedEventArgs e)
    {
        switch (e.Key)
        {
            case VirtualKey.Escape:
                Dismiss?.Invoke();
                e.Handled = true;
                break;

            case VirtualKey.Enter:
                RunSelected();
                e.Handled = true;
                break;

            case VirtualKey.Down:
            case VirtualKey.Up:
                int count = (Results.ItemsSource as List<PaletteCommand>)?.Count ?? 0;
                if (count > 0)
                {
                    int delta = e.Key == VirtualKey.Down ? 1 : -1;
                    Results.SelectedIndex = ((Results.SelectedIndex + delta) % count + count) % count;
                    Results.ScrollIntoView(Results.SelectedItem);
                }
                e.Handled = true;
                break;
        }
    }

    private void Results_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is PaletteCommand command)
        {
            Dismiss?.Invoke();
            command.Execute();
        }
    }

    private void RunSelected()
    {
        if (Results.SelectedItem is PaletteCommand command)
        {
            Dismiss?.Invoke();
            command.Execute();
        }
    }
}
