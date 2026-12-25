using Rune.Engine;
using Rune.Services;

namespace Rune.Tests;

public sealed class ReaderSafetyTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("rune-save-");
    private string Target => Path.Combine(_folder.FullName, "destination.pdf");
    public void Dispose() => _folder.Delete(recursive: true);

    [Fact]
    public void PartialWriteDoesNotReplaceDestination()
    {
        File.WriteAllText(Target, "original");
        Assert.Throws<IOException>(() => StagedFile.Write(Target, stream =>
        {
            stream.WriteByte(42);
            throw new IOException("Simulated full disk");
        }));
        Assert.Equal("original", File.ReadAllText(Target));
        Assert.Single(_folder.GetFiles());
    }

    [Fact]
    public void LockedDestinationSurvivesFailedSaveAs()
    {
        if (!OperatingSystem.IsWindows()) return;
        File.WriteAllText(Target, "original");
        using var doc = PdfDocument.Open(PixelAssert.CorpusPath("hello.pdf"));
        using (File.OpenRead(Target))
            Assert.True(Record.Exception(() => doc.SaveAs(Target)) is IOException or UnauthorizedAccessException);
        Assert.Equal("original", File.ReadAllText(Target));
        Assert.Single(_folder.GetFiles());
        doc.SaveAs(Target);
        using var copy = PdfDocument.Open(Target);
        Assert.Equal(doc.PageCount, copy.PageCount);
    }

    [Fact]
    public void FlattenedCopyLeavesEditableOriginalAndNoTemporaryFiles()
    {
        using var doc = PdfDocument.Open(PixelAssert.CorpusPath("hello.pdf"));
        File.WriteAllText(Target, "original");
        Assert.Equal(0, doc.SaveFlattenedCopy(Target).Changed);
        Assert.Equal("original", File.ReadAllText(Target));
        doc.AddInk(0, [(60, 400), (200, 405), (340, 402)], 226, 34, 34, 255, 4f);
        var report = doc.SaveFlattenedCopy(Target);
        Assert.Equal(1, report.Changed);
        Assert.Empty(report.FailedPages);
        Assert.Single(doc.GetAnnotations(0));
        Assert.True(doc.IsDirty);
        Assert.Single(_folder.GetFiles());
        using var copy = PdfDocument.Open(Target);
        Assert.Empty(copy.GetAnnotations(0));
        int original = PixelAssert.CountNonWhite(doc.RenderPage(0, 1));
        int flattened = PixelAssert.CountNonWhite(copy.RenderPage(0, 1));
        Assert.True(flattened > original * 0.9, $"Ink lost after flatten: {original} -> {flattened}");
    }

    [Fact]
    public void HandIsDefaultOnUpgradeAndSelectPersists()
    {
        var store = new AppStateStore(_folder.FullName);
        var state = store.Load();
        Assert.True(state.Settings.UseHandToolByDefault);
        Assert.True(System.Text.Json.JsonSerializer.Deserialize<AppSettings>("{}")!.UseHandToolByDefault);
        state.Settings.UseHandToolByDefault = false;
        store.Save(state);
        Assert.False(store.Load().Settings.UseHandToolByDefault);
    }

    [Fact]
    public void LocateAndClearHistoryCanPreserveBookmarks()
    {
        var store = new AppStateStore(_folder.FullName);
        var state = store.Load();
        state.Remember("missing.pdf", "missing.pdf", 4, 1.5, 0, 0.4);
        state.Recents[0].Bookmarks.Add(new BookmarkEntry { Name = "Resume", PageIndex = 4 });
        state.Session.OpenPaths.Add("missing.pdf");
        Assert.True(state.RelocateRecent("missing.pdf", Target));
        Assert.Equal(Target, state.Session.OpenPaths[0]);
        Assert.Equal(4, state.FindRecent(Target)!.PageIndex);
        state.ForgetAllRecents(keepBookmarks: true);
        store.Save(state);
        state = store.Load();
        Assert.Empty(state.Session.OpenPaths);
        Assert.Empty(state.Recents);
        Assert.Equal("Resume", state.BookmarksFor(Target.ToUpperInvariant()).Single().Name);
        state.Remember(Target, "destination.pdf", 0, 1, 0, 0);
        Assert.Empty(state.SavedBookmarks);
        Assert.Single(state.Recents[0].Bookmarks);
        state.ForgetAllRecents();
        Assert.Empty(state.BookmarksFor(Target));
    }
}
