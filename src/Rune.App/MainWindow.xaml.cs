using Rune.Controls;
using Rune.Engine;
using Rune.Services;
using Rune.Styles;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;
using Windows.UI;

namespace Rune;

public sealed partial class MainWindow : Window
{
    // tools/capture-demo.ps1 points this at a throwaway directory through
    // RUNE_STATE_DIR, so a recording cannot pick up the user's own recents,
    // theme or session and paint their filenames into every frame. Unset in
    // normal use, and AppStateStore already treats null as %LOCALAPPDATA%\Rune,
    // so nothing changes for anyone not running the harness.
    private static readonly string? StateDirOverride =
        Environment.GetEnvironmentVariable("RUNE_STATE_DIR") is { Length: > 0 } dir ? dir : null;

    private readonly AppStateStore _store = new(StateDirOverride);
    private readonly AppState _state;
    private readonly Dictionary<DocumentView, RecentFile?> _pendingRestore = [];
    private readonly List<string> _closedTabs = [];
    private bool _readingFullScreen;

    private PdfViewer? _activeViewer;
    private bool _suppressPageBox;
    private bool _restoringSession;

    // Find-in-document state.
    private CancellationTokenSource? _searchCts;
    private readonly System.Collections.ObjectModel.ObservableCollection<SearchHit> _searchHits = [];
    private int _activeHitIndex = -1;

    private PrintService? _printService;
    private ShareService? _shareService;
    private DateTime _lastGPress = DateTime.MinValue; // vim "gg" sequence

    public MainWindow() : this(null) { }

    private MainWindow(AppState? sharedState)
    {
        InitializeComponent();

        // Chrome-style: the tab strip is the title bar; its footer is the
        // drag region, kept clear of the system caption buttons.
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleBarDragArea);
        SizeChanged += (_, _) => UpdateCaptionClearance();

        _state = sharedState ?? _store.Load();
        WindowsById.Add(AppWindow.Id, this);
        Activated += (_, e) =>
        {
            if (e.WindowActivationState != WindowActivationState.Deactivated) App.MainWindow = this;
        };
        TipLink.NavigateUri = HomeSupportLink.NavigateUri = SupportUri;
        TipLink.Click += (_, _) => SupportReminder.IsOpen = false;
        ApplyTheme(_state.Settings.Theme);
        NightButton.IsChecked = _state.Settings.NightMode;
        if (sharedState is not null)
        {
            _placementReady = true;
            CaptureWindowPlacement(); // a detached window gets native default placement
        }
        UpdateTabEdgeHitArea();

        // With the theme set to "System", flipping Windows' theme changes
        // ActualTheme without going through ApplyTheme — the caption buttons
        // have to be re-coloured or they keep the old glyph colour.
        ((FrameworkElement)Content).ActualThemeChanged += (s, _) => ApplyThemeToChrome(s.ActualTheme);

        RegisterAccelerators();
        PageBox.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler(PageBox_KeyDown), handledEventsToo: true);
        ((UIElement)Content).KeyDown += Content_KeyDown;
        // Tunneling handler: navigation keys must reach the document even when
        // focus sits on the tab strip or a toolbar button (those controls eat
        // arrow keys in the bubbling phase for their own focus movement).
        ((UIElement)Content).PreviewKeyDown += Content_PreviewKeyDown;
        // The pen panel is built lazily on first use (BuildInkFlyout).

        // handledEventsToo, because TabViewItem marks the press handled for its
        // own selection before it would ever bubble to the TabView. Declaring
        // this in XAML silently never fires.
        Tabs.AddHandler(UIElement.PointerPressedEvent,
            new PointerEventHandler(Tabs_PointerPressed), handledEventsToo: true);

        if (sharedState is null) Activated += MainWindow_FirstActivated;
        else _startupComplete = true;
        Closed += MainWindow_Closed;
        AppWindow.Closing += AppWindow_Closing;
        VisibilityChanged += (_, _) => UpdateReadingPower();
        AppWindow.Changed += (_, e) =>
        {
            if (_closed) return;
            CaptureWindowPlacement();
            UpdateTabEdgeHitArea();
            if (e.DidPresenterChange || e.DidVisibilityChange || e.DidSizeChange) UpdateReadingPower();
        };
    }

    private bool _closeApproved;

    private async void AppWindow_Closing(Microsoft.UI.Windowing.AppWindow sender, Microsoft.UI.Windowing.AppWindowClosingEventArgs args)
    {
        try
        {
            CaptureWindowPlacement();
            if (_closeApproved || AllDocumentViews().All(v => !v.IsDirty && !v.Viewer.HasPendingText))
            {
                return;
            }

            args.Cancel = true; // must be set before any await
            if (await EnsureSafeToCloseAsync())
            {
                _closeApproved = true;
                Close();
            }
        }
        catch (Exception ex)
        {
            // async void: an escape here would kill the app mid-close.
            ErrorLog.Default.Write("AppWindow_Closing", ex);
            ShowError($"Couldn't close cleanly: {ex.Message}");
        }
    }

    /// <summary>
    /// Prompts for unsaved documents and saves them if asked. Returns false when
    /// the user cancelled or a save failed — i.e. it is NOT safe to close.
    /// Shared by window close and the self-update path (which also ends in Close).
    /// </summary>
    private async Task<bool> EnsureSafeToCloseAsync()
    {
        foreach (var tab in Tabs.TabItems.OfType<TabViewItem>().ToArray())
        {
            if (tab.Tag is DocumentView open && open.Viewer.HasPendingText && !await open.Viewer.CommitTextAsync())
            {
                Tabs.SelectedItem = tab;
                _showHome = false;
                UpdateStartPageVisibility();
                return false;
            }
        }
        var dirty = AllDocumentViews().Where(v => v.IsDirty).ToList();
        if (dirty.Count == 0)
        {
            return true;
        }

        var choice = await PromptSaveChangesAsync(
            dirty.Count == 1 ? dirty[0].DisplayName : $"{dirty.Count} documents");
        if (choice is null)
        {
            return false; // cancelled
        }
        if (choice == true)
        {
            foreach (var view in dirty)
            {
                try
                {
                    await view.SaveInPlaceAsync();
                }
                catch (Exception ex)
                {
                    ReportSaveFailure(view, ex);
                    return false;
                }
            }
        }
        return true;
    }

    private void ApplyTheme(string theme)
    {
        var root = (FrameworkElement)Content;
        root.RequestedTheme = theme switch
        {
            "Light" => ElementTheme.Light,
            "Dark" => ElementTheme.Dark,
            _ => ElementTheme.Default,
        };
        ApplyThemeToChrome(root.ActualTheme);
    }

    /// <summary>
    /// Colours the window's caption buttons to match the app's theme.
    ///
    /// Without this they follow the OS: because the theme is set on
    /// <c>Window.Content</c> rather than <c>Application.RequestedTheme</c>,
    /// choosing Dark inside Rune on a light-mode Windows leaves black glyphs
    /// on Rune's dark title bar (and vice versa). It is the most visible
    /// cross-theme inconsistency in the app.
    /// </summary>
    private void ApplyThemeToChrome(ElementTheme resolved)
    {
        // ElementTheme.Default means "follow the app", so resolve it here
        // rather than leaving the caption buttons on a different axis.
        bool dark = resolved == ElementTheme.Default
            ? Application.Current.RequestedTheme == ApplicationTheme.Dark
            : resolved == ElementTheme.Dark;

        var titleBar = AppWindow.TitleBar;

        // MUST stay transparent: an opaque button background paints over the
        // Mica backdrop behind the tab strip.
        titleBar.ButtonBackgroundColor = Colors.Transparent;
        titleBar.ButtonInactiveBackgroundColor = Colors.Transparent;

        titleBar.ButtonForegroundColor = RuneColors.CaptionForeground(dark);
        titleBar.ButtonInactiveForegroundColor = RuneColors.CaptionInactiveForeground(dark);
        titleBar.ButtonHoverForegroundColor = RuneColors.CaptionForeground(dark);
        titleBar.ButtonPressedForegroundColor = RuneColors.CaptionForeground(dark);
        titleBar.ButtonHoverBackgroundColor = RuneColors.CaptionHoverBackground(dark);
        titleBar.ButtonPressedBackgroundColor = RuneColors.CaptionPressedBackground(dark);
    }

    private void UpdateCaptionClearance()
    {
        // Reserve room so tabs and the drag area never slide under the
        // minimize/maximize/close buttons. RightInset is in physical pixels.
        double scale = Content.XamlRoot?.RasterizationScale ?? 1.0;
        double inset = AppWindow.TitleBar.RightInset / scale;
        TitleBarDragArea.MinWidth = Math.Max(48, inset + 48);
        UpdateTabEdgeHitArea();
    }

    // ---------------------------------------------------------------- lifecycle

    private bool _sessionRestored;

    private async void MainWindow_FirstActivated(object sender, WindowActivatedEventArgs e)
    {
        if (_sessionRestored)
        {
            return;
        }
        _sessionRestored = true;
        CaptureWindowPlacement();
        try
        {
            await RestoreSessionAsync();
            _startupComplete = true;
            DispatcherQueue.TryEnqueue(MaybeShowSupportReminder);
#if RUNE_BENCHMARK
            if (StateDirOverride is not null) await BenchmarkAsync(StateDirOverride);
#endif
        }
        catch (Exception ex)
        {
            // async void: this is the app's most dangerous one — an escape here
            // kills the process during startup.
            ErrorLog.Default.Write("FirstActivated", ex);
            ShowError($"Startup problem: {ex.Message}");
        }
    }

    /// <summary>
    /// A file activation opens its own documents, not the previous session.
    /// The caller sets this before Activate; a bare launch may restore tabs.
    /// </summary>
    internal bool RestoreSessionOnStartup { get; set; } = true;

    private async Task RestoreSessionAsync()
    {
        if (!RestoreSessionOnStartup)
        {
            return; // the requested file will establish the tab/home state
        }
        if (!_state.Settings.RestoreSession)
        {
            UpdateStartPageVisibility();
            return;
        }

        _restoringSession = true;
        var paths = _state.Session.OpenPaths.Where(File.Exists).ToList();
        foreach (var path in paths)
        {
            AddTab(path, _state.FindRecent(path), select: false);
        }

        if (Tabs.TabItems.Count > 0)
        {
            int active = Math.Clamp(_state.Session.ActiveIndex, 0, Tabs.TabItems.Count - 1);
            Tabs.SelectedIndex = active;
        }
        _restoringSession = false;

        UpdateStartPageVisibility();
        if (Tabs.SelectedItem is TabViewItem item && item.Tag is DocumentView view)
        {
            await LoadTabAsync(view);
        }
    }

    private void MainWindow_Closed(object sender, WindowEventArgs e)
    {
        _closed = true;
        WindowsById.Remove(AppWindow.Id);
        if (App.MainWindow == this) App.MainWindow = WindowsById.Values.FirstOrDefault();
        _searchCts?.Cancel();
        _presentationPower.Dispose();
        // Persist each open document's position, then the session itself.
        var openPaths = new List<string>();
        foreach (var obj in Tabs.TabItems)
        {
            if (obj is TabViewItem { Tag: DocumentView view })
            {
                openPaths.Add(view.FilePath);
                CaptureState(view);
                view.Close();
            }
        }
        foreach (var other in WindowsById.Values) openPaths.AddRange(other.AllDocumentViews().Select(v => v.FilePath));
        _state.Session = new SessionState
        {
            OpenPaths = openPaths,
            ActiveIndex = Math.Max(0, Tabs.SelectedIndex),
        };
        if (_windowPlacement is { IsValid: true } placement)
        {
            _state.WindowPlacement = placement;
        }
        _store.Save(_state);
        _thumbnails.Dispose(); // stops the homepage cache's PDFium thread
    }

    private void CaptureState(DocumentView view)
    {
        if (!view.IsDocumentLoaded || view.LoadError is not null)
        {
            return;
        }
        var viewer = view.Viewer;
        _state.Remember(view.FilePath, view.DisplayName,
            viewer.CurrentPage, viewer.Zoom, viewer.ViewRotation, viewer.ScrollFraction, viewer.LayoutMode, viewer.Paged);
        // The open view owns the truth about bookmarks while it lives.
        if (_state.FindRecent(view.FilePath) is { } entry)
        {
            entry.Bookmarks = view.GetBookmarks();
        }
    }

    // ---------------------------------------------------------------- tabs

    private static readonly Dictionary<WindowId, MainWindow> WindowsById = [];

    private void BindView(DocumentView view)
    {
        view.Owner = this;
        view.Viewer.MiddleMouseDragScroll = _state.Settings.MiddleMouseDragScroll;
        view.Viewer.LinkActivated += Viewer_LinkActivated;
        view.Viewer.NoteRequested += Viewer_NoteRequested;
        view.Viewer.FormAppearanceRequested += Viewer_FormAppearanceRequested;
        AttachTextTool(view.Viewer);
    }

    private void UnbindView(DocumentView view)
    {
        view.Viewer.LinkActivated -= Viewer_LinkActivated;
        view.Viewer.NoteRequested -= Viewer_NoteRequested;
        view.Viewer.FormAppearanceRequested -= Viewer_FormAppearanceRequested;
        DetachTextTool(view.Viewer);
    }

    // Native tear-out requests and activates a provisional window even on
    // click. Use ordinary drag/drop so only a completed drop creates one.
    private const string DraggedTab = "Rune.DocumentTab";

    private void StartTabDrag(TabView sender, TabViewTabDragStartingEventArgs args)
    {
        args.Data.Properties.Add(DraggedTab, args.Tab);
        args.Data.RequestedOperation = DataPackageOperation.Move;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);

    private void DetachDroppedTab(TabView sender, TabViewTabDroppedOutsideEventArgs args)
    {
        // WinUI raises TabDroppedOutside for every None result, including
        // Escape. A cancelled mouse drag can complete before button release.
        if (GetAsyncKeyState((int)VirtualKey.Escape) < 0 ||
            GetAsyncKeyState((int)VirtualKey.LeftButton) < 0) return;

        if (_closed || args.Tab is not { Tag: DocumentView view } tab ||
            view.Owner != this || !Tabs.TabItems.Contains(tab)) return;

        var window = new MainWindow(_state);
        string icon = Path.Combine(AppContext.BaseDirectory, "Assets", "rune.ico");
        if (File.Exists(icon)) window.AppWindow.SetIcon(icon);
        window.TakeTab(tab, 0);
        window.Activate();
    }

    private TabViewItem? IncomingTab(DragEventArgs args) =>
        args.DataView.Properties.TryGetValue(DraggedTab, out var item) &&
        item is TabViewItem { Tag: DocumentView view } tab && view.Owner != this &&
        !view.Owner._closed && view.Owner.Tabs.TabItems.Contains(tab) ? tab : null;

    private void AllowTabDrop(object sender, DragEventArgs args)
    {
        if (IncomingTab(args) == null) return;
        args.AcceptedOperation = DataPackageOperation.Move;
        args.Handled = true;
    }

    private void ReceiveTab(object sender, DragEventArgs args)
    {
        if (IncomingTab(args) is not { } tab) return;
        int index = 0;
        foreach (var target in Tabs.TabItems.OfType<TabViewItem>())
        {
            if (args.GetPosition(target).X < target.ActualWidth / 2) break;
            index++;
        }
        args.AcceptedOperation = DataPackageOperation.Move;
        args.Handled = true;
        TakeTab(tab, index);
    }

    private void TakeTab(TabViewItem tab, int index)
    {
        if (tab.Tag is not DocumentView view || view.Owner == this) return;
        var source = view.Owner;
        // Transfer the live view so edits, undo history and scroll state travel together.
        source.UnbindView(view);
        if (source._pendingRestore.Remove(view, out var restore)) _pendingRestore[view] = restore;
        if (ReferenceEquals(source.DocHost.Content, view)) source.DocHost.Content = null;
        source.Tabs.TabItems.Remove(tab);
        BindView(view);
        UpdateTabHeightForEdgeHitArea(tab);
        Tabs.TabItems.Insert(Math.Clamp(index, 0, Tabs.TabItems.Count), tab);
        Tabs.SelectedItem = tab;
        if (source.Tabs.TabItems.Count == 0)
        {
            source.DispatcherQueue.TryEnqueue(() =>
            {
                if (!source._closed && source.Tabs.TabItems.Count == 0) source.Close();
            });
        }
    }

    private static void ConnectViewEvents(DocumentView view)
    {
        view.Viewer.DocumentEdited += (_, _) => view.Owner.UpdateDirtyIndicator(view);
        view.Viewer.ActiveToolChanged += (_, tool) =>
        {
            if (view == view.Owner.CurrentView) view.Owner.SyncToolButtons(tool);
        };
        view.Viewer.StampPlaced += (_, widthPt) =>
        {
            // Which setting this lands in depends on what was armed, and the
            // shell is what armed it, so the viewer does not need to know.
            if (view.Viewer.ActiveTool == AnnotationTool.Image)
            {
                view.Owner._state.Settings.ImageWidthPt = widthPt;
            }
            else
            {
                view.Owner._state.Settings.SignatureWidthPt = widthPt;
            }
            view.Owner._store.Save(view.Owner._state);
        };
        view.SignaturesRead += (_, _) => view.Owner.UpdateToolbarForActive();
        view.BookmarksChanged += (_, _) => view.Owner.PersistBookmarks(view);
        view.PagesEdited += (_, _) =>
        {
            view.Owner.UpdateDirtyIndicator(view);
            if (view == view.Owner.CurrentView)
            {
                view.Owner.UpdateToolbarForActive(); // page count / current page changed
            }
        };
        view.PageOpFailed += (_, message) => view.ShowNotice(view.DisplayName, message, InfoBarSeverity.Error);
        view.ExtractRequested += (_, _) => _ = view.Owner.ExtractPagesAsync(view);
        view.UndoStateChanged += (_, _) =>
        {
            if (view == view.Owner.CurrentView)
            {
                view.Owner.UpdateUndoMenu();
            }
        };

    }

    private void AddTab(string path, RecentFile? restore, bool select)
    {
        var view = new DocumentView(path);
        _pendingRestore[view] = restore;
        view.OpenSidebarOnLoad = _state.Settings.SidebarOpenByDefault;
        view.Viewer.SetReadingTool(_state.Settings.UseHandToolByDefault);
        view.Viewer.NightMode = _state.Settings.NightMode;
        SeedToolStyles(view.Viewer);
        BindView(view);
        ConnectViewEvents(view);

        // WinUI resolves a drag by matching Content when the item has no
        // data context. Shared null content resolves to the first tab.
        // Keep the actual viewer in DocHost and give each tab a distinct token.
        var tab = new TabViewItem
        {
            Header = view.DisplayName,
            Content = new Grid { Visibility = Visibility.Collapsed },
            Tag = view,
            IconSource = new SymbolIconSource { Symbol = Symbol.Document },
        };
        UpdateTabHeightForEdgeHitArea(tab);
        Tabs.TabItems.Add(tab);
        if (select)
        {
            Tabs.SelectedItem = tab;
        }
    }

    /// <summary>Opens a path in a new tab, or activates the existing tab if already open.</summary>
    private async void OpenOrActivate(string path, double? initialZoom = null)
    {
        foreach (var obj in Tabs.TabItems)
        {
            if (obj is TabViewItem { Tag: DocumentView v } tabItem &&
                string.Equals(v.FilePath, path, StringComparison.OrdinalIgnoreCase))
            {
                Tabs.SelectedItem = tabItem;
                _showHome = false;
                UpdateStartPageVisibility();
                return;
            }
        }

        var restore = _state.FindRecent(path);
        if (initialZoom is double zoom)
        {
            restore = new RecentFile
            {
                Path = path, Zoom = zoom, Rotation = restore?.Rotation ?? 0,
                LayoutMode = restore?.LayoutMode ?? ReadingLayout.Single,
                Paged = restore?.Paged ?? false,
                PageIndex = restore?.PageIndex ?? 0,
                ScrollFraction = restore?.ScrollFraction ?? 0
            };
        }
        AddTab(path, restore, select: true);
        UpdateStartPageVisibility();
        if (CurrentView is { } view)
        {
            await LoadTabAsync(view);
        }
    }

    private async void Tabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        DocHost.Content = CurrentView;
        HookActiveViewer();
        _showHome = false; // picking a tab is a request to read it
        UpdateStartPageVisibility();

        if (!_restoringSession && CurrentView is { } view)
        {
            await LoadTabAsync(view);
        }
    }

    private async Task LoadTabAsync(DocumentView view)
    {
        _pendingRestore.Remove(view, out var restore);
        await view.EnsureLoadedAsync(restore);

        if (view.LoadError is null)
        {
            view.LoadBookmarks(_state.BookmarksFor(view.FilePath));
        }
        if (view.LoadError is { } error && view == CurrentView)
        {
            view.ShowNotice(view.DisplayName, error, InfoBarSeverity.Error);
        }
        if (view == CurrentView)
        {
            UpdateToolbarForActive();
            UpdateReadingPower();
        }
    }

    /// <summary>Writes a view's bookmarks into the recents entry (creating one if needed) and saves.</summary>
    private void PersistBookmarks(DocumentView view)
    {
        var entry = _state.FindRecent(view.FilePath);
        if (entry is null)
        {
            CaptureState(view); // creates the recents entry with the current position
            entry = _state.FindRecent(view.FilePath);
        }
        if (entry is not null)
        {
            entry.Bookmarks = view.GetBookmarks();
            _store.Save(_state);
        }
    }

    private void ToggleBookmark()
    {
        if (CurrentView is not { IsDocumentLoaded: true, LoadError: null } view || _activeViewer is null)
        {
            return;
        }
        view.ToggleBookmark(_activeViewer.CurrentPage);
        if (view.IsPaneOpen)
        {
            view.ShowBookmarksPane(); // show the result where it landed
        }
    }

    private void Tabs_AddTabButtonClick(TabView sender, object args) => OpenButton_Click(sender, null!);

    private async void Tabs_TabCloseRequested(TabView sender, TabViewTabCloseRequestedEventArgs args)
        => await CloseTabWithPromptAsync(args.Tab);

    private async Task CloseTabWithPromptAsync(TabViewItem tab)
    {
        if (tab.Tag is DocumentView openView && !await openView.Viewer.CommitTextAsync())
        {
            Tabs.SelectedItem = tab;
            return;
        }
        if (tab.Tag is DocumentView { IsDirty: true } dirtyView)
        {
            var choice = await PromptSaveChangesAsync(dirtyView.DisplayName);
            if (choice is null)
            {
                return; // cancelled
            }
            if (choice == true)
            {
                try
                {
                    await dirtyView.SaveInPlaceAsync();
                }
                catch (Exception ex)
                {
                    ReportSaveFailure(dirtyView, ex);
                    return;
                }
            }
        }
        CloseTab(tab);
    }

    /// <summary>true = save, false = discard, null = cancel.</summary>
    private async Task<bool?> PromptSaveChangesAsync(string name)
    {
        var dialog = new ContentDialog
        {
            Title = $"Save changes to {name}?",
            Content = "Closing without saving will discard your changes.",
            PrimaryButtonText = "Save",
            SecondaryButtonText = "Don't save",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = Content.XamlRoot,
        };
        return await ShowDialogAsync(dialog) switch
        {
            ContentDialogResult.Primary => true,
            ContentDialogResult.Secondary => false,
            _ => null,
        };
    }

    private void CloseTab(TabViewItem tab)
    {
        if (tab.Tag is DocumentView view)
        {
            CaptureState(view);
            _closedTabs.RemoveAll(path => string.Equals(path, view.FilePath, StringComparison.OrdinalIgnoreCase));
            _closedTabs.Add(view.FilePath);
            if (_closedTabs.Count > 20) _closedTabs.RemoveAt(0);
            UnbindView(view);
            view.Close();
            _pendingRestore.Remove(view);
        }
        Tabs.TabItems.Remove(tab);
        UpdateStartPageVisibility();
    }

    private DocumentView? CurrentView =>
        (Tabs.SelectedItem as TabViewItem)?.Tag as DocumentView;

    /// <summary>
    /// True while the Home button is showing the recents screen over open tabs.
    /// Without this the start page would only ever appear with no tabs at all.
    /// </summary>
    private bool _showHome;

    private void HomeHeader_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        bool compact = e.NewSize.Width < 360;
        Grid.SetRow(HomeOpenButton, compact ? 1 : 0);
        HomeOpenButton.Margin = new Thickness(0, compact ? 8 : 0, 0, 0);
        HomeOpenButton.HorizontalAlignment = compact ? HorizontalAlignment.Left : HorizontalAlignment.Right;
    }

    /// <summary>
    /// The wordmark toggles Home. Tabs stay open the whole time, so this is a
    /// view switch, not a close — and clicking any tab also returns you.
    /// </summary>
    private void HomeButton_Click(object sender, RoutedEventArgs e)
    {
        if (Tabs.TabItems.Count == 0)
        {
            return; // already home; nothing to toggle back to
        }
        _showHome = !_showHome;
        UpdateStartPageVisibility();
        if (!_showHome)
        {
            UpdateToolbarForActive();
        }
    }

    /// <summary>
    /// Only a press on a document tab leaves Home for that tab.
    ///
    /// <see cref="Tabs_SelectionChanged"/> already clears the flag, but it only
    /// fires when the selection actually changes — so clicking the tab that is
    /// already selected did nothing, and with a single document open that is
    /// every tab. The wordmark was the only way back, which is not where anyone
    /// looks for it.
    /// </summary>
    private void Tabs_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        // The Home button is itself in TabStripHeader. Revealing the reader on
        // pointer-down would expose the page before Click (even on cancellation).
        if (!_showHome) return;
        for (var node = e.OriginalSource as DependencyObject; node != null && node != Tabs;
             node = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(node))
        {
            if (node is not TabViewItem tab || tab != Tabs.SelectedItem) continue;
            _showHome = false;
            UpdateStartPageVisibility();
            UpdateToolbarForActive();
            break;
        }
    }

    private void UpdateStartPageVisibility()
    {
        bool hasTabs = Tabs.TabItems.Count > 0;
        bool showDocument = hasTabs && !_showHome;

        StartPage.Visibility = showDocument ? Visibility.Collapsed : Visibility.Visible;
        DocHost.Visibility = showDocument ? Visibility.Visible : Visibility.Collapsed;
        // The document header + zoom pill are meaningless on the start page
        // (and would show stale page/zoom from a document you aren't looking at).
        Toolbar.Visibility = showDocument ? Visibility.Visible : Visibility.Collapsed;
        ZoomPill.Visibility = showDocument ? Visibility.Visible : Visibility.Collapsed;
        if (!hasTabs) Title = "Rune";
        if (!showDocument)
        {
            HideFindBar();
            PopulateRecents();
            MaybeShowSupportReminder();
        }
        else RecentThumbs.ItemsSource = null;
        UpdateReadingPower();
    }

    // ---------------------------------------------------------------- active viewer wiring

    private void HookActiveViewer()
    {
        if (_activeViewer is not null)
        {
            _activeViewer.CurrentPageChanged -= Viewer_CurrentPageChanged;
            _activeViewer.ZoomChanged -= Viewer_ZoomChanged;
            _activeViewer.InkStrokeStarted -= Viewer_InkStrokeStarted;
        }

        if (_activeViewer != CurrentView?.Viewer) HideFindBar();
        _activeViewer = CurrentView?.Viewer;

        if (_activeViewer is not null)
        {
            _activeViewer.CurrentPageChanged += Viewer_CurrentPageChanged;
            _activeViewer.ZoomChanged += Viewer_ZoomChanged;
            _activeViewer.InkStrokeStarted += Viewer_InkStrokeStarted;
        }

        if (CurrentView is { } view)
        {
            string name = view.DisplayName;
            Title = $"{name} — Rune";
        }

        // Re-run any active search against the newly-focused document.
        if (FindBar.Visibility == Visibility.Visible && !PaletteOpen)
        {
            RunSearch();
        }
    }

    private void Viewer_CurrentPageChanged(object? sender, int pageIndex)
    {
        _suppressPageBox = true;
        PageBox.Value = pageIndex + 1;
        _suppressPageBox = false;
    }

    /// <summary>Drawing started — get the tool's options panel out of the way.</summary>
    private void Viewer_InkStrokeStarted(object? sender, EventArgs e) => HideToolOptions();

    private void Viewer_ZoomChanged(object? sender, double zoom)
    {
        ZoomLabel.Text = $"{Math.Round(zoom * 100)}%";
        UpdateFitToggles();
    }

    private void UpdateToolbarForActive()
    {
        var view = CurrentView;
        bool ready = view is { IsDocumentLoaded: true, LoadError: null };
        var viewer = ready ? view!.Viewer : null;

        foreach (var control in new Control[]
                 {
                     SidebarButton, PageBox, FindButton, NightButton,
                     ZoomInButton, ZoomOutButton, ZoomLabelButton,
                     FitWidthButton, FitPageButton, LayoutButton, RotateLeftButton, RotateRightButton,
                     // The annotation cluster. A tool button left out of this
                     // list stays permanently greyed out — nothing else enables it.
                     PenToolButton, HighlighterToolButton, NoteToolButton,
                     TextToolButton, ImageToolButton, SignToolButton, EraserToolButton, EditOverflow,
                 })
        {
            control.IsEnabled = ready;
        }
        foreach (var item in new MenuFlyoutItemBase[]
                 {
                     SaveMenuItem, SaveAsMenuItem, PrintMenuItem, ShareMenuItem,
                     PropertiesMenuItem, PresentMenuItem, BookmarkMenuItem, PageMenuItem,
                 })
        {
            item.IsEnabled = ready;
        }

        if (viewer is null)
        {
            SyncToolButtons(AnnotationTool.None);
            PageCountLabel.Text = "";
            FlattenMenuItem.IsEnabled = false;
            SignaturesMenuItem.IsEnabled = false;
            return;
        }

        // Deliberately cheap. Asking the document what it contains would mean
        // PDFium calls on the UI thread — HasFlattenableContent() alone walks
        // every page — and this runs on every tab switch. Flatten stays
        // available and reports "nothing to flatten"; the signature count is
        // read once at load time (DocumentView.HasSignatures).
        FlattenMenuItem.IsEnabled = ready;
        SignaturesMenuItem.IsEnabled = ready && CurrentView?.HasSignatures == true;
        UpdateDocumentNotice(viewer);

        _suppressPageBox = true;
        PageBox.Maximum = viewer.PageCount;
        PageBox.Value = viewer.CurrentPage + 1;
        _suppressPageBox = false;
        PageCountLabel.Text = $"of {viewer.PageCount}";
        ZoomLabel.Text = $"{Math.Round(viewer.Zoom * 100)}%";
        SidebarButton.IsChecked = view!.IsPaneOpen;
        SyncToolButtons(viewer.ActiveTool);
        UpdateFitToggles();
        UpdateUndoMenu();
    }

    /// <summary>
    /// Arms a tool (or disarms with <see cref="AnnotationTool.None"/>).
    ///
    /// Tools are mutually exclusive, so this is the single place the armed tool
    /// changes — the buttons are only a reflection of the viewer's state, never
    /// the source of truth, which is what keeps them correct across tab
    /// switches.
    /// </summary>
    private void SetActiveTool(AnnotationTool tool)
    {
        if (_activeViewer is null)
        {
            return;
        }
        // A flyout is light-dismiss UI: its overlay normally consumes the
        // next click. Tool panels pass input through to the tool cluster so
        // a single re-click can disarm the viewer. Also close the old panel
        // when changing tools (including switching with a keyboard shortcut).
        if (_activeViewer.ActiveTool != tool)
        {
            HideToolOptions();
        }
        _activeViewer.ActiveTool = tool;
        SyncToolButtons(tool);
        if (tool == AnnotationTool.None)
        {
            HideToolOptions(); // covers Esc/Ctrl+E while a panel is open
        }
    }

    /// <summary>Reflects the armed tool onto the cluster. Never sets it.</summary>
    private void SyncToolButtons(AnnotationTool tool)
    {
        PenToolButton.IsChecked = tool == AnnotationTool.Pen;
        HighlighterToolButton.IsChecked = tool == AnnotationTool.Highlighter;
        NoteToolButton.IsChecked = tool == AnnotationTool.Note;
        TextToolButton.IsChecked = tool == AnnotationTool.Text;
        ImageToolButton.IsChecked = tool == AnnotationTool.Image;
        SignToolButton.IsChecked = tool == AnnotationTool.Signature;
        EraserToolButton.IsChecked = tool == AnnotationTool.Eraser;
        SyncOverflow(tool);
    }

    /// <summary>
    /// A tool button arms its tool and shows its options, and pressing the armed
    /// tool again puts it away.
    ///
    /// It used to re-open the panel instead, on the grounds that turning drawing
    /// off by accident mid-session was the more annoying failure and Esc was
    /// there to disarm. That reasoning assumed a keyboard. Note, Image and
    /// Eraser carry no options panel and so have no Done button either, which on
    /// a tablet left the eraser armed with no way at all to put it down.
    /// </summary>
    private void ToolButton_Click(AnnotationTool tool)
    {
        if (_activeViewer?.ActiveTool == tool)
        {
            SetActiveTool(AnnotationTool.None);
            return;
        }
        SetActiveTool(tool);
        ShowToolOptions(tool);
    }

    private void PenToolButton_Click(object sender, RoutedEventArgs e) => ToolButton_Click(AnnotationTool.Pen);
    private void HighlighterToolButton_Click(object sender, RoutedEventArgs e) => ToolButton_Click(AnnotationTool.Highlighter);
    private void NoteToolButton_Click(object sender, RoutedEventArgs e) => ToolButton_Click(AnnotationTool.Note);
    private void SignToolButton_Click(object sender, RoutedEventArgs e)
    {
        // Browsing or dismissing the menu must never arm an empty placement tool.
        if (_activeViewer is not { } viewer) return;
        if (viewer.ActiveTool == AnnotationTool.Signature)
        {
            SetActiveTool(AnnotationTool.None);
            return;
        }
        SyncToolButtons(viewer.ActiveTool);
        ShowToolOptions(AnnotationTool.Signature);
    }

    /// <summary>
    /// The picture button runs the picker rather than arming an empty tool:
    /// there is nothing to place until a file has been chosen, and a tool that
    /// looks armed but does nothing on click is worse than no tool at all.
    /// Clicking it while it is armed puts it away, like the text tool.
    /// </summary>
    private void ImageToolButton_Click(object sender, RoutedEventArgs e)
    {
        if (_activeViewer?.ActiveTool == AnnotationTool.Image)
        {
            _activeViewer.ClearPendingStamp();
            SetActiveTool(AnnotationTool.None);
            return;
        }

        // The ToggleButton has already checked itself. Put it back until there
        // is actually a picture armed, or a cancelled picker leaves a tool that
        // looks on and is not.
        SyncToolButtons(_activeViewer?.ActiveTool ?? AnnotationTool.None);
        _ = PickAndArmImageAsync();
    }
    private void EraserToolButton_Click(object sender, RoutedEventArgs e) => ToolButton_Click(AnnotationTool.Eraser);

    // The per-tool options panels live in MainWindow.Tools.cs.

    private static Color HexToColor(string hex)
    {
        hex = hex.TrimStart('#');
        return Color.FromArgb(255,
            Convert.ToByte(hex[..2], 16),
            Convert.ToByte(hex[2..4], 16),
            Convert.ToByte(hex[4..6], 16));
    }

    // ---------------------------------------------------------------- commands

    private async void OpenButton_Click(object sender, RoutedEventArgs e)
    {
        var picked = await FilePickerHost.PickOpenAsync(
            WinRT.Interop.WindowNative.GetWindowHandle(this), ".pdf");
        if (picked.Failed)
        {
            ShowError(FilePickerHost.FailureMessage);
        }
        else if (picked.File is { } file)
        {
            OpenOrActivate(file.Path);
        }
    }

    private void SidebarButton_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentView is { IsDocumentLoaded: true } view)
        {
            view.IsPaneOpen = !view.IsPaneOpen;
            SidebarButton.IsChecked = view.IsPaneOpen;
        }
    }

    private void ZoomInButton_Click(object sender, RoutedEventArgs e) => _activeViewer?.ZoomIn();
    private void ZoomOutButton_Click(object sender, RoutedEventArgs e) => _activeViewer?.ZoomOut();
    private void RotateButton_Click(object sender, RoutedEventArgs e) => _activeViewer?.RotateClockwise();
    private void RotateLeftButton_Click(object sender, RoutedEventArgs e) => _activeViewer?.RotateCounterClockwise();
    private void Single_Click(object sender, RoutedEventArgs e) => SetReadingLayout(ReadingLayout.Single);

    private void Continuous_Click(object sender, RoutedEventArgs e)
    {
        if (_activeViewer is { } viewer) viewer.SetReadingLayout(viewer.LayoutMode, !ContinuousItem.IsChecked);
        UpdateFitToggles();
    }

    private void Facing_Click(object sender, RoutedEventArgs e)
        => SetReadingLayout(CoverItem.IsChecked ? ReadingLayout.FacingWithCover : ReadingLayout.Facing);

    private void Cover_Click(object sender, RoutedEventArgs e)
        => SetReadingLayout(CoverItem.IsChecked ? ReadingLayout.FacingWithCover : ReadingLayout.Facing);

    private void SetReadingLayout(ReadingLayout mode)
    {
        _activeViewer?.SetReadingLayout(mode);
        UpdateFitToggles();
    }

    private void FitWidthButton_Click(object sender, RoutedEventArgs e) => SetFitMode(FitMode.FitWidth);
    private void FitPageButton_Click(object sender, RoutedEventArgs e) => SetFitMode(FitMode.FitPage);
    private void SaveButton_Click(object sender, RoutedEventArgs e) => _ = SaveActiveAsync();
    private void SaveAsButton_Click(object sender, RoutedEventArgs e) => _ = SaveAsActiveAsync();
    private void PropertiesButton_Click(object sender, RoutedEventArgs e) => _ = ShowPropertiesAsync();
    private void FindButton_Click(object sender, RoutedEventArgs e) => ShowFindBar();
    private void PresentMenuItem_Click(object sender, RoutedEventArgs e) => TogglePresentation();
    private void BookmarkMenuItem_Click(object sender, RoutedEventArgs e) => ToggleBookmark();
    private void PaletteMenuItem_Click(object sender, RoutedEventArgs e) => ShowPalette();
    private void UndoMenuItem_Click(object sender, RoutedEventArgs e) => _ = CurrentView?.UndoAsync();
    private void RedoMenuItem_Click(object sender, RoutedEventArgs e) => _ = CurrentView?.RedoAsync();

    /// <summary>Reflects the active view's undo/redo availability and labels onto the menu.</summary>
    private void UpdateUndoMenu()
    {
        var view = CurrentView;
        UndoMenuItem.IsEnabled = view?.CanUndo == true;
        RedoMenuItem.IsEnabled = view?.CanRedo == true;
        UndoMenuItem.Text = view?.UndoLabel is { } u ? $"Undo {u}" : "Undo";
        RedoMenuItem.Text = view?.RedoLabel is { } r ? $"Redo {r}" : "Redo";
    }

    // ---------------------------------------------------------------- presentation

    private readonly PresentationPower _presentationPower = new();
    private PresentationView? _presentation;
    private CommandPalette? _palette;
    private bool Presenting => _presentation?.IsActive == true;
    private bool PaletteOpen => _palette?.IsOpen == true;
    private bool _closed;

    private void UpdateReadingPower()
    {
        if (_closed) return;
        bool reading = _state.Settings.KeepAwakeWhileReading && !_showHome &&
            CurrentView is { IsDocumentLoaded: true, LoadError: null };
        if ((Presenting || reading) && Visible &&
            AppWindow.Presenter is not Microsoft.UI.Windowing.OverlappedPresenter
                { State: Microsoft.UI.Windowing.OverlappedPresenterState.Minimized })
            _presentationPower.Start();
        else
            _presentationPower.Dispose();
    }

    private void FullScreen_Click(object sender, RoutedEventArgs e) => ToggleFullScreen();

    private void ToggleFullScreen()
    {
        if (Presenting)
        {
            ExitPresentation();
            return;
        }
        AppWindow.SetPresenter(_readingFullScreen
            ? Microsoft.UI.Windowing.AppWindowPresenterKind.Default
            : Microsoft.UI.Windowing.AppWindowPresenterKind.FullScreen);
        _readingFullScreen = !_readingFullScreen;
    }

    private void TogglePresentation()
    {
        if (Presenting)
        {
            ExitPresentation();
            return;
        }
        if (_activeViewer is not { } viewer ||
            CurrentView is not { IsDocumentLoaded: true, LoadError: null })
        {
            return;
        }

        // Instantiate the Win2D presentation surface only on first use.
        if (_presentation is null)
        {
            _presentation = new PresentationView();
            _presentation.ExitRequested += Presentation_ExitRequested;
            PresentationHost.Children.Add(_presentation);
        }
        if (!_readingFullScreen)
            AppWindow.SetPresenter(Microsoft.UI.Windowing.AppWindowPresenterKind.FullScreen);
        _presentation.Show(viewer, _state.Settings.NightMode);
        UpdateReadingPower();
    }

    private void Presentation_ExitRequested(object? sender, EventArgs e) => ExitPresentation();

    private void ExitPresentation()
    {
        if (_presentation is not { IsActive: true })
        {
            return;
        }
        int page = _presentation.CurrentPage;
        _presentation.Hide();
        UpdateReadingPower();
        if (!_readingFullScreen)
            AppWindow.SetPresenter(Microsoft.UI.Windowing.AppWindowPresenterKind.Default);
        // Land the reading view on the page the show ended on.
        _activeViewer?.GoToPage(page);
    }

    private void AutoZoom_Click(object sender, RoutedEventArgs e) => SetFitMode(FitMode.Automatic);

    private void ZoomPreset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleMenuFlyoutItem { Tag: string factor } &&
            double.TryParse(factor, System.Globalization.CultureInfo.InvariantCulture, out double zoom))
        {
            _activeViewer?.SetZoom(zoom);
            UpdateFitToggles();
        }
    }

    private void SetFitMode(FitMode mode)
    {
        if (_activeViewer is not null)
        {
            _activeViewer.FitMode = mode;
            UpdateFitToggles();
        }
    }

    /// <summary>Keeps the header toggles and the zoom-pill menu items in step.</summary>
    private void UpdateFitToggles()
    {
        bool fitWidth = _activeViewer?.FitMode == FitMode.FitWidth;
        bool fitPage = _activeViewer?.FitMode == FitMode.FitPage;
        FacingItem.IsChecked = _activeViewer?.LayoutMode is ReadingLayout.Facing or ReadingLayout.FacingWithCover;
        SingleItem.IsChecked = !FacingItem.IsChecked;
        ContinuousItem.IsChecked = _activeViewer?.Paged != true;
        ToolTipService.SetToolTip(LayoutButton, FacingItem.IsChecked ? "Page layout (two pages)" : "Page layout (single page)");
        CoverItem.IsEnabled = FacingItem.IsChecked;
        CoverItem.IsChecked = _activeViewer?.LayoutMode == ReadingLayout.FacingWithCover;
        FitWidthButton.IsChecked = fitWidth;
        FitPageButton.IsChecked = fitPage;
        FitWidthItem.IsChecked = fitWidth;
        FitPageItem.IsChecked = fitPage;
        AutoZoomItem.IsChecked = _activeViewer?.FitMode == FitMode.Automatic;
        foreach (var item in ZoomMenu.Items.OfType<ToggleMenuFlyoutItem>())
        {
            if (item.Tag is string factor &&
                double.TryParse(factor, System.Globalization.CultureInfo.InvariantCulture, out double preset))
                item.IsChecked = _activeViewer is { FitMode: FitMode.None } viewer && Math.Abs(viewer.Zoom - preset) < 0.0001;
        }
    }

    private void PageBox_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (!_suppressPageBox && _activeViewer is not null && !double.IsNaN(args.NewValue))
        {
            _activeViewer.GoToPage((int)args.NewValue - 1, recordHistory: true);
        }
    }

    private async void Viewer_LinkActivated(object? sender, string uri)
    {
        // Opening a URL leaves the app — confirm the destination first, since
        // a PDF link's target isn't visible before clicking.
        if (WebLink.Parse(uri) is not { } parsed)
        {
            return;
        }

        var dialog = new ContentDialog
        {
            Title = $"Open {parsed.Authority}?",
            Content = parsed.AbsoluteUri,
            PrimaryButtonText = "Open in browser",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = Content.XamlRoot,
        };
        if (await ShowDialogAsync(dialog) == ContentDialogResult.Primary)
        {
            try
            {
                if (await Launcher.LaunchUriAsync(parsed)) return;
            }
            catch (Exception)
            {
                // A missing handler or system policy can prevent browser launch.
            }
            ShowError("Windows could not open this link in a browser.");
        }
    }

    // ---------------------------------------------------------------- annotations & save

    private void UpdateDirtyIndicator(DocumentView view)
    {
        foreach (var obj in Tabs.TabItems)
        {
            if (obj is TabViewItem { Tag: DocumentView v } tab && v == view)
            {
                tab.Header = view.IsDirty ? $"{view.DisplayName} •" : view.DisplayName;
                return;
            }
        }
    }

    private async void Viewer_NoteRequested(object? sender, (int PageIndex, double X, double Y) at)
    {
        if (CurrentView is not { } view || !ReferenceEquals(sender, view.Viewer))
        {
            return;
        }

        var box = new TextBox
        {
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MinHeight = 100,
            MinWidth = 360,
            PlaceholderText = "Note text…",
        };
        var dialog = new ContentDialog
        {
            Title = "Add note",
            Content = box,
            PrimaryButtonText = "Add",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = Content.XamlRoot,
        };

        if (await ShowDialogAsync(dialog) == ContentDialogResult.Primary && !string.IsNullOrWhiteSpace(box.Text))
        {
            view.Viewer.AddNote(at.PageIndex, at.X, at.Y, box.Text.Trim());
        }
    }

    /// <summary>Sizes offered for form text. "Auto" is PDF's own 0, meaning fit the box.</summary>
    private static readonly (string Label, double Value)[] FormTextSizes =
    [
        ("Auto", 0), ("8", 8), ("9", 9), ("10", 10), ("11", 11),
        ("12", 12), ("14", 14), ("16", 16), ("18", 18), ("20", 20), ("24", 24),
    ];

    /// <summary>
    /// The colours a filled field can take. Deliberately few: this sets how a
    /// form is filled in, not how it is decorated, and the realistic answers are
    /// black, a pen blue, and red for something that has to stand out.
    /// </summary>
    private static readonly (string Label, byte R, byte G, byte B)[] FormTextColors =
    [
        ("Black", 0, 0, 0),
        ("Blue", 20, 60, 160),
        ("Red", 190, 30, 30),
        ("Green", 20, 110, 60),
    ];

    private async void Viewer_FormAppearanceRequested(object? sender, FormAppearanceRequest request)
    {
        if (CurrentView is not { } view || !ReferenceEquals(sender, view.Viewer))
        {
            return;
        }

        var sizes = new ComboBox { MinWidth = 120 };
        foreach (var (label, _) in FormTextSizes)
        {
            sizes.Items.Add(label);
        }
        // Land on the size the field already declares; an unusual one (13.5pt,
        // say) is not in the list, so fall back to Auto rather than silently
        // showing 12 and changing the field the moment OK is pressed.
        int index = Array.FindIndex(FormTextSizes, s => Math.Abs(s.Value - request.Current.FontSize) < 0.01);
        sizes.SelectedIndex = index >= 0 ? index : 0;

        var swatches = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        int chosenColor = Array.FindIndex(FormTextColors,
            c => c.R == request.Current.R && c.G == request.Current.G && c.B == request.Current.B);
        if (chosenColor < 0)
        {
            chosenColor = 0;
        }
        for (int i = 0; i < FormTextColors.Length; i++)
        {
            var (label, r, g, b) = FormTextColors[i];
            int slot = i;
            var button = new Microsoft.UI.Xaml.Controls.Primitives.ToggleButton
            {
                Content = label,
                IsChecked = i == chosenColor,
                Tag = slot,
            };
            button.Click += (s, _) =>
            {
                chosenColor = slot;
                foreach (var other in swatches.Children.OfType<Microsoft.UI.Xaml.Controls.Primitives.ToggleButton>())
                {
                    other.IsChecked = ReferenceEquals(other, s);
                }
            };
            swatches.Children.Add(button);
        }

        var caption = (Style)Application.Current.Resources["CaptionTextBlockStyle"];
        var body = new StackPanel { Spacing = 8, MinWidth = 320 };
        body.Children.Add(new TextBlock { Text = "Size", Style = caption });
        body.Children.Add(sizes);
        body.Children.Add(new TextBlock { Text = "Colour", Style = caption });
        body.Children.Add(swatches);

        var dialog = new ContentDialog
        {
            Title = "Text appearance",
            Content = body,
            PrimaryButtonText = "Apply",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = Content.XamlRoot,
        };

        if (await ShowDialogAsync(dialog) != ContentDialogResult.Primary)
        {
            return;
        }

        var (_, red, green, blue) = FormTextColors[chosenColor];
        double size = FormTextSizes[Math.Max(0, sizes.SelectedIndex)].Value;

        if (!await view.Viewer.ApplyFieldAppearanceAsync(
                request.PageIndex, request.FieldName, new FieldAppearance(size, red, green, blue)))
        {
            // The field inherits its appearance from the form's default, which
            // carries no font resource name this code can safely reuse. Saying so
            // beats leaving the user to wonder why Apply did nothing.
            ShowError("This field takes its text style from the document, so it cannot be changed here.");
        }
    }

    private void ReportSaveFailure(DocumentView view, Exception error)
    {
        if (error is RecoveryException recovery)
        {
            view.ShowRecovery($"Couldn’t replace {view.DisplayName}", recovery.Message,
                "Open recovery file", () => OpenOrActivate(recovery.RecoveryPath));
        }
        else view.ShowNotice($"Couldn’t save {view.DisplayName}", error.Message, InfoBarSeverity.Error);
        if (CurrentView != view || _showHome)
        {
            _showHome = false;
            Tabs.SelectedItem = Tabs.TabItems.OfType<TabViewItem>().FirstOrDefault(t => ReferenceEquals(t.Tag, view));
            UpdateStartPageVisibility();
        }
    }

    private Task SaveActiveAsync() => SaveViewAsync(CurrentView);

    private async Task SaveViewAsync(DocumentView? view)
    {
        if (view is not null && !await view.Viewer.CommitTextAsync()) return;
        if (view is not { IsDirty: true })
        {
            return;
        }
        try
        {
            await view.SaveInPlaceAsync();
            UpdateDirtyIndicator(view);
        }
        catch (Exception ex)
        {
            ReportSaveFailure(view, ex);
        }
    }

    private bool IsOpenDestination(string path) =>
        WindowsById.Values.SelectMany(window => window.AllDocumentViews()).Any(v => StringComparer.OrdinalIgnoreCase.Equals(Path.GetFullPath(v.FilePath), Path.GetFullPath(path)));

    private async Task SaveAsActiveAsync()
    {
        if (CurrentView is not { IsDocumentLoaded: true, LoadError: null } view || view.Viewer.Document is not { } document)
        {
            return;
        }

        if (!await view.Viewer.CommitTextAsync()) return;
        var picked = await FilePickerHost.PickSaveAsync(
            WinRT.Interop.WindowNative.GetWindowHandle(this),
            Path.GetFileNameWithoutExtension(view.FilePath),
            "PDF document",
            ".pdf");
        if (picked.Failed)
        {
            ShowError(FilePickerHost.FailureMessage);
            return;
        }
        if (picked.File is not { } file)
        {
            return;
        }

        if (string.Equals(file.Path, view.FilePath, StringComparison.OrdinalIgnoreCase))
        {
            await SaveViewAsync(view); // The active tab may have changed while picking.
            return;
        }
        if (IsOpenDestination(file.Path))
        {
            view.ShowNotice(null, "Choose another destination. This PDF is already open in Rune.", InfoBarSeverity.Error);
            return;
        }

        try
        {
            await view.Viewer.RunOnRenderThreadAsync(PdfWorkPriority.Interactive, () =>
            {
                document.SaveAs(file.Path);
                return true;
            });
            OpenOrActivate(file.Path);
        }
        catch (Exception ex)
        {
            view.ShowNotice("Save As failed", ex.Message, InfoBarSeverity.Error);
        }
    }

    /// <summary>
    /// Palette route into extract. The palette entry is offered whenever a
    /// document is open, so it has to say what to do when no pages are picked
    /// rather than appearing to do nothing.
    /// </summary>
    private async Task ExtractSelectedPagesFromPaletteAsync()
    {
        if (CurrentView is not { IsDocumentLoaded: true } view)
        {
            return;
        }
        if (view.SelectedPageCount == 0)
        {
            ShowNotice(
                "Select pages in the thumbnail sidebar first, then extract them.",
                InfoBarSeverity.Informational);
            return;
        }
        await ExtractPagesAsync(view);
    }

    /// <summary>
    /// Writes the thumbnail selection out as a new PDF. The picker lives here
    /// because it needs the window handle; the work itself is DocumentView's.
    /// The current document is left alone — extract is a copy, not a cut.
    /// </summary>
    private async Task ExtractPagesAsync(DocumentView view)
    {
        if (view.SelectedPageCount == 0 || !view.IsDocumentLoaded || !await view.Viewer.CommitTextAsync())
        {
            return;
        }

        var picked = await FilePickerHost.PickSaveAsync(
            WinRT.Interop.WindowNative.GetWindowHandle(this),
            $"{Path.GetFileNameWithoutExtension(view.FilePath)} {view.SelectedPageRangeLabel()}",
            "PDF document",
            ".pdf");
        if (picked.Failed)
        {
            ShowError(FilePickerHost.FailureMessage);
            return;
        }
        if (picked.File is not { } file)
        {
            return;
        }

        // Writing over the document being read from would pull the file out from
        // under the open handle mid-export.
        if (IsOpenDestination(file.Path))
        {
            ShowError("Choose another destination. This PDF is already open in Rune.");
            return;
        }

        int count = view.SelectedPageCount;
        if (await view.ExtractSelectedPagesAsync(file.Path))
        {
            view.ShowNotice(null,
                $"Extracted {count} page{(count == 1 ? "" : "s")} to {file.Name}.",
                InfoBarSeverity.Success);
        }
    }

    // ---------------------------------------------------------------- night / print / properties / settings

    private void NightButton_Click(object sender, RoutedEventArgs e) => ToggleNightMode();

    private void ToggleNightMode()
    {
        _state.Settings.NightMode = !_state.Settings.NightMode;
        NightButton.IsChecked = _state.Settings.NightMode;
        foreach (var view in AllDocumentViews())
        {
            view.Viewer.NightMode = _state.Settings.NightMode;
        }
        _store.Save(_state);
    }

    private IEnumerable<DocumentView> AllDocumentViews() =>
        Tabs.TabItems.OfType<TabViewItem>().Select(t => t.Tag).OfType<DocumentView>();

    private void PrintButton_Click(object sender, RoutedEventArgs e) => _ = PrintAsync();

    private Task PrintAsync() => PrintViewAsync(CurrentView);

    private async Task PrintViewAsync(DocumentView? target)
    {
        if (target is not { IsDocumentLoaded: true, LoadError: null } view || view.Viewer.Document is not { } document)
        {
            return;
        }
        if (!await view.Viewer.CommitTextAsync()) return;
        view.Viewer.KillFormFocus();
        if (!PrintService.IsSupported)
        {
            ShowError("Printing is not supported on this device.");
            return;
        }

        try
        {
            _printService ??= new PrintService(WinRT.Interop.WindowNative.GetWindowHandle(this));
            await _printService.ShowAsync(document, $"{view.DisplayName} — Rune", view.Viewer.WorkQueue,
                message => view.ShowRecovery($"Printing {view.DisplayName}", message, "Retry printing", () => _ = PrintViewAsync(view)));
        }
        catch (Exception ex)
        {
            view.ShowNotice("Printing failed", ex.Message, InfoBarSeverity.Error);
        }
    }

    private void ShareMenuItem_Click(object sender, RoutedEventArgs e) => _ = ShareAsync();

    /// <summary>
    /// Hands the document to another app through the Windows share sheet.
    ///
    /// Unsaved annotations go with it: the service writes a copy under the
    /// document's own name and shares that, so what the other app receives is
    /// what is on screen. The file on disk is not touched, and nothing is saved
    /// that the user did not ask to save.
    /// </summary>
    private async Task ShareAsync()
    {
        if (CurrentView is not { IsDocumentLoaded: true, LoadError: null } view
            || view.Viewer.Document is not { } document)
        {
            return;
        }

        if (!await view.Viewer.CommitTextAsync()) return;
        // A field being typed into holds its value in the widget until focus
        // leaves it, so without this the copy goes out a keystroke behind —
        // the same reason SaveAs kills focus before serializing.
        view.Viewer.KillFormFocus();

        try
        {
            _shareService ??= new ShareService(WinRT.Interop.WindowNative.GetWindowHandle(this));
            await _shareService.ShowAsync(
                view.FilePath,
                view.DisplayName,
                view.IsDirty ? document : null,
                view.Viewer.WorkQueue);
        }
        catch (Exception ex)
        {
            ErrorLog.Default.Write(nameof(MainWindow), ex);
            view.ShowNotice("Sharing failed", ex.Message, InfoBarSeverity.Error);
        }
    }

    /// <summary>How many pages the font scan walks before it calls it a day.</summary>
    private const int FontScanPageCap = 50;

    /// <summary>
    /// Ctrl+D. Everything the file says about itself, in sections.
    ///
    /// The fonts arrive after the dialog does. Everything else is a dictionary
    /// lookup, but a font list means walking page objects, and making Ctrl+D sit
    /// there for a second on a long document to answer a question most people
    /// are not asking would be the wrong trade.
    /// </summary>
    private async Task ShowPropertiesAsync()
    {
        if (CurrentView is not { IsDocumentLoaded: true, LoadError: null } view || view.Viewer.Document is not { } document)
        {
            return;
        }

        int page = view.Viewer.CurrentPage;
        var sections = await view.Viewer.RunOnRenderThreadAsync(
            PdfWorkPriority.Interactive, () => document.GetDocumentProperties(page));

        var panel = new StackPanel { Spacing = 14, MinWidth = 420 };
        foreach (var section in sections)
        {
            panel.Children.Add(BuildPropertySection(section.Title, section.Rows));
        }

        // A placeholder that fills itself in, rather than a section that pops
        // into existence and shoves the rest of the dialog down.
        var fonts = new StackPanel { Spacing = 4 };
        panel.Children.Add(BuildPropertySection("Fonts", [("", "Looking…")], fonts));

        var dialog = new ContentDialog
        {
            Title = view.DisplayName,
            Content = new ScrollViewer { Content = panel, MaxHeight = 460 },
            CloseButtonText = "Close",
        };

        _ = FillFontsAsync(view, document, fonts);
        await ShowDialogAsync(dialog);
    }

    /// <summary>One headed group of rows, in the same shape the report dialog uses.</summary>
    private static StackPanel BuildPropertySection(
        string title, IReadOnlyList<(string Name, string Value)> rows, StackPanel? body = null)
    {
        var section = new StackPanel { Spacing = 4 };
        section.Children.Add(new TextBlock
        {
            Text = title,
            Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
            Opacity = 0.6,
        });

        body ??= new StackPanel { Spacing = 4 };
        foreach (var (name, value) in rows)
        {
            body.Children.Add(PropertyRow(name, value));
        }
        section.Children.Add(body);
        return section;
    }

    private static Grid PropertyRow(string name, string value)
    {
        var row = new Grid { ColumnSpacing = 12 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        row.Children.Add(new TextBlock
        {
            Text = name,
            Opacity = 0.6,
            TextWrapping = TextWrapping.Wrap,
        });

        // Selectable throughout: people open this dialog to copy a title, a
        // producer string or a path out of it.
        var text = new TextBlock
        {
            Text = value,
            TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = true,
        };
        Grid.SetColumn(text, 1);
        row.Children.Add(text);
        return row;
    }

    /// <summary>
    /// Walks the pages for fonts at Background priority, so visible tiles keep
    /// outranking it, and replaces the placeholder when it lands.
    /// </summary>
    private async Task FillFontsAsync(DocumentView view, PdfDocument document, StackPanel body)
    {
        IReadOnlyList<FontUsage> fonts;
        try
        {
            fonts = await view.Viewer.RunOnRenderThreadAsync(
                PdfWorkPriority.Background, () => document.GetFontsUsed(FontScanPageCap));
        }
        catch
        {
            // Closed, swapped, or the scan threw. The dialog is still useful.
            body.Children.Clear();
            body.Children.Add(PropertyRow("", "Could not be read."));
            return;
        }

        body.Children.Clear();
        if (fonts.Count == 0)
        {
            body.Children.Add(PropertyRow("", "This document draws no text."));
            return;
        }

        foreach (var font in fonts)
        {
            string kind = font.Kind == "—" ? "" : $", {font.Kind}";
            body.Children.Add(PropertyRow(
                font.Name, $"{(font.Embedded ? "Embedded" : "Not embedded")}{kind}"));
        }

        if (document.PageCount > FontScanPageCap)
        {
            body.Children.Add(PropertyRow("", $"Found in the first {FontScanPageCap} pages."));
        }
    }

    private static Expander SettingsSection(string title, StackPanel body) => new()
    {
        Header = title,
        Content = body,
        HorizontalAlignment = HorizontalAlignment.Stretch,
        HorizontalContentAlignment = HorizontalAlignment.Stretch,
    };

    private static Expander BuildHelpSection()
    {
        string summary = $"Rune {CurrentVersion} ({(IsPackaged ? "Store" : "portable")})\n" +
            $"Windows {Environment.OSVersion.Version} · {System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}";
        var help = new StackPanel { Spacing = 8 };
        help.Children.Add(new TextBlock
        {
            Text = "Reports and feedback open a public GitHub issue. Review what you share. Rune sends no documents or logs.",
            TextWrapping = TextWrapping.Wrap,
        });
        help.Children.Add(new TextBlock { Text = summary, IsTextSelectionEnabled = true, TextWrapping = TextWrapping.Wrap });
        var copy = new Button { Content = "Copy system details" };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap };
        copy.Click += (_, _) =>
        {
            try
            {
                var data = new DataPackage();
                data.SetText(summary);
                Clipboard.SetContent(data);
                status.Text = "System details copied.";
            }
            catch { status.Text = "Clipboard unavailable. Select the details above to copy them."; }
        };
        help.Children.Add(copy);
        help.Children.Add(status);
        const string issues = "https://github.com/DanialJaved/rune/issues/new";
        help.Children.Add(new HyperlinkButton { Content = "Report a problem", NavigateUri = new Uri(issues) });
        help.Children.Add(new HyperlinkButton { Content = "Feedback / Request a feature",
            NavigateUri = new Uri(issues + "?body=" + Uri.EscapeDataString(
                "What would you like to share or see added to Rune?\n\nHow would that help you read or edit PDFs?\n")) });
        if (File.Exists(ErrorLog.Default.Path_))
        {
            var log = new Button { Content = "Show local log folder" };
            log.Click += async (_, _) =>
            {
                try { await Launcher.LaunchFolderPathAsync(Path.GetDirectoryName(ErrorLog.Default.Path_)!); }
                catch { status.Text = "Couldn’t open the log folder."; }
            };
            help.Children.Add(log);
            help.Children.Add(new TextBlock { Text = "Logs may contain file names and paths. Remove them before sharing.", TextWrapping = TextWrapping.Wrap });
        }
        return SettingsSection("Help and feedback", help);
    }

    private static readonly Uri SupportUri = new("https://ko-fi.com/danialjaved");
    private bool _startupComplete;

    private void MaybeShowSupportReminder()
    {
        if (!_startupComplete || _closed || Presenting || StartPage.Visibility != Visibility.Visible ||
            !_state.Settings.TryShowSupportReminder(DateTime.UtcNow)) return;
        _store.Save(_state);
        SupportReminder.IsOpen = true;
    }

    private void DisableReminders_Click(object sender, RoutedEventArgs e)
    {
        _state.Settings.WeeklySupportReminder = false;
        SupportReminder.IsOpen = false;
        _store.Save(_state);
    }

    private static Expander BuildSupportSection(CheckBox reminders)
    {
        var support = new StackPanel { Spacing = 6 };
        support.Children.Add(new TextBlock
        {
            Text = "Rune is free and open source. If you enjoy using it, you can support development, leave a review or share it with others.",
            TextWrapping = TextWrapping.Wrap,
        });
        // Ko-fi handles payment methods outside the reader.
        foreach (var (label, url) in new[]
        {
            ("Support Rune on Ko-fi", SupportUri.AbsoluteUri),
            ("Review on Microsoft Store", "https://apps.microsoft.com/detail/9NH37840QDM6"),
            ("Star on GitHub", "https://github.com/DanialJaved/rune"),
        })
            support.Children.Add(new HyperlinkButton { Content = label, NavigateUri = new Uri(url) });
        support.Children.Add(reminders);
        return SettingsSection("Support Rune", support);
    }

    private static Expander BuildAboutSection()
    {
        var about = new StackPanel { Spacing = 6 };
        var build = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
        about.Children.Add(new TextBlock
        {
            Text = $"Rune {CurrentVersion} · {(IsPackaged ? "Microsoft Store" : "Portable")}\nBuild {build} · GNU GPL v3",
            TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true,
        });
        about.Children.Add(new TextBlock
        {
            Text = "Your PDFs stay on your device. Rune stores reading preferences, recent files and bookmarks locally.",
            TextWrapping = TextWrapping.Wrap,
        });
        var links = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 4) };
        foreach (var (label, file) in new[]
        {
            ("License", "LICENSE"),
            ("Third-party notices", "THIRD-PARTY-NOTICES.md"),
            ("Privacy policy", "PRIVACY.md"),
        })
        {
            if (links.Inlines.Count != 0)
                links.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = "     " });
            var link = new Microsoft.UI.Xaml.Documents.Hyperlink
            {
                NavigateUri = new Uri($"https://github.com/DanialJaved/rune/blob/main/{file}"),
            };
            link.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = label });
            links.Inlines.Add(link);
        }
        about.Children.Add(links);
        return SettingsSection("About Rune", about);
    }

    private async void SettingsButton_Click(object sender, RoutedEventArgs e)
    {
        var themeBox = new ComboBox
        {
            ItemsSource = (string[])["System", "Light", "Dark"],
            SelectedItem = _state.Settings.Theme,
            MinWidth = 160,
        };
        var restoreCheck = new CheckBox { Content = "Reopen last session when started without a file", IsChecked = _state.Settings.RestoreSession };
        var externalTabsCheck = new CheckBox { Content = "Open files from Explorer as tabs in Rune", IsChecked = _state.Settings.OpenExternalFilesInTabs };
        var sidebarCheck = new CheckBox { Content = "Show the sidebar when a document opens", IsChecked = _state.Settings.SidebarOpenByDefault };
        var thumbsCheck = new CheckBox { Content = "Show recent documents as thumbnails on the start page", IsChecked = _state.Settings.ShowRecentThumbnails };
        var vimCheck = new CheckBox { Content = "Keyboard navigation (j/k scroll, gg/G first/last page, n next hit)", IsChecked = _state.Settings.VimKeys };
        var middlePanCheck = new CheckBox { Content = "Hold middle mouse button to drag the page", IsChecked = _state.Settings.MiddleMouseDragScroll };

        var awakeCheck = new CheckBox { Content = "Keep the screen awake while reading", IsChecked = _state.Settings.KeepAwakeWhileReading };
        themeBox.Header = "Theme";
        var reading = new ComboBox
        {
            Header = "Default reading tool",
            ItemsSource = new[] { "Hand", "Select text" },
            SelectedIndex = _state.Settings.UseHandToolByDefault ? 0 : 1,
            MinWidth = 160,
        };
        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(themeBox);
        panel.Children.Add(restoreCheck);
        panel.Children.Add(externalTabsCheck);
        panel.Children.Add(thumbsCheck);
        var readingPanel = new StackPanel { Spacing = 6 };
        readingPanel.Children.Add(reading);
        readingPanel.Children.Add(new TextBlock
        {
            Text = "Applies to new and reopened tabs. Right-click a page to switch tools in that tab.",
            TextWrapping = TextWrapping.Wrap,
        });
        readingPanel.Children.Add(sidebarCheck);
        readingPanel.Children.Add(awakeCheck);
        readingPanel.Children.Add(vimCheck);
        readingPanel.Children.Add(middlePanCheck);
        // Keep every section discoverable on short screens. Collapsing a
        // section retains its controls, including any unsaved preferences.
        var reminders = new CheckBox
        {
            Content = "Show a weekly Ko-fi reminder on the start page",
            IsChecked = _state.Settings.WeeklySupportReminder
        };
        var sections = new[] { SettingsSection("Reading", readingPanel), BuildHelpSection(), BuildSupportSection(reminders), BuildAboutSection() };
        foreach (var section in sections)
        {
            section.Expanding += (_, _) =>
            {
                foreach (var other in sections)
                    if (!ReferenceEquals(section, other)) other.IsExpanded = false;
                section.DispatcherQueue.TryEnqueue(() => section.StartBringIntoView());
            };
            panel.Children.Add(section);
        }

        var dialog = new ContentDialog
        {
            Title = "Settings",
            Content = new ScrollViewer
            {
                Content = panel,
                MaxHeight = Math.Max(180, Content.XamlRoot.Size.Height - 220),
                HorizontalScrollMode = ScrollMode.Disabled,
            },
            PrimaryButtonText = "Save",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
        };

        if (await ShowDialogAsync(dialog) == ContentDialogResult.Primary)
        {
            if (!_state.Settings.WeeklySupportReminder && reminders.IsChecked == true)
                _state.Settings.SupportIntervalStartUtc = DateTime.UtcNow;
            _state.Settings.WeeklySupportReminder = reminders.IsChecked == true;
            if (!_state.Settings.WeeklySupportReminder) SupportReminder.IsOpen = false;
            _state.Settings.UseHandToolByDefault = reading.SelectedIndex == 0;
            _state.Settings.Theme = themeBox.SelectedItem as string ?? "System";
            _state.Settings.RestoreSession = restoreCheck.IsChecked == true;
            _state.Settings.OpenExternalFilesInTabs = externalTabsCheck.IsChecked == true;
            _state.Settings.SidebarOpenByDefault = sidebarCheck.IsChecked == true;
            _state.Settings.KeepAwakeWhileReading = awakeCheck.IsChecked == true;
            UpdateReadingPower();
            _state.Settings.ShowRecentThumbnails = thumbsCheck.IsChecked == true;
            _state.Settings.VimKeys = vimCheck.IsChecked == true;
            _state.Settings.MiddleMouseDragScroll = middlePanCheck.IsChecked == true;
            foreach (var view in WindowsById.Values.SelectMany(window => window.AllDocumentViews()))
            {
                view.Viewer.MiddleMouseDragScroll = _state.Settings.MiddleMouseDragScroll;
            }
            ApplyTheme(_state.Settings.Theme);
            _store.Save(_state);
            if (!_state.Settings.ShowRecentThumbnails) _thumbnails.ForgetAll();
            if (_showHome || Tabs.TabItems.Count == 0) PopulateRecents();
        }
    }

    /// <summary>The running build's version, for the Settings footer.</summary>
    private static string CurrentVersion =>
        (System.Reflection.Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0, 0)).ToString(3);

    /// <summary>
    /// True for the MSIX (Store) build, false for the portable zip. Worth
    /// reporting in a bug: the two differ in how they are installed and
    /// updated, and only one of them is signed.
    /// <c>Package.Current</c> throws when there is no package identity, which
    /// is the documented way to ask.
    /// </summary>
    private static bool IsPackaged
    {
        get
        {
            try
            {
                return Windows.ApplicationModel.Package.Current is not null;
            }
            catch
            {
                return false;
            }
        }
    }

    // ---------------------------------------------------------------- shortcuts overlay

    private void ShortcutsMenuItem_Click(object sender, RoutedEventArgs e) => _ = ShowShortcutsAsync();

    /// <summary>Responsive shortcuts window, fed by <see cref="ShortcutCatalog"/>.</summary>
    private async Task ShowShortcutsAsync()
    {
        // Leave the overlay scrollbar its own gutter, even when expanded.
        var grid = new Grid { Margin = new Thickness(0, 0, 20, 0), RowSpacing = 20 };
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        var columns = new[] { new StackPanel { Spacing = 20 }, new StackPanel { Spacing = 20 } };
        Grid.SetColumn(columns[1], 1);
        grid.Children.Add(columns[0]);
        grid.Children.Add(columns[1]);
        var chips = new List<Border>();
        grid.SizeChanged += (_, args) =>
        {
            double width = args.NewSize.Width;
            bool wide = width >= 720;
            grid.ColumnSpacing = wide ? 32 : 0;
            Grid.SetColumnSpan(columns[0], wide ? 1 : 2);
            Grid.SetColumnSpan(columns[1], wide ? 1 : 2);
            Grid.SetColumn(columns[1], wide ? 1 : 0);
            Grid.SetRow(columns[1], wide ? 0 : 1);
            double columnWidth = wide ? (width - grid.ColumnSpacing) / 2 : width;
            foreach (var chip in chips) chip.MaxWidth = columnWidth * 0.55;
        };

        var strongStyle = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"];
        var captionStyle = (Style)Application.Current.Resources["CaptionTextBlockStyle"];
        // Styles, not brushes: resolving a theme brush here would hand light
        // mode the dark-theme fill (PROJECT.md §7).
        var keyChipStyle = (Style)Application.Current.Resources["ShortcutKeyChipStyle"];
        var secondaryTextStyle = (Style)Application.Current.Resources["SecondaryTextStyle"];

        // Flow groups into whichever column is currently shorter.
        var weight = new int[2];
        foreach (var group in ShortcutCatalog.Groups)
        {
            int target = weight[0] <= weight[1] ? 0 : 1;
            var panel = new StackPanel { Spacing = 6 };
            panel.Children.Add(new TextBlock { Text = group.Title, Style = strongStyle, TextWrapping = TextWrapping.Wrap });
            foreach (var shortcut in group.Shortcuts)
            {
                var row = new Grid { ColumnSpacing = 12 };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var name = new TextBlock
                {
                    Text = shortcut.Name,
                    Style = secondaryTextStyle,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextWrapping = TextWrapping.Wrap,
                };
                var keys = new Border
                {
                    Style = keyChipStyle,
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock { Text = shortcut.Keys, Style = captionStyle, TextWrapping = TextWrapping.Wrap },
                };
                chips.Add(keys);
                Grid.SetColumn(keys, 1);
                row.Children.Add(name);
                row.Children.Add(keys);
                panel.Children.Add(row);
            }
            columns[target].Children.Add(panel);
            weight[target] += group.Shortcuts.Length + 2;
        }

        var dialog = new ContentDialog
        {
            Title = "Keyboard shortcuts",
            Content = new ScrollViewer
            {
                Content = grid,
                MaxHeight = 540,
                HorizontalScrollMode = ScrollMode.Disabled,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            },
            CloseButtonText = "Close",
        };
        // A ContentDialog's width comes from the ContentDialogMaxWidth theme
        // resource, NOT from the MaxWidth property — setting the property alone
        // leaves the default ~548px cap in force, the content overflows it, and
        // the overflow is clipped. That is what cut the key chips off the second
        // column. Overriding the resource on this instance is the supported way
        // to widen one dialog without touching every other.
        dialog.Resources["ContentDialogMaxWidth"] = 880.0;
        dialog.Resources["ContentDialogMinWidth"] = 0.0;
        await ShowDialogAsync(dialog);
    }

    // ---------------------------------------------------------------- command palette

    private void CommandsTab_Click(object sender, RoutedEventArgs e) => ShowPalette();
    private void DocumentTab_Click(object sender, RoutedEventArgs e) => ShowFindBar();

    private void ShowPalette()
    {
        bool alreadyOpen = FindBar.Visibility == Visibility.Visible;
        ResetDocumentSearch();
        FindBar.Visibility = Visibility.Visible;
        CommandsTab.IsChecked = true;
        DocumentTab.IsChecked = false;
        DocumentTab.IsEnabled = !_showHome && CurrentView?.IsDocumentLoaded == true;
        DocumentActions.Visibility = Visibility.Collapsed;
        FindBox.PlaceholderText = "Search commands or enter a page number";

        var commands = new List<PaletteCommand>
        {
            new("Open file…", "Ctrl+O", () => OpenButton_Click(this, null!)),
            new("Open in new tab…", "Ctrl+T", () => OpenButton_Click(this, null!)),
            new("Reopen closed tab", "Ctrl+Shift+T", ReopenClosedTab),
            new("Toggle full screen", "F11", ToggleFullScreen),
            new("Keyboard shortcuts", "F1", () => _ = ShowShortcutsAsync()),
            new("Settings", "", () => SettingsButton_Click(this, null!)),
        };

        if (!_showHome && _activeViewer is { } viewer && CurrentView is { IsDocumentLoaded: true, LoadError: null } readingView)
        {
            commands.AddRange(
            [
                new("Find in document", "Ctrl+F", ShowFindBar),
                new("Underline selection", "Ctrl+U", () => viewer.MarkupSelection(MarkupKind.Underline)),
                new("Strike out selection", "Ctrl+Shift+X", () => viewer.MarkupSelection(MarkupKind.Strikeout)),
                new("Highlight selection", "Ctrl+H", () => viewer.MarkupSelection(MarkupKind.Highlight)),
                new("Draw (toggle pen)", "Ctrl+E", TogglePenTool),
                new("Hand tool", "Alt+H", () => viewer.SetReadingTool(true)),
                new("Select text tool", "Alt+V", () => viewer.SetReadingTool(false)),
                new("Toggle sticky note", "Ctrl+6", () => ToolButton_Click(AnnotationTool.Note)),
                new("Toggle highlighter", "Ctrl+Shift+H", () => ToolButton_Click(AnnotationTool.Highlighter)),
                new("Type on the page", "", () => SetActiveTool(AnnotationTool.Text)),
                new("Go to page", "Ctrl+G", FocusPageNumber),
                new("Next tab", "Ctrl+Tab", () => CycleTab(false)),
                new("Previous tab", "Ctrl+Shift+Tab", () => CycleTab(true)),
                new("Place a picture…", "", () => _ = PickAndArmImageAsync()),
                new("Place a signature…", "", () => ShowToolOptions(AnnotationTool.Signature)),
                new("Eraser tool", "", () => SetActiveTool(AnnotationTool.Eraser)),
                new("Save", "Ctrl+S", () => _ = SaveActiveAsync()),
                new("Save As…", "Ctrl+Shift+S", () => _ = SaveAsActiveAsync()),
                new("Insert blank page after current page", "", () => _ = readingView.InsertBlankPageAsync(viewer.CurrentPage + 1)),
                new("Extract selected pages to a new file…", "", () => _ = ExtractSelectedPagesFromPaletteAsync()),
                new("Print", "Ctrl+P", () => _ = PrintAsync()),
                new("Share…", "", () => _ = ShareAsync()),
                new("Document properties", "Ctrl+D", () => _ = ShowPropertiesAsync()),
                new("Toggle night mode", "Ctrl+I", ToggleNightMode),
                new("Toggle sidebar", "F9", () => SidebarButton_Click(this, null!)),
                new("Presentation mode", "Ctrl+L", TogglePresentation),
                new("Bookmark this page", "Ctrl+B", ToggleBookmark),
                new("Undo", "Ctrl+Z", () => _ = CurrentView?.UndoAsync()),
                new("Redo", "Ctrl+Y", () => _ = CurrentView?.RedoAsync()),
                new("Next page", "", () => viewer.StepPage(+1)),
                new("Previous page", "", () => viewer.StepPage(-1)),
                new("First page", "gg", () => viewer.GoToPage(0, recordHistory: true)),
                new("Last page", "G", () => viewer.GoToPage(viewer.PageCount - 1, recordHistory: true)),
                new("Zoom in", "Ctrl++", viewer.ZoomIn),
                new("Zoom out", "Ctrl+-", viewer.ZoomOut),
                new("Actual size", "Ctrl+1", () => viewer.SetZoom(1.0)),
                new("Automatic zoom", "", () => SetFitMode(FitMode.Automatic)),
                new("Fit width", "Ctrl+2", () => SetFitMode(FitMode.FitWidth)),
                new("Fit page", "Ctrl+0", () => SetFitMode(FitMode.FitPage)),
                new("Single page", "", () => SetReadingLayout(ReadingLayout.Single)),
                new("Two pages", "", () => SetReadingLayout(ReadingLayout.Facing)),
                new("Toggle continuous scrolling", "", () =>
                {
                    viewer.SetReadingLayout(viewer.LayoutMode, !viewer.Paged);
                    UpdateFitToggles();
                }),
                new("Two pages with separate cover", "", () => SetReadingLayout(ReadingLayout.FacingWithCover)),
                new("Rotate counterclockwise", "Ctrl+Shift+R", viewer.RotateCounterClockwise),
                new("Rotate clockwise", "Ctrl+R", viewer.RotateClockwise),
                new("Close tab", "Ctrl+W", CloseCurrentTab),
            ]);
        }

        foreach (var recent in _state.Recents.Take(8))
        {
            string path = recent.Path;
            commands.Add(new PaletteCommand($"Open recent: {recent.DisplayName}", "", () => OpenOrActivate(path)));
        }

        if (_palette is null)
        {
            _palette = new CommandPalette();
            _palette.Dismiss += HideFindBar;
            PaletteHost.Children.Add(_palette);
        }
        _palette.Show(commands, pageNumber =>
            _activeViewer is { PageCount: > 0 } v && pageNumber >= 1 && pageNumber <= v.PageCount
                ? new PaletteCommand($"Go to page {pageNumber}", "", () => v.GoToPage(pageNumber - 1, recordHistory: true))
                : null);
        if (!alreadyOpen) FindBox.Text = "";
        _palette.Filter(FindBox.Text);
        FindBox.Focus(FocusState.Programmatic);
        FindBox.SelectAll();
    }

    // ---------------------------------------------------------------- drag & drop

    private void RootGrid_DragOver(object sender, DragEventArgs e)
    {
        if (e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            e.AcceptedOperation = DataPackageOperation.Link;
        }
    }

    private async void RootGrid_Drop(object sender, DragEventArgs e)
    {
        if (!e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            return;
        }
        var items = await e.DataView.GetStorageItemsAsync();
        foreach (var item in items)
        {
            if (item is Windows.Storage.StorageFile file &&
                file.FileType.Equals(".pdf", StringComparison.OrdinalIgnoreCase))
            {
                OpenOrActivate(file.Path);
            }
        }
    }

    // ---------------------------------------------------------------- recents

    private readonly ThumbnailCache _thumbnails = new(StateDirOverride);

    /// <summary>How many cards the homepage grid shows (page-1 thumbnails are cached to disk).</summary>
    private const int MaxRecentCards = 18;

    private void PopulateRecents()
    {
        var recents = _state.Recents.Take(MaxRecentCards).ToList();
        bool any = recents.Count > 0;
        RecentsHeader.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        RecentThumbs.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        EmptyState.Visibility = any ? Visibility.Collapsed : Visibility.Visible;

        var cards = recents.Select(r => new RecentCard(r.Path, r.DisplayName)).ToList();
        RecentThumbs.ItemsSource = cards;

        // With thumbnails disabled the cards keep their document glyph; with
        // them enabled each card swaps its glyph for the page-1 render as the
        // (disk-cached) bitmap arrives.
        if (_state.Settings.ShowRecentThumbnails)
        {
            foreach (var card in cards)
            {
                _ = LoadThumbnailAsync(card);
            }
        }
    }

    private async Task LoadThumbnailAsync(RecentCard card)
    {
        byte[]? png = await _thumbnails.GetAsync(card.Path);
        if (png is null)
        {
            return;
        }
        // Decode on the UI thread into a BitmapImage.
        var bitmap = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage();
        using (var stream = new Windows.Storage.Streams.InMemoryRandomAccessStream())
        {
            using (var writer = new Windows.Storage.Streams.DataWriter(stream))
            {
                writer.WriteBytes(png);
                await writer.StoreAsync();
                await writer.FlushAsync();
                writer.DetachStream();
            }
            stream.Seek(0);
            await bitmap.SetSourceAsync(stream);
        }
        // The card sizes its page box from the bitmap's pixel dimensions, which
        // are only known once decoding finishes. SetSourceAsync normally
        // completes after decode; re-assign on ImageOpened in case it doesn't.
        bitmap.ImageOpened += (_, _) => card.Thumbnail = bitmap;
        card.Thumbnail = bitmap;
    }

    private async void RecentThumbs_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is RecentCard card)
        {
            if (File.Exists(card.Path))
            {
                OpenOrActivate(card.Path);
            }
            else
            {
                var choice = await ShowDialogAsync(new ContentDialog
                {
                    Title = "Can’t find this PDF",
                    Content = $"Select the same document in its new location to keep your bookmarks and reading position.\n\n{card.Path}",
                    PrimaryButtonText = "Locate file…",
                    CloseButtonText = "Keep entry",
                });
                if (choice != ContentDialogResult.Primary) return;
                var picked = await FilePickerHost.PickOpenAsync(WinRT.Interop.WindowNative.GetWindowHandle(this), ".pdf");
                if (picked.Failed) WindowNotice.Show(null, FilePickerHost.FailureMessage, InfoBarSeverity.Error);
                if (picked.File is not { } file) return;
                if (!StringComparer.OrdinalIgnoreCase.Equals(file.Path, card.Path))
                {
                    if (!_state.RelocateRecent(card.Path, file.Path))
                    {
                        WindowNotice.Show(null, "That PDF already has reading history. Both entries have been kept.", InfoBarSeverity.Warning);
                        return;
                    }
                    _thumbnails.Forget(card.Path);
                    _store.Save(_state);
                    PopulateRecents();
                }
                OpenOrActivate(file.Path);
            }
        }
    }

    /// <summary>
    /// Right-click on a recent card: forget this one, or all of them.
    ///
    /// Removal also deletes the cached first-page thumbnail. That PNG is a
    /// picture of the document, so leaving it on disk would keep the contents of
    /// a file the user just asked Rune to forget.
    /// </summary>
    private void RecentCard_RightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: RecentCard card })
        {
            return;
        }
        e.Handled = true;

        var forget = new MenuFlyoutItem { Text = "Remove from recents", Icon = new SymbolIcon(Symbol.Remove) };
        // Bookmarks hang off the recent entry, so forgetting the file forgets
        // them. Say so rather than discovering it later.
        int bookmarks = _state.FindRecent(card.Path)?.Bookmarks.Count ?? 0;
        if (bookmarks > 0)
        {
            forget.Text = bookmarks == 1
                ? "Remove from recents (discards 1 bookmark)"
                : $"Remove from recents (discards {bookmarks} bookmarks)";
        }
        forget.Click += (_, _) =>
        {
            _state.ForgetRecent(card.Path);
            _closedTabs.RemoveAll(path => string.Equals(path, card.Path, StringComparison.OrdinalIgnoreCase));
            _thumbnails.Forget(card.Path);
            _store.Save(_state);
            PopulateRecents();
        };

        var forgetAll = new MenuFlyoutItem { Text = "Clear all recent documents", Icon = new SymbolIcon(Symbol.Clear) };
        forgetAll.Click += async (_, _) =>
        {
            int count = _state.Recents.Sum(r => r.Bookmarks.Count) + _state.SavedBookmarks.Values.Sum(list => list.Count);
            var choice = await ShowDialogAsync(new ContentDialog
            {
                Title = "Clear recent documents?",
                Content = $"Remove {_state.Recents.Count} recent entries and their thumbnails. Your PDFs stay on disk." +
                    (count > 0 ? $"\n\nRune has {count} saved bookmarks. Keeping them also retains the paths of bookmarked files." : ""),
                PrimaryButtonText = count > 0 ? "Keep bookmarks" : "Clear history",
                SecondaryButtonText = count > 0 ? "Also delete bookmarks" : null,
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Close,
            });
            if (choice == ContentDialogResult.None) return;
            _state.ForgetAllRecents(keepBookmarks: choice == ContentDialogResult.Primary);
            if (choice == ContentDialogResult.Secondary)
                foreach (var open in AllDocumentViews()) open.ClearBookmarks();
            _closedTabs.Clear();
            _thumbnails.ForgetAll();
            _store.Save(_state);
            PopulateRecents();
        };

        var flyout = new MenuFlyout();
        flyout.Items.Add(forget);
        flyout.Items.Add(new MenuFlyoutSeparator());
        flyout.Items.Add(forgetAll);
        var target = (FrameworkElement)sender;
        flyout.ShowAt(target, e.GetPosition(target));
    }

    // ---------------------------------------------------------------- accelerators

    private async void CycleTab(bool previous)
    {
        if (_activeViewer is { } viewer) await viewer.CommitTextAsync();
        int next = ReadingShortcuts.AdjacentTab(Tabs.SelectedIndex, Tabs.TabItems.Count, previous);
        if (next < 0) return;
        _showHome = false;
        Tabs.SelectedIndex = next;
        UpdateStartPageVisibility();
    }

    private void ReopenClosedTab()
    {
        while (_closedTabs.Count > 0)
        {
            string path = _closedTabs[^1];
            _closedTabs.RemoveAt(_closedTabs.Count - 1);
            if (AllDocumentViews().Any(v => string.Equals(v.FilePath, path, StringComparison.OrdinalIgnoreCase)))
                continue;
            if (File.Exists(path)) OpenOrActivate(path);
            else ShowError("The closed document is no longer available.");
            return;
        }
    }

    private void PageMenuItem_Click(object sender, RoutedEventArgs e) => FocusPageNumber();

    private void FocusPageNumber()
    {
        if (!PageBox.IsEnabled) return;
        PageBox.Focus(FocusState.Keyboard);
        if (FocusManager.GetFocusedElement(Content.XamlRoot) is TextBox editor)
            editor.SelectAll();
    }

    private void PageBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key is VirtualKey.Enter or VirtualKey.Escape)
        {
            e.Handled = true;
            _activeViewer?.Focus(FocusState.Programmatic);
        }
    }

    private void RegisterAccelerators()
    {
        AddAccelerator(VirtualKey.Add, VirtualKeyModifiers.Control, () => _activeViewer?.ZoomIn());
        AddAccelerator((VirtualKey)0xBB, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift, () => _activeViewer?.ZoomIn());
        AddAccelerator((VirtualKey)0xBB, VirtualKeyModifiers.Control, () => _activeViewer?.ZoomIn());
        AddAccelerator(VirtualKey.Subtract, VirtualKeyModifiers.Control, () => _activeViewer?.ZoomOut());
        AddAccelerator((VirtualKey)0xBD, VirtualKeyModifiers.Control, () => _activeViewer?.ZoomOut());
        AddAccelerator(VirtualKey.Number0, VirtualKeyModifiers.Control, () => SetFitMode(FitMode.FitPage));
        AddAccelerator(VirtualKey.Number1, VirtualKeyModifiers.Control, () => _activeViewer?.SetZoom(1.0));
        AddAccelerator(VirtualKey.Number2, VirtualKeyModifiers.Control, () => SetFitMode(FitMode.FitWidth));
        AddAccelerator(VirtualKey.Left, VirtualKeyModifiers.Menu, () => _activeViewer?.GoBack());
        AddAccelerator(VirtualKey.Right, VirtualKeyModifiers.Menu, () => _activeViewer?.GoForward());
        AddAccelerator(VirtualKey.W, VirtualKeyModifiers.Control, CloseCurrentTab, requiresDocument: false);
        AddAccelerator(VirtualKey.F4, VirtualKeyModifiers.Control, CloseCurrentTab, requiresDocument: false);
        AddAccelerator(VirtualKey.G, VirtualKeyModifiers.Control, FocusPageNumber);
        AddAccelerator(VirtualKey.N, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift, FocusPageNumber);
        AddAccelerator(VirtualKey.A, VirtualKeyModifiers.Control,
            () => _ = _activeViewer?.SelectCurrentPageTextAsync(), skipWhenTextInputFocused: true);
        AddAccelerator(VirtualKey.F, VirtualKeyModifiers.Control, ShowFindBar);
        AddAccelerator(VirtualKey.F10, VirtualKeyModifiers.Shift, () => _activeViewer?.ShowReadingMenu(), skipWhenTextInputFocused: true);
        AddAccelerator(VirtualKey.Application, VirtualKeyModifiers.None, () => _activeViewer?.ShowReadingMenu(), skipWhenTextInputFocused: true);
        AddAccelerator(VirtualKey.F3, VirtualKeyModifiers.None, () => StepHit(+1));
        AddAccelerator(VirtualKey.F3, VirtualKeyModifiers.Shift, () => StepHit(-1));
        AddAccelerator(VirtualKey.P, VirtualKeyModifiers.Control, () => _ = PrintAsync());
        AddAccelerator(VirtualKey.D, VirtualKeyModifiers.Control, () => _ = ShowPropertiesAsync());
        AddAccelerator(VirtualKey.H, VirtualKeyModifiers.Menu,
            () => _activeViewer?.SetReadingTool(true), skipWhenTextInputFocused: true);
        AddAccelerator(VirtualKey.V, VirtualKeyModifiers.Menu,
            () => _activeViewer?.SetReadingTool(false), skipWhenTextInputFocused: true);
        AddAccelerator(VirtualKey.X, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift,
            () => _activeViewer?.MarkupSelection(MarkupKind.Strikeout), skipWhenTextInputFocused: true);
        AddAccelerator(VirtualKey.H, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift,
            () => ToolButton_Click(AnnotationTool.Highlighter), skipWhenTextInputFocused: true);
        AddAccelerator(VirtualKey.Number6, VirtualKeyModifiers.Control,
            () => ToolButton_Click(AnnotationTool.Note), skipWhenTextInputFocused: true);
        AddAccelerator(VirtualKey.H, VirtualKeyModifiers.Control, () => _activeViewer?.MarkupSelection(MarkupKind.Highlight), skipWhenTextInputFocused: true);
        AddAccelerator(VirtualKey.T, VirtualKeyModifiers.Control, () => OpenButton_Click(this, null!), requiresDocument: false);
        AddAccelerator(VirtualKey.T, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift, ReopenClosedTab, requiresDocument: false);
        AddAccelerator(VirtualKey.S, VirtualKeyModifiers.Control, () => _ = SaveActiveAsync());
        AddAccelerator(VirtualKey.S, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift, () => _ = SaveAsActiveAsync());

        // Moved off the old CommandBar buttons when the header was slimmed down.
        AddAccelerator(VirtualKey.F9, VirtualKeyModifiers.None, () => SidebarButton_Click(this, null!));
        AddAccelerator(VirtualKey.R, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift,
            () => _activeViewer?.RotateCounterClockwise());
        AddAccelerator(VirtualKey.Z, VirtualKeyModifiers.Control, () => _ = CurrentView?.UndoAsync(), skipWhenTextInputFocused: true);
        AddAccelerator(VirtualKey.Y, VirtualKeyModifiers.Control, () => _ = CurrentView?.RedoAsync(), skipWhenTextInputFocused: true);

        AddTextFormattingAccelerators();

        // Available even with no document open.
        AddAccelerator(VirtualKey.O, VirtualKeyModifiers.Control, () => OpenButton_Click(this, null!), requiresDocument: false);
        AddAccelerator(VirtualKey.K, VirtualKeyModifiers.Control, ShowPalette, requiresDocument: false);
        AddAccelerator(VirtualKey.F1, VirtualKeyModifiers.None, () => _ = ShowShortcutsAsync(), requiresDocument: false);
        // Ctrl+? — GNOME's other shortcuts-window binding (Shift+/ = ? on US layouts).
        AddAccelerator((VirtualKey)0xBF, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift,
            () => _ = ShowShortcutsAsync(), requiresDocument: false);
        AddAccelerator(VirtualKey.F11, VirtualKeyModifiers.None, ToggleFullScreen, requiresDocument: false);
        // Escape peels off one layer at a time, outermost first.
        AddAccelerator(VirtualKey.Escape, VirtualKeyModifiers.None, () =>
        {
            if (Presenting)
            {
                ExitPresentation();
            }
            else if (_palette is { IsOpen: true })
            {
                HideFindBar();
            }
            else if (EditMenu.IsOpen)
            {
                EditMenu.Hide();
            }
            else if (IsToolOptionsOpen)
            {
                HideToolOptions(); // close the panel but keep the tool armed
            }
            else if (_activeViewer?.IsEditingText == true)
            {
                _ = _activeViewer.CommitTextAsync();
            }
            else if (_activeViewer?.IsFormFieldFocused == true)
            {
                _activeViewer.KillFormFocus();
            }
            else if (FindBar.Visibility == Visibility.Visible)
            {
                HideFindBar();
            }
            else if (_activeViewer?.CancelStampPlacement() == true)
            {
                // Abandon a half-drawn placement before disarming the tool.
            }
            else if (_activeViewer?.ClearObjectSelection() == true)
            {
                // Deselect a placed object before disarming anything.
            }
            else if (_activeViewer?.ActiveTool is not (null or AnnotationTool.None))
            {
                _activeViewer?.ClearPendingStamp();
                SetActiveTool(AnnotationTool.None); // finally, put the tool away
            }
            else if (_readingFullScreen)
            {
                ToggleFullScreen();
            }
        }, requiresDocument: false);

        // Delete removes the selected picture or text box. Guarded on there
        // being one, so Delete keeps deleting pages when the sidebar has focus.
        AddAccelerator(VirtualKey.Delete, VirtualKeyModifiers.None, () =>
        {
            if (_activeViewer?.HasSelectedObject == true)
            {
                _activeViewer.DeleteSelectedObject();
            }
        }, skipWhenTextInputFocused: true);

        // Ctrl+C/X/V must fall through to focused text boxes (find box, page box).
        AddAccelerator(VirtualKey.C, VirtualKeyModifiers.Control, CopySelection, skipWhenTextInputFocused: true);
        AddAccelerator(VirtualKey.X, VirtualKeyModifiers.Control,
            () => CurrentView?.TryCopyPages(cut: true), skipWhenTextInputFocused: true);
        AddAccelerator(VirtualKey.V, VirtualKeyModifiers.Control,
            () => CurrentView?.TryPastePages(), skipWhenTextInputFocused: true);
    }

    /// <summary>
    /// Registers one chord, with up to three meanings depending on where the
    /// caret is.
    /// </summary>
    /// <param name="action">
    /// What the chord does to the document. Null for a chord that only ever
    /// means something to a caret, like Ctrl+U.
    /// </param>
    /// <param name="textBoxAction">
    /// What it does while a text box is open. Ctrl+B has to bold the words
    /// rather than bookmark the page, and Ctrl+R align them right rather than
    /// rotate the document.
    /// </param>
    /// <param name="formFieldAction">
    /// What it does while a PDF form field has focus. Same reasoning: filling in
    /// a form and reaching for Ctrl+B must not flip night mode.
    /// </param>
    private void AddAccelerator(
        VirtualKey key, VirtualKeyModifiers modifiers, Action? action,
        bool requiresDocument = true, bool skipWhenTextInputFocused = false,
        Action? textBoxAction = null, Action? formFieldAction = null)
    {
        var accelerator = new KeyboardAccelerator { Key = key, Modifiers = modifiers };
        accelerator.Invoked += (_, args) =>
        {
            if (DialogHost.IsOpen || (PaletteOpen && key is not (VirtualKey.Escape or VirtualKey.F or VirtualKey.K))) return;
            if (Presenting)
            {
                if (key is VirtualKey.Escape or VirtualKey.F11 or VirtualKey.L) ExitPresentation();
                args.Handled = true;
                return;
            }
            if (requiresDocument && (_showHome || _activeViewer is null)) return;
            if (_activeViewer?.TryPageMenuShortcut(key, modifiers) == true)
            {
                args.Handled = true;
                return;
            }
            if (key is VirtualKey.A or VirtualKey.Delete or VirtualKey.Application or VirtualKey.F10 && CurrentView?.IsSidebarListFocused() == true)
                return; // the ListView owns selection and page deletion
            switch (ReadingShortcuts.Route(_activeViewer?.IsEditingText == true,
                _activeViewer?.IsFormFieldFocused == true, IsTextInputFocused(),
                textBoxAction is not null, formFieldAction is not null, skipWhenTextInputFocused))
            {
                case ReadingShortcuts.Target.TextBox: textBoxAction!(); break;
                case ReadingShortcuts.Target.Form: formFieldAction!(); break;
                case ReadingShortcuts.Target.Document when action is not null: action(); break;
                default: return;
            }
            args.Handled = true;
        };
        ((UIElement)Content).KeyboardAccelerators.Add(accelerator);
    }

    /// <summary>
    /// True when keystrokes belong to something that is taking text, so the
    /// document's own navigation must stand down.
    ///
    /// A focused PDF form field counts: it is a text input that happens to be
    /// drawn by PDFium rather than by XAML, so without this arrows would scroll
    /// the page instead of moving the caret, and Backspace would do nothing.
    /// Every keyboard path (accelerators, vim keys, the tunneling navigation
    /// handler) gates on this one predicate.
    /// </summary>
    private bool IsTextInputFocused() =>
        FocusManager.GetFocusedElement(Content.XamlRoot) is TextBox or NumberBox or AutoSuggestBox or PasswordBox
        || _activeViewer?.IsFormFieldFocused == true;

    // ---------------------------------------------------------------- vim-style keys

    private void Content_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Handled || _activeViewer is null || _showHome || Presenting || PaletteOpen || IsTextInputFocused())
        {
            return;
        }

        bool shift = IsKeyDown(VirtualKey.Shift);
        if (IsKeyDown(VirtualKey.Control) || IsKeyDown(VirtualKey.Menu))
        {
            return; // modified combos belong to the KeyboardAccelerators
        }

        // Space pages here in the BUBBLING phase (not PreviewKeyDown) so a
        // focused button keeps its Space-to-activate accessibility behavior.
        if (e.Key == VirtualKey.Space)
        {
            _activeViewer.ScrollByViewport(shift ? -0.9 : +0.9);
            e.Handled = true;
            return;
        }

        if (!_state.Settings.VimKeys)
        {
            return;
        }

        switch (e.Key)
        {
            case VirtualKey.J:
                _activeViewer.ScrollByLines(+3);
                break;
            case VirtualKey.K:
                _activeViewer.ScrollByLines(-3);
                break;
            case VirtualKey.H:
                _activeViewer.ScrollHorizontally(-1);
                break;
            case VirtualKey.L:
                _activeViewer.ScrollHorizontally(+1);
                break;
            case VirtualKey.N:
                // Next search hit while a search is active, else next page.
                if (_searchHits.Count > 0)
                {
                    StepHit(shift ? -1 : +1);
                }
                else if (!shift)
                {
                    _activeViewer.StepPage(+1);
                }
                break;
            case VirtualKey.P:
                _activeViewer.StepPage(-1);
                break;
            case VirtualKey.G when shift:
                _activeViewer.GoToPage(_activeViewer.PageCount - 1, recordHistory: true);
                break;
            case VirtualKey.G:
                // "gg" = go to first page (two presses within 500 ms).
                if ((DateTime.UtcNow - _lastGPress).TotalMilliseconds < 500)
                {
                    _activeViewer.GoToPage(0, recordHistory: true);
                    _lastGPress = DateTime.MinValue;
                }
                else
                {
                    _lastGPress = DateTime.UtcNow;
                }
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    /// <summary>
    /// Standard navigation — always on, matching Evince/GNOME Papers: arrows
    /// scroll/page, PageUp/Down step viewports, Home/End jump. Tunneling so
    /// the tab strip and toolbar can't swallow the keys; text inputs and the
    /// sidebar's own lists are explicitly excluded.
    /// </summary>
    private void Content_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Handled)
        {
            return;
        }

        if (DialogHost.IsOpen || PaletteOpen) return;
        // Intercept before TabView or a focused PDF field processes Tab.
        if (e.Key == VirtualKey.Tab && IsKeyDown(VirtualKey.Control) && !IsKeyDown(VirtualKey.Menu))
        {
            if (!Presenting) CycleTab(IsKeyDown(VirtualKey.Shift));
            e.Handled = true;
            return;
        }

        // Presentation owns navigation. Esc and Ctrl+L exit via accelerators.
        if (Presenting)
        {
            switch (e.Key)
            {
                case VirtualKey.Right:
                case VirtualKey.Down:
                case VirtualKey.Space:
                case VirtualKey.PageDown:
                    _presentation?.Next();
                    e.Handled = true;
                    break;
                case VirtualKey.Left:
                case VirtualKey.Up:
                case VirtualKey.PageUp:
                    _presentation?.Prev();
                    e.Handled = true;
                    break;
            }
            return;
        }

        // The highlight menu and color sliders own navigation keys while open.
        if (_activeViewer is null || _activeViewer.HighlightControlsOpen || _showHome || IsTextInputFocused())
        {
            return;
        }
        if (IsKeyDown(VirtualKey.Menu)) return;
        // Sidebar thumbnails/outline/bookmarks keep their own arrow navigation.
        if (FocusManager.GetFocusedElement(Content.XamlRoot)
            is Microsoft.UI.Xaml.Controls.Primitives.SelectorItem or TreeViewItem)
        {
            return;
        }

        bool ctrl = IsKeyDown(VirtualKey.Control);
        bool shift = IsKeyDown(VirtualKey.Shift);
        if (ctrl && shift) return;
        if ((ctrl || shift) && e.Key is VirtualKey.PageUp or VirtualKey.PageDown)
        {
            int delta = (e.Key == VirtualKey.PageUp ? -1 : 1) * (shift ? 10 : 1);
            if (shift) _activeViewer.GoToPage(_activeViewer.CurrentPage + delta, recordHistory: true);
            else _activeViewer.StepPage(delta);
            e.Handled = true;
            return;
        }
        if (ctrl && e.Key is not (VirtualKey.Home or VirtualKey.End)) return;
        switch (e.Key)
        {
            case VirtualKey.Up:
                _activeViewer.ScrollByLines(-3);
                break;
            case VirtualKey.Down:
                _activeViewer.ScrollByLines(+3);
                break;
            case VirtualKey.Left:
                _activeViewer.StepPage(-1);
                break;
            case VirtualKey.Right:
                _activeViewer.StepPage(+1);
                break;
            case VirtualKey.PageUp:
                _activeViewer.ScrollByViewport(-0.9);
                break;
            case VirtualKey.PageDown:
                _activeViewer.ScrollByViewport(+0.9);
                break;
            case VirtualKey.Home:
                _activeViewer.GoToPage(0, recordHistory: true);
                break;
            case VirtualKey.End:
                _activeViewer.GoToPage(_activeViewer.PageCount - 1, recordHistory: true);
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    private static bool IsKeyDown(VirtualKey key) =>
        Microsoft.UI.Input.InputKeyboardSource
            .GetKeyStateForCurrentThread(key)
            .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

    private void CloseCurrentTab()
    {
        if (_showHome)
        {
            HomeButton_Click(this, null!);
            return;
        }
        if (Tabs.SelectedItem is TabViewItem tab)
        {
            _ = CloseTabWithPromptAsync(tab);
        }
    }

    // ---------------------------------------------------------------- find in document


    private void SearchRow_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        bool wrap = e.NewSize.Width < 680;
        Grid.SetRow(QueryControls, wrap ? 1 : 0);
        Grid.SetColumn(QueryControls, wrap ? 0 : 1);
        Grid.SetColumnSpan(QueryControls, wrap ? 2 : 1);
    }

    private void ShowFindBar()
    {
        if (CurrentView is not { IsDocumentLoaded: true })
        {
            return;
        }
        bool opening = FindBar.Visibility != Visibility.Visible;
        _palette?.Hide();
        FindBar.Visibility = Visibility.Visible;
        CommandsTab.IsChecked = false;
        DocumentTab.IsEnabled = true;
        DocumentTab.IsChecked = true;
        DocumentActions.Visibility = Visibility.Visible;
        FindPrev.IsEnabled = FindNext.IsEnabled = _searchHits.Count > 1;
        FindBox.PlaceholderText = "Find in document";
        // Prefill from the selection BEFORE SelectAll, so typing replaces it.
        if (opening && _activeViewer?.HasSelection == true)
        {
            FindBox.Text = _activeViewer.SelectedText.Split('\n')[0].Trim();
        }
        FindBox.Focus(FocusState.Programmatic);
        FindBox.SelectAll();
        if (!string.IsNullOrEmpty(FindBox.Text))
        {
            RunSearch();
        }
    }

    private void HideFindBar()
    {
        if (FindBar.Visibility != Visibility.Visible)
        {
            return;
        }
        FindBar.Visibility = Visibility.Collapsed;
        if (PaletteOpen) FindBox.Text = "";
        _palette?.Hide();
        ResetDocumentSearch();
    }

    private void ResetDocumentSearch()
    {
        _searchCts?.Cancel();
        _searchCts = null;
        DocumentResults.Visibility = Visibility.Collapsed;
        DocumentResults.ItemsSource = null;
        FindPrev.IsEnabled = FindNext.IsEnabled = false;
        _activeViewer?.ClearSearch();
        _searchHits.Clear();
        _activeHitIndex = -1;
        FindCount.Text = "";
    }

    private void FindClose_Click(object sender, RoutedEventArgs e) => HideFindBar();
    private void FindBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (FindBar.Visibility != Visibility.Visible) return;
        if (PaletteOpen) _palette!.Filter(FindBox.Text);
        else RunSearch();
    }

    private void DocumentResult_Click(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not SearchHit hit || _activeViewer?.PageCount <= hit.PageIndex) return;
        int index = _searchHits.IndexOf(hit);
        if (index < 0) return;
        _activeHitIndex = index;
        _activeViewer?.HighlightHit(hit);
        UpdateFindCount();
    }
    private void MatchCase_Click(object sender, RoutedEventArgs e) => RunSearch();
    private void FindNext_Click(object sender, RoutedEventArgs e) => StepHit(+1);
    private void FindPrev_Click(object sender, RoutedEventArgs e) => StepHit(-1);

    private void FindBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (PaletteOpen) { _palette!.HandleKey(e); return; }
        if (e.Key == VirtualKey.Enter)
        {
            bool shift = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift)
                .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
            StepHit(shift ? -1 : +1);
            e.Handled = true;
        }
    }

    private async void RunSearch()
    {
        if (PaletteOpen || FindBar.Visibility != Visibility.Visible) return;
        string query = FindBox.Text;
        if (string.IsNullOrEmpty(query) || _activeViewer is not { } viewer ||
            CurrentView is null || viewer.Document is not { } document)
        {
            ResetDocumentSearch();
            return;
        }
        ResetDocumentSearch();
        var cts = new CancellationTokenSource();
        _searchCts = cts;
        FindCount.Text = "Searching…";
        DocumentResults.ItemsSource = _searchHits;

        try
        {
            await Task.Delay(200, cts.Token); // debounce rapid typing
            bool matchCase = MatchCaseButton.IsChecked == true;
            // Route each page's search through the viewer's render thread at
            // Background priority: visible tiles always outrank the sweep.
            var search = new DocumentSearch(document, query, matchCase, wholeWord: false,
                workQueue: viewer.WorkQueue);

            await search.RunAsync(
                onPageHits: hits => DispatcherQueue.TryEnqueue(() =>
                {
                    if (_searchCts != cts || viewer != _activeViewer || document != viewer.Document || cts.IsCancellationRequested)
                    {
                        return; // superseded by a newer query
                    }
                    foreach (var hit in hits) _searchHits.Add(hit);
                    viewer.AppendSearchResults(hits);
                    if (_activeHitIndex < 0 && _searchHits.Count > 0)
                    {
                        DocumentResults.Visibility = Visibility.Visible;
                        _activeHitIndex = 0;
                        viewer.HighlightHit(_searchHits[0]);
                    }
                    UpdateFindCount();
                }),
                onProgress: null,
                cts.Token);

            DispatcherQueue.TryEnqueue(() =>
            {
                if (_searchCts == cts && _searchHits.Count == 0)
                {
                    FindCount.Text = "No results";
                }
            });
        }
        catch (OperationCanceledException)
        {
            // Superseded query; ignore.
        }
    }

    private void StepHit(int delta)
    {
        int n = _searchHits.Count;
        if (n == 0)
        {
            return;
        }
        _activeHitIndex = ((_activeHitIndex + delta) % n + n) % n;
        _activeViewer?.HighlightHit(_searchHits[_activeHitIndex]);
        UpdateFindCount();
    }

    private void UpdateFindCount()
    {
        int n = _searchHits.Count;
        FindPrev.IsEnabled = FindNext.IsEnabled = n > 1;
        if (_activeHitIndex >= 0 && DocumentResults.SelectedIndex != _activeHitIndex)
        {
            DocumentResults.SelectedIndex = _activeHitIndex;
            if (DocumentResults.SelectedItem is { } selected) DocumentResults.ScrollIntoView(selected);
        }
        FindCount.Text = n == 0 ? "" : $"{_activeHitIndex + 1} of {n}";
    }

    private void CopySelection()
    {
        // Sidebar-focused Ctrl+C means "copy PAGES"; otherwise copy text.
        if (CurrentView is { } view && view.TryCopyPages(cut: false))
        {
            return;
        }
        string text = _activeViewer?.SelectedText ?? "";
        if (!string.IsNullOrEmpty(text))
        {
            var package = new DataPackage();
            package.SetText(text);
            Clipboard.SetContent(package);
        }
    }

    // ---------------------------------------------------------------- errors + external open

    internal async Task LoadDocumentAsync(string path, int? initialPage = null, double? initialZoom = null)
    {
        if (!File.Exists(path))
        {
            ShowError($"File not found: {path}");
            UpdateStartPageVisibility();
            return;
        }
        path = Path.GetFullPath(path);
        if (initialZoom is double zoom && (!double.IsFinite(zoom) || zoom <= 0)) initialZoom = null;
        OpenOrActivate(path, initialZoom);

        // Await the specific tab's in-flight load before the next activation
        // or initial page/zoom override can change its reading position.
        if (CurrentView is not { } view ||
            !string.Equals(view.FilePath, path, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        await view.EnsureLoadedAsync(null);
        if (!view.IsDocumentLoaded || view.LoadError is not null) return;

        if (initialZoom is double z && view.Viewer.Zoom != z)
        {
            view.Viewer.SetZoom(z);
        }
        if (initialPage is int p && p > 0)
        {
            view.Viewer.GoToPage(p - 1);
        }
    }

    // ---------------------------------------------------------------- forms / flatten / signatures

    /// <summary>
    /// Shows a standing notice for things the user needs to know about the
    /// document itself: an XFA form Rune cannot fill, or the presence of
    /// digital signatures.
    /// </summary>
    private void UpdateDocumentNotice(PdfViewer viewer)
    {
        if (CurrentView is not { } view)
        {
            return;
        }

        // Both notices describe a property of the document, not an event, so
        // they carry a dismiss key: this method runs again on every tab load,
        // page edit and flatten, and without one a notice the user closed would
        // immediately reappear.
        if (viewer.IsXfaForm)
        {
            // Saying nothing here is the worst option: the fields are visible,
            // so the user types into them and nothing happens.
            view.ShowNotice(
                "XFA form",
                "Rune cannot fill this XFA form." + (view.SignatureCount > 0 ?
                    " It also contains digital signatures. Saving changes can invalidate them. Rune does not verify signatures." : ""),
                InfoBarSeverity.Warning,
                dismissKey: "xfa");
            return;
        }

        int signatures = view.SignatureCount;
        if (signatures > 0)
        {
            view.ShowNotice(
                signatures == 1 ? "Digitally signed" : $"{signatures} digital signatures",
                "Saving changes can invalidate signatures. Rune does not verify them. Use Save As to keep the original.",
                InfoBarSeverity.Warning,
                dismissKey: "signatures");
        }
    }

    private async void FlattenMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentView is not { IsDocumentLoaded: true, LoadError: null } view || view.Viewer.Document is not { } document)
        {
            return;
        }

        if (!await view.Viewer.CommitTextAsync()) return;
        // Flatten is irreversible in the file and clears the undo history, so
        // it always asks — and says plainly what will be lost.
        var confirm = new ContentDialog
        {
            Title = "Flatten annotations?",
            Content = "Highlights, notes, ink and filled form fields become part of the page. "
                    + "They can no longer be edited, moved or deleted, and this cannot be undone.\n\n"
                    + "Flatten a copy to keep this document editable. Flattening this document clears undo history and takes effect on disk when you save.",
            PrimaryButtonText = "Flatten a copy…",
            SecondaryButtonText = "Flatten this document",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
        };
        var choice = await ShowDialogAsync(confirm);
        if (choice == ContentDialogResult.None) return;
        try
        {
            view.Viewer.KillFormFocus();
            string? path = null;
            FlattenReport? report;
            if (choice == ContentDialogResult.Primary)
            {
                var picked = await FilePickerHost.PickSaveAsync(
                    WinRT.Interop.WindowNative.GetWindowHandle(this),
                    Path.GetFileNameWithoutExtension(view.FilePath) + " (flattened)", "PDF document", ".pdf");
                if (picked.Failed) throw new IOException(FilePickerHost.FailureMessage);
                if (picked.File is not { } file) return;
                if (IsOpenDestination(file.Path)) throw new IOException("Choose a destination that is not open in Rune.");
                path = file.Path;
                report = await view.Viewer.RunOnRenderThreadAsync(PdfWorkPriority.Interactive,
                    () => document.SaveFlattenedCopy(file.Path));
            }
            else
            {
                report = await view.FlattenDocumentAsync();
                UpdateToolbarForActive();
            }
            if (report is null) return;
            if (report.FailedPages.Count > 0)
            {
                var pages = string.Join(", ", report.FailedPages.Take(12));
                if (report.FailedPages.Count > 12) pages += "…";
                string result = path != null ? "No copy was saved." : $"{report.Changed} pages changed.";
                view.ShowNotice("Flatten incomplete", $"Couldn’t flatten pages {pages}. {result}", InfoBarSeverity.Error);
            }
            else if (report.Changed == 0)
                view.ShowNotice(null, "Nothing to flatten.", InfoBarSeverity.Informational);
            else if (path != null) OpenOrActivate(path);
            else view.ShowNotice(null, $"Flattened {report.Changed} page{(report.Changed == 1 ? "" : "s")}. Save to write the changes.",
                InfoBarSeverity.Success);
        }
        catch (Exception ex)
        {
            view.ShowNotice("Flatten failed", ex.Message, InfoBarSeverity.Error);
        }
    }

    private async void SignaturesMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentView is not { IsDocumentLoaded: true, LoadError: null } view || view.Viewer.Document is not { } document)
        {
            return;
        }

        IReadOnlyList<PdfSignatureInfo> signatures;
        try
        {
            signatures = await view.Viewer.RunOnRenderThreadAsync(PdfWorkPriority.Interactive, document.GetSignatures);
        }
        catch (Exception ex)
        {
            ShowError($"Could not read signatures: {ex.Message}");
            return;
        }

        var panel = new StackPanel { Spacing = 12, MinWidth = 420 };

        // This disclaimer is load-bearing, not boilerplate. Rune ships no
        // cryptography: it has not checked the certificate, the digest, trust
        // or revocation. Presenting any of the fields below as proof of
        // authenticity would mislead someone about a document they may be
        // relying on, so the limitation goes first and is never softened.
        panel.Children.Add(new TextBlock
        {
            Text = "Rune reports what the document claims. It does not verify signatures — "
                 + "the certificate, the signer's identity and revocation status are all unchecked. "
                 + "Use Adobe Acrobat or a dedicated validator to confirm a signature is genuine.",
            Style = (Style)Application.Current.Resources["CautionTextStyle"],
        });

        foreach (var signature in signatures)
        {
            panel.Children.Add(new Border { Style = (Style)Application.Current.Resources["FlyoutSeparatorStyle"] });

            var rows = new StackPanel { Spacing = 4 };
            rows.Children.Add(new TextBlock
            {
                Text = $"Signature {signature.Index + 1}",
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            });

            AddSignatureRow(rows, "Reason", string.IsNullOrWhiteSpace(signature.Reason) ? "—" : signature.Reason);
            AddSignatureRow(rows, "Signed", signature.SignedAt?.ToString("f") ?? (string.IsNullOrWhiteSpace(signature.SignedAtRaw) ? "—" : signature.SignedAtRaw));
            AddSignatureRow(rows, "Format", string.IsNullOrWhiteSpace(signature.SubFilter) ? "—" : signature.SubFilter);
            AddSignatureRow(rows, "Coverage", signature.Coverage switch
            {
                SignatureCoverage.CoversWholeFile => "Signed byte range covers the whole file",
                SignatureCoverage.LeavesContentUnsigned => "Part of this file is outside the signed range — it was changed or added after signing",
                _ => "Could not read the signed byte range",
            });
            if (signature.IsCertifying)
            {
                AddSignatureRow(rows, "Certified", $"Author signature, DocMDP level {signature.DocMdpPermission}");
            }

            panel.Children.Add(rows);
        }

        await ShowDialogAsync(new ContentDialog
        {
            Title = signatures.Count == 1 ? "Signature details" : $"Signature details ({signatures.Count})",
            Content = new ScrollViewer { Content = panel, MaxHeight = 460 },
            CloseButtonText = "Close",
        });
    }

    private static void AddSignatureRow(Panel parent, string label, string value)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row.Children.Add(new TextBlock
        {
            Text = label,
            Width = 90,
            Style = (Style)Application.Current.Resources["SecondaryTextStyle"],
        });
        row.Children.Add(new TextBlock { Text = value, TextWrapping = TextWrapping.Wrap, MaxWidth = 320 });
        parent.Children.Add(row);
    }

    /// <summary>
    /// The app's single notice channel.
    ///
    /// Routes to the active document's own notice host so the card floats over
    /// the page rather than across the sidebar; falls back to the window-level
    /// host for messages that arrive with no document open (startup problems,
    /// a missing recent file, background failures).
    /// </summary>
    private void ShowNotice(string message, InfoBarSeverity severity, string? title = null, string? dismissKey = null)
    {
        if (CurrentView is { IsDocumentLoaded: true, LoadError: null } view)
        {
            WindowNotice.Clear();
            view.ShowNotice(title, message, severity, dismissKey);
            return;
        }
        WindowNotice.Show(title, message, severity, dismissKey);
    }

    private void ShowError(string message) => ShowNotice(message, InfoBarSeverity.Error);

    /// <summary>Surfaces a background/unhandled failure (called by App's safety net).</summary>
    internal void ReportBackgroundError(string message) =>
        ShowError($"Something went wrong: {message}");

    /// <summary>
    /// Shows a dialog through <see cref="DialogHost"/> so two can never overlap,
    /// filling in XamlRoot and theme centrally. Every ContentDialog in this
    /// window goes through here.
    /// </summary>
    private Task<ContentDialogResult> ShowDialogAsync(ContentDialog dialog)
    {
        dialog.XamlRoot ??= Content.XamlRoot;
        // A ContentDialog is hosted in a popup outside the content tree, so it
        // does NOT inherit the theme ApplyTheme sets on Window.Content — it
        // follows the OS instead. Without this, choosing Light in Rune on a
        // dark-mode Windows gives a dark dialog over a light app. Same class of
        // bug as the caption buttons.
        dialog.RequestedTheme = ((FrameworkElement)Content).ActualTheme;
        return DialogHost.ShowAsync(dialog);
    }
}
