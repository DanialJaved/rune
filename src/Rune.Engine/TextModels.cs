namespace Rune.Engine;

/// <summary>
/// A rectangle over page text, in page points with a top-left origin — the
/// same convention as <see cref="PdfLink"/>, so multiplying by zoom yields a
/// layout-space rectangle for drawing selection/search highlights.
/// </summary>
public readonly record struct TextRect(double X, double Y, double Width, double Height);

/// <summary>A single occurrence of a search term on a page.</summary>
public sealed record SearchHit(int PageIndex, int CharIndex, int Length, IReadOnlyList<TextRect> Rects)
{
    public string Excerpt { get; init; } = "";
    private int MatchOffset { get; init; }

    // Break snippets at word boundaries without losing which occurrence was found.
    internal SearchHit WithContext(string text, int offset, bool more)
    {
        int start = Math.Clamp(offset, 0, text.Length);
        int end = start + Math.Clamp(Length, 0, text.Length - start);
        string before = text[..start];
        string after = text[end..];
        bool earlier = CharIndex > offset;
        if (earlier)
        {
            int boundary = before.IndexOf(' ');
            if (boundary >= 0) before = before[boundary..];
        }
        if (more)
        {
            int boundary = after.LastIndexOf(' ');
            if (boundary >= 0) after = after[..boundary];
        }
        before = (earlier ? "…" : "") + before.TrimStart();
        after = after.TrimEnd() + (more ? "…" : "");
        return this with { Excerpt = before + text[start..end] + after, MatchOffset = before.Length };
    }

    public string PageLabel => $"Page {PageIndex + 1}";
    private int Start => Math.Clamp(MatchOffset, 0, Excerpt.Length);
    private int End => Start + Math.Clamp(Length, 0, Excerpt.Length - Start);
    public string Before => Excerpt[..Start];
    public string Match => Excerpt[Start..End];
    public string After => Excerpt[End..];
    public string DisplayText => $"Page {PageIndex + 1}    {Excerpt}";
}

/// <summary>The result of a text selection: the covered char range, its text, and its rectangles.</summary>
public sealed record TextSelection(int PageIndex, int Start, int Count, string Text, IReadOnlyList<TextRect> Rects);
