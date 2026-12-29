using static Rune.ReadingShortcuts;

namespace Rune.Tests;

public class ReadingShortcutTests
{
    [Theory]
    [InlineData(-1, 0, false, -1)]
    [InlineData(-1, 3, true, 2)]
    [InlineData(0, 1, true, 0)]
    [InlineData(2, 3, false, 0)]
    [InlineData(0, 3, true, 2)]
    [InlineData(2, 4, true, 1)]
    public void TabTraversalWraps(int index, int count, bool previous, int expected)
        => Assert.Equal(expected, AdjacentTab(index, count, previous));

    [Fact]
    public void PresentationChordGoesToLeftAlignOnlyInTextEditor()
    {
        Assert.Equal(Target.Document, Route(false, false, false, true, false, false));
        Assert.Equal(Target.TextBox, Route(true, false, true, true, false, false));
        Assert.Equal(Target.Control, Route(false, true, true, true, false, false));
        Assert.Equal(Target.Control, Route(false, false, true, true, false, false));
    }

    [Fact]
    public void EditingChordsNeverReachDocumentUndoOrClipboardWhileTyping()
    {
        Assert.Equal(Target.Control, Route(false, false, true, false, false, true));
        Assert.Equal(Target.Control, Route(false, true, false, false, false, true));
        Assert.Equal(Target.Control, Route(true, false, false, false, false, true));
        Assert.Equal(Target.Document, Route(false, false, false, false, false, true));
        Assert.Equal(Target.Form, Route(false, true, true, true, true, false));
    }
}
