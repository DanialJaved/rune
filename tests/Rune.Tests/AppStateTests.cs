using Rune.Engine;
using Rune.Services;

namespace Rune.Tests;

public class AppStateTests
{
    [Fact]
    public void WeeklyReminderWaitsSevenDaysAndRespectsOptOut()
    {
        var settings = new AppSettings();
        var start = settings.SupportIntervalStartUtc;
        Assert.False(settings.TryShowSupportReminder(start));
        Assert.False(settings.TryShowSupportReminder(start.AddDays(7).AddSeconds(-1)));
        Assert.True(settings.TryShowSupportReminder(start.AddDays(7)));
        Assert.False(settings.TryShowSupportReminder(start.AddDays(9)));
        Assert.True(settings.TryShowSupportReminder(start.AddDays(14)));
        settings.WeeklySupportReminder = false;
        Assert.False(settings.TryShowSupportReminder(start.AddYears(1)));
    }

    [Fact]
    public void Remember_MovesFileToTopAndUpdatesPosition()
    {
        var state = new AppState();
        state.Remember(@"C:\a.pdf", "a.pdf", 1, 1.0, 0, 0.0);
        state.Remember(@"C:\b.pdf", "b.pdf", 2, 1.0, 0, 0.0);

        // Re-opening a.pdf should move it to the front and record its new page.
        state.Remember(@"C:\a.pdf", "a.pdf", 5, 1.5, 1, 0.42);

        Assert.Equal(2, state.Recents.Count);
        Assert.Equal(@"C:\a.pdf", state.Recents[0].Path);
        Assert.Equal(5, state.Recents[0].PageIndex);
        Assert.Equal(1.5, state.Recents[0].Zoom);
        Assert.Equal(1, state.Recents[0].Rotation);
        Assert.Equal(0.42, state.Recents[0].ScrollFraction);
    }

    [Fact]
    public void Remember_IsCaseInsensitiveOnPath()
    {
        var state = new AppState();
        state.Remember(@"C:\Docs\File.pdf", "File.pdf", 1, 1.0, 0, 0.0);
        state.Remember(@"c:\docs\file.pdf", "file.pdf", 3, 1.0, 0, 0.0);

        Assert.Single(state.Recents);
        Assert.Equal(3, state.Recents[0].PageIndex);
    }

    [Fact]
    public void Remember_CapsRecentsAtMax()
    {
        var state = new AppState();
        for (int i = 0; i < AppState.MaxRecents + 15; i++)
        {
            state.Remember($@"C:\file{i}.pdf", $"file{i}.pdf", 0, 1.0, 0, 0.0);
        }

        Assert.Equal(AppState.MaxRecents, state.Recents.Count);
        // Most recent insert is at the top.
        Assert.Equal($@"C:\file{AppState.MaxRecents + 14}.pdf", state.Recents[0].Path);
    }

    [Fact]
    public void FindRecent_ReturnsMatchOrNull()
    {
        var state = new AppState();
        state.Remember(@"C:\x.pdf", "x.pdf", 7, 2.0, 0, 0.1);

        Assert.Equal(7, state.FindRecent(@"C:\X.PDF")?.PageIndex);
        Assert.Null(state.FindRecent(@"C:\missing.pdf"));
    }

    [Fact]
    public void SaveThenLoad_RoundTripsStateThroughDisk()
    {
        string dir = Path.Combine(Path.GetTempPath(), "rune-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new AppStateStore(dir);
            var state = new AppState();
            state.Remember(@"C:\doc.pdf", "doc.pdf", 12, 1.25, 2, 0.33, ReadingLayout.FacingWithCover, paged: true);
            state.Session = new SessionState { OpenPaths = [@"C:\doc.pdf"], ActiveIndex = 0 };
            Assert.False(state.Settings.KeepAwakeWhileReading);
            state.Settings.KeepAwakeWhileReading = true;
            store.Save(state);

            var reloaded = new AppStateStore(dir).Load();
            Assert.Equal(ReadingLayout.FacingWithCover, reloaded.Recents[0].LayoutMode);
            Assert.True(reloaded.Recents[0].Paged);

            Assert.True(reloaded.Settings.KeepAwakeWhileReading);
            Assert.Single(reloaded.Recents);
            Assert.Equal(12, reloaded.Recents[0].PageIndex);
            Assert.Equal(1.25, reloaded.Recents[0].Zoom);
            Assert.Equal(2, reloaded.Recents[0].Rotation);
            Assert.Equal([@"C:\doc.pdf"], reloaded.Session.OpenPaths);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void WindowPlacement_RoundTripsNormalBoundsAndMaximizedState()
    {
        string dir = Path.Combine(Path.GetTempPath(), "rune-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var placement = new WindowPlacementState(-1500, 100, 1200, 900, true);
            var store = new AppStateStore(dir);
            store.Save(new AppState { WindowPlacement = placement });

            Assert.Equal(placement, store.Load().WindowPlacement);
            Assert.Equal(placement, placement.FitToWorkArea(-1920, 0, 1920, 1080));
            Assert.Equal(new WindowPlacementState(0, 100, 1200, 800, true),
                placement.FitToWorkArea(0, 100, 1600, 800));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void WindowPlacement_AbsoluteAndRelativeMonitorWorkAreasResolveToScreenCoordinates()
    {
        Assert.Equal((2580, 0), WindowPlacementState.ScreenWorkAreaOrigin(
            2560, 0, 1600, 1200, 2580, 0, 1580, 1152));
        Assert.Equal((2580, 0), WindowPlacementState.ScreenWorkAreaOrigin(
            2560, 0, 1600, 1200, 20, 0, 1580, 1152));
        Assert.Equal((-1920, 40), WindowPlacementState.ScreenWorkAreaOrigin(
            -1920, 0, 1920, 1080, -1920, 40, 1920, 1040));
        Assert.Equal((-1920, 40), WindowPlacementState.ScreenWorkAreaOrigin(
            -1920, 0, 1920, 1080, 0, 40, 1920, 1040));
    }

    [Fact]
    public void WindowPlacement_ClampsOffscreenAndOversizedBoundsToAvailableDisplay()
    {
        var placement = new WindowPlacementState(3100, -600, 2400, 1300, false);
        Assert.Equal(new WindowPlacementState(100, 50, 1800, 960, false),
            placement.FitToWorkArea(100, 50, 1800, 960));
        Assert.False(new WindowPlacementState(0, 0, 0, 800, false).IsValid);
        Assert.Null(new AppState().WindowPlacement);
    }

    [Fact]
    public void Load_CorruptFile_ReturnsFreshState()
    {
        string dir = Path.Combine(Path.GetTempPath(), "rune-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "state.json"), "{ this is not valid json ]");
            var state = new AppStateStore(dir).Load();
            Assert.Empty(state.Recents); // never throws; starts fresh
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    /// <summary>
    /// Stands in for the migration deliberately not written: a value type with a
    /// property initializer keeps its default when the key is absent, because
    /// System.Text.Json only overwrites properties the file actually carries. If
    /// this ever fails, every settings bool added since needs a MigrateToolStyles
    /// entry after all.
    /// </summary>
    [Fact]
    public void SignatureRemoveBackground_DefaultsWhenAbsentFromAnOlderStateFile()
    {
        string dir = Path.Combine(Path.GetTempPath(), "rune-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(
                Path.Combine(dir, "state.json"),
                """{"Settings":{"Theme":"Dark","SignatureWidthPt":200}}""");

            var state = new AppStateStore(dir).Load();

            Assert.True(state.Settings.SignatureRemoveBackground);
            Assert.True(state.Settings.OpenExternalFilesInTabs);
            Assert.Equal("Dark", state.Settings.Theme); // the file's own keys still win
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void ForgetRecent_AlsoDropsItFromTheRestoreSession()
    {
        var state = new AppState();
        state.Remember(@"C:\docs\keep.pdf", "keep", 0, 1, 0, 0);
        state.Remember(@"C:\docs\forget.pdf", "forget", 0, 1, 0, 0);
        state.Session.OpenPaths.AddRange([@"C:\docs\keep.pdf", @"C:\docs\forget.pdf"]);

        Assert.True(state.ForgetRecent(@"C:\docs\forget.pdf"));

        // Leaving it in the session would reopen it as a tab on next launch —
        // which is exactly the file the user asked to be forgotten.
        Assert.DoesNotContain(@"C:\docs\forget.pdf", state.Session.OpenPaths);
        Assert.Null(state.FindRecent(@"C:\docs\forget.pdf"));
        Assert.NotNull(state.FindRecent(@"C:\docs\keep.pdf"));
    }

    [Fact]
    public void ForgetRecent_MatchesPathsCaseInsensitively()
    {
        var state = new AppState();
        state.Remember(@"C:\docs\Report.pdf", "Report", 0, 1, 0, 0);

        // Windows paths are case-insensitive; recents must not keep a duplicate
        // alive just because the casing differs.
        Assert.True(state.ForgetRecent(@"c:\DOCS\report.PDF"));
        Assert.Empty(state.Recents);
    }

    [Fact]
    public void ForgetRecent_DiscardsBookmarks_UnlikeEviction()
    {
        var state = new AppState();
        state.Remember(@"C:\docs\book.pdf", "book", 0, 1, 0, 0);
        state.FindRecent(@"C:\docs\book.pdf")!.Bookmarks.Add(new BookmarkEntry { Name = "Chapter 2", PageIndex = 40 });

        state.ForgetRecent(@"C:\docs\book.pdf");

        // Eviction deliberately preserves bookmarked entries; an explicit
        // "forget this" must not, or the file stays on record after the user
        // asked for it to be gone.
        Assert.Empty(state.Recents);
    }

    [Fact]
    public void ForgetAllRecents_ClearsRecentsAndSession()
    {
        var state = new AppState();
        state.Remember(@"C:\a.pdf", "a", 0, 1, 0, 0);
        state.Remember(@"C:\b.pdf", "b", 0, 1, 0, 0);
        state.Session.OpenPaths.Add(@"C:\a.pdf");

        state.ForgetAllRecents();

        Assert.Empty(state.Recents);
        Assert.Empty(state.Session.OpenPaths);
    }
}
