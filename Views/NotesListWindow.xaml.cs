using System.Diagnostics;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using StickyNotes.Controls;
using StickyNotes.Interop;
using StickyNotes.Models;
using StickyNotes.Services;
using Windows.Graphics;
using Windows.System;
using WinRT.Interop;
using AppBar = StickyNotes.Interop.AppBar;

namespace StickyNotes.Views;

/// <summary>The "Sticky Notes" list window: new note, search, cards for every note, settings.</summary>
public sealed partial class NotesListWindow : Window
{
    private const double DefaultWidth = 360;  // DIPs
    private const double DefaultHeight = 560;
    private const double MinWidth = 280;      // DIPs: room for the top bar's buttons and the inline editor's whole toolbar (floating or docked)

    private readonly IntPtr _hwnd;
    private readonly Dictionary<string, NoteCard> _cards = new();
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _boundsTimer;

    private readonly SolidColorBrush _bg = new(), _search = new(), _text = new(), _subtle = new(),
        _btnHover = new(), _btnPressed = new(), _sep = new(), _paper = new();
    private bool _initializingSettings;
    private readonly MinSizeHook _minSize;
    private readonly OverlappedPresenter _presenter;
    private readonly AppBar _appBar;
    private readonly DragRegion _drag;

    public NotesListWindow()
    {
        InitializeComponent();
        _hwnd = WindowNative.GetWindowHandle(this);

        _presenter = OverlappedPresenter.Create();
        _presenter.IsMaximizable = false;
        _presenter.IsMinimizable = true;
        // No system title bar (just the resizable border); our own drag area stands in for it.
        _presenter.SetBorderAndTitleBar(true, false);
        AppWindow.SetPresenter(_presenter);
        _drag = new DragRegion(AppWindow);
        _drag.Set(MainDragArea);
        Win32.ApplyNoteFrame(_hwnd);
        _minSize = new MinSizeHook(_hwnd, MinWidth, 320);
        _appBar = new AppBar(_hwnd, r => AppWindow.MoveAndResize(r));
        AppWindow.SetIcon(App.IconPath);

        SetupResources();
        Place();

        _boundsTimer = DispatcherQueue.CreateTimer();
        _boundsTimer.Interval = TimeSpan.FromMilliseconds(400);
        _boundsTimer.IsRepeating = false;
        _boundsTimer.Tick += (_, _) => SaveBounds();
        AppWindow.Changed += (_, a) =>
        {
            if (!(a.DidPositionChange || a.DidSizeChange)) return;
            _boundsTimer.Stop();
            _boundsTimer.Start();
        };

        var newAcc = new KeyboardAccelerator { Key = VirtualKey.N, Modifiers = VirtualKeyModifiers.Control };
        newAcc.Invoked += (_, e) => { e.Handled = true; NewNote(); };
        Root.KeyboardAccelerators.Add(newAcc);
        var findAcc = new KeyboardAccelerator { Key = VirtualKey.F, Modifiers = VirtualKeyModifiers.Control };
        findAcc.Invoked += (_, e) => { e.Handled = true; SearchBox.Focus(FocusState.Keyboard); };
        Root.KeyboardAccelerators.Add(findAcc);
        Root.KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;

        ApplyTheme();
        LoadNotes();
        // Cards move like blocks whenever others are added, removed, filtered, grow or shrink (see
        // AnimateMovedCards); a new card pops in once they've made room, a removed one fades away first.
        // Not on this first load, so opening the list doesn't animate every card in.
        CardsPanel.LayoutUpdated += (_, _) => AnimateMovedCards();
        _animateCards = true;
        // Settings slides in from the right over the list, and the list slides back in from the left.
        UiHelpers.SlideOnShowHide(MainPage, -24, 0, showMs: 260, hideMs: 200, showDelayMs: 130);
        UiHelpers.SlideOnShowHide(SettingsPage, 24, 0, showMs: 260, hideMs: 200, showDelayMs: 130);
        Root.Loaded += (_, _) => UiHelpers.NameButtonsFromTooltips(Root);

        NoteStore.Instance.NoteChanged += OnNoteChanged;
        NoteStore.Instance.NoteDeleted += OnNoteDeleted;
        ThemeService.ThemeChanged += ApplyTheme;
        Activated += OnActivated;
        Closed += (_, _) =>
        {
            _drag.Detach(); // layout can still run during close; the drag area must stop updating first
            _boundsTimer.Stop();
            foreach (var card in _cards.Values) card.Collapse();
            SaveBounds();
            _appBar.Undock(); // give the screen space back (the dock side is remembered for next time)
            NoteStore.Instance.NoteChanged -= OnNoteChanged;
            NoteStore.Instance.NoteDeleted -= OnNoteDeleted;
            ThemeService.ThemeChanged -= ApplyTheme;
        };
    }

    // ---------- window ----------

    private void Place()
    {
        double scale = Win32.ScaleFor(_hwnd);
        int w = (int)(DefaultWidth * scale), h = (int)(DefaultHeight * scale);
        var wa = DisplayArea.Primary.WorkArea;
        int x = wa.X + wa.Width / 2 - w - (int)(20 * scale), y = wa.Y + (wa.Height - h) / 3;

        var saved = NoteStore.Instance.GetSetting("listBounds")?.Split(',').Select(int.Parse).ToArray();
        if (saved is { Length: 4 }) (x, y, w, h) = (saved[0], saved[1], saved[2], saved[3]);
        w = Math.Max(w, (int)(MinWidth * scale)); // saved by an older version with a smaller minimum

        var area = DisplayArea.GetFromRect(new RectInt32(x, y, w, h), DisplayAreaFallback.Nearest).WorkArea;
        w = Math.Min(w, area.Width); h = Math.Min(h, area.Height);
        x = Math.Clamp(x, area.X, area.X + area.Width - w);
        y = Math.Clamp(y, area.Y, area.Y + area.Height - h);
        AppWindow.MoveAndResize(new RectInt32(x, y, w, h));
    }

    private void SaveBounds()
    {
        if (_appBar.IsDocked)
        {
            // Docked: the pane may only change width; dragging it re-snaps to the edge.
            int width = VisibleWidth();
            if (Math.Abs(width - _dockWidth) > 2) { _dockWidth = width; NoteStore.Instance.SetSetting("dockWidth", width.ToString()); }
            _appBar.Dock(_appBar.Edge, DockMonitor(), _dockWidth);
            return;
        }
        var p = AppWindow.Position; var s = AppWindow.Size;
        if (s.Width > 0) NoteStore.Instance.SetSetting("listBounds", $"{p.X},{p.Y},{s.Width},{s.Height}");
    }

    private void SetupResources()
    {
        Root.Background = _bg;
        UiHelpers.StyleButton(TopBar.Resources, _text, UiHelpers.Transparent, _btnHover, _btnPressed);
        UiHelpers.StyleButton(TitleRow.Resources, _text, UiHelpers.Transparent, _btnHover, _btnPressed);
        UiHelpers.StyleButton(SettingsTopBar.Resources, _text, UiHelpers.Transparent, _btnHover, _btnPressed);
        UiHelpers.StyleTextControl(SearchBox.Resources, _search, _text, _subtle);
        SearchIcon.Foreground = _subtle;
        TitleText.Foreground = _text;
        SettingsTitle.Foreground = _text;
        EmptyText.Foreground = _subtle;
        NoResultsText.Foreground = _subtle;
        Sparkle1.Foreground = _subtle;
        Sparkle2.Foreground = _subtle;
        EmptyPaper.Background = _paper;
        Sep1.Background = _sep;
        Sep2.Background = _sep;
    }

    private void ApplyTheme()
    {
        bool dark = ThemeService.IsDark;
        var (bg, search, text, subtle) = Palette.List(dark);
        Root.RequestedTheme = dark ? ElementTheme.Dark : ElementTheme.Light;
        _bg.Color = bg;
        Win32.SetBorderColor(_hwnd, bg); // seamless edges (the list is one colour all round)
        _search.Color = search;
        _text.Color = text;
        _subtle.Color = subtle;
        var overlay = dark ? Palette.Hex("#FFFFFF") : Palette.Hex("#000000");
        _btnHover.Color = Palette.WithAlpha(overlay, 0x14);
        _btnPressed.Color = Palette.WithAlpha(overlay, 0x24);
        _sep.Color = Palette.WithAlpha(overlay, 0x22);
        _paper.Color = dark ? Palette.Hex("#3A3A3A") : Palette.Hex("#E2E2E2");
        foreach (var card in _cards.Values) card.ApplyTheme();
    }

    // ---------- cards ----------

    private void LoadNotes()
    {
        CardsPanel.Children.Clear();
        _cards.Clear();
        foreach (var n in NoteStore.Instance.GetAll()) AddCard(n);
        Reorder();
    }

    private NoteCard AddCard(Note n)
    {
        var card = new NoteCard(n.Clone());
        card.Expanding += expanding =>
        {
            foreach (var other in _cards.Values.Where(c => c != expanding && c.IsExpanded).ToList()) other.Collapse();
        };
        card.Collapsed += _ => Reorder();
        // The open card closes when this one opens (on release): picture it now for its slide shut.
        card.Pressing += pressed =>
        {
            foreach (var other in _cards.Values.Where(c => c != pressed && c.IsExpanded)) _ = other.CaptureCloseShotAsync();
        };
        card.CanDrag = () => SortMode == "custom" && string.IsNullOrEmpty(SearchBox.Text);
        card.DragMoved += Card_DragMoved;
        card.DragEnded += _ => SaveCustomOrder();
        _cards[n.Id] = card;
        CardsPanel.Children.Add(card);
        if (_animateCards) // not while the list first loads
        {
            // Pops in as the cards below land. Once only: re-sorting a card re-parents it, raising Loaded again.
            void Enter(object s, RoutedEventArgs e) { card.Loaded -= Enter; UiHelpers.PlayPop(card, delayMs: 200); }
            card.Loaded += Enter;
        }
        return card;
    }

    private bool _animateCards;
    private readonly Dictionary<NoteCard, double> _cardTops = new();
    private readonly Dictionary<NoteCard, double> _cardHeights = new();
    private double _panelWidth;

    /// <summary>
    /// After each layout pass, any card whose place in the list changed is animated there from where it was drawn
    /// (falling when it moved down, rising when it moved up). Uses the final layout slot, so a card already moving
    /// isn't confused by its own animation. Skipped while the list is being resized (text re-wraps every frame).
    /// </summary>
    private void AnimateMovedCards()
    {
        bool resized = Math.Abs(CardsPanel.ActualWidth - _panelWidth) > 0.5;
        _panelWidth = CardsPanel.ActualWidth;
        foreach (var card in CardsPanel.Children.OfType<NoteCard>())
        {
            if (card.Visibility != Visibility.Visible) { _cardTops.Remove(card); _cardHeights.Remove(card); continue; }
            double top = Microsoft.UI.Xaml.Controls.Primitives.LayoutInformation.GetLayoutSlot(card).Top;
            if (_cardTops.TryGetValue(card, out var was) && Math.Abs(was - top) > 0.5 && _animateCards && !resized)
                UiHelpers.PlayMove(card, was - top);
            _cardTops[card] = top;
            // A card that grew (a note opening) is revealed at the pace the cards below fall, so its editor never
            // shows on top of them before they've moved out of the way; one that shrank (closing) slides shut as
            // they rise.
            double height = card.ActualHeight;
            if (_cardHeights.TryGetValue(card, out var wasHeight) && Math.Abs(wasHeight - height) > 0.5 && _animateCards && !resized)
                UiHelpers.PlayGrow(card, wasHeight, height, card.ClosingFill, card.HideCloseShot);
            _cardHeights[card] = height;
        }
    }

    private void OnNoteChanged(Note note, object? origin)
    {
        if (_cards.TryGetValue(note.Id, out var card))
        {
            var copy = card.Note;
            copy.CopyFrom(note);
            card.Update(copy, origin);
        }
        else
        {
            AddCard(note);
        }
        Reorder();
    }

    private int _leaving; // removed cards still fading out

    private void OnNoteDeleted(string id)
    {
        if (_cards.Remove(id, out var card))
        {
            // Fade it out first; the cards below rise once it's gone.
            card.IsHitTestVisible = false;
            _leaving++;
            UiHelpers.PlayExit(card, () =>
            {
                CardsPanel.Children.Remove(card);
                _cardTops.Remove(card);
                _cardHeights.Remove(card);
                _leaving--;
                Reorder();
            });
        }
        Reorder();
    }

    /// <summary>Sorts the cards (see <see cref="SortMode"/>); applies the search filter and empty states.</summary>
    private void Reorder()
    {
        var ordered = Sorted().ToList();
        // Moving a card re-parents it, which would steal focus from a card being typed in (or end a drag);
        // re-sort once it collapses. Also wait for a removed card to finish fading out (it still holds a slot).
        if (_leaving == 0 && !_cards.Values.Any(c => c.IsExpanded || c.IsDragging))
        {
            for (int i = 0; i < ordered.Count; i++)
            {
                int at = CardsPanel.Children.IndexOf(ordered[i]);
                if (at != i) CardsPanel.Children.Move((uint)at, (uint)i);
            }
        }

        string q = SearchBox.Text;
        int visible = 0;
        foreach (var c in ordered)
        {
            c.SetQuery(q);
            bool show = c.IsExpanded || c.Matches(q);
            c.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (show) visible++;
        }
        EmptyState.Visibility = _cards.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        NoResultsText.Visibility = _cards.Count > 0 && visible == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---------- sorting ----------

    /// <summary>"modified" (last edited first, the default), "created" (newest first) or "custom" (dragged order).</summary>
    private static string SortMode => NoteStore.Instance.GetSetting("sortMode") ?? "modified";

    private IEnumerable<NoteCard> Sorted()
    {
        switch (SortMode)
        {
            case "created":
                return _cards.Values.OrderByDescending(c => c.Note.Created);
            case "custom":
                // Saved order; notes not in it yet (new ones) go on top, newest first.
                var order = CustomOrder();
                return _cards.Values
                    .OrderBy(c => order.TryGetValue(c.Note.Id, out var i) ? i : -1)
                    .ThenByDescending(c => c.Note.Created);
            default:
                return _cards.Values.OrderByDescending(c => c.Note.Modified);
        }
    }

    private static Dictionary<string, int> CustomOrder() =>
        (NoteStore.Instance.GetSetting("customOrder") ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select((id, i) => (id, i))
            .DistinctBy(x => x.id)
            .ToDictionary(x => x.id, x => x.i);

    private void SaveCustomOrder() =>
        NoteStore.Instance.SetSetting("customOrder",
            string.Join(',', CardsPanel.Children.OfType<NoteCard>().Select(c => c.Note.Id)));

    private void SortButton_Click(object sender, RoutedEventArgs e)
    {
        var menu = new MenuFlyout { Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedRight };
        string current = SortMode;
        void Add(string text, string mode)
        {
            var item = new RadioMenuFlyoutItem { Text = text, GroupName = "Sort", IsChecked = mode == current };
            item.Click += (_, _) => SetSortMode(mode);
            menu.Items.Add(item);
        }
        Add("Last edited", "modified");
        Add("Date created", "created");
        Add("Custom (drag to reorder)", "custom");
        UiHelpers.SlideOutOnClose(menu);
        menu.ShowAt(SortButton);
    }

    private void SetSortMode(string mode)
    {
        if (mode == SortMode) return;
        // Starting a custom order: begin from the order shown now, so nothing jumps.
        if (mode == "custom" && CustomOrder().Count == 0) SaveCustomOrder();
        NoteStore.Instance.SetSetting("sortMode", mode);
        Reorder();
    }

    /// <summary>
    /// Moves the dragged card past a neighbour once the pointer crosses that neighbour's middle. The neighbour is
    /// the one moved in the panel: moving the dragged card itself would re-parent it and end the drag.
    /// </summary>
    private void Card_DragMoved(NoteCard card, PointerRoutedEventArgs e)
    {
        double y = e.GetCurrentPoint(CardsPanel).Position.Y;
        var children = CardsPanel.Children;
        while (true)
        {
            int i = children.IndexOf(card);
            if (i + 1 < children.Count && y > Middle(children[i + 1])) children.Move((uint)i + 1, (uint)i);
            else if (i > 0 && y < Middle(children[i - 1])) children.Move((uint)i - 1, (uint)i);
            else break;
        }

        // Scroll when dragging near the top or bottom edge of the list.
        double inView = e.GetCurrentPoint(CardsScroller).Position.Y;
        if (inView < 40) CardsScroller.ChangeView(null, CardsScroller.VerticalOffset - 24, null, true);
        else if (inView > CardsScroller.ActualHeight - 40) CardsScroller.ChangeView(null, CardsScroller.VerticalOffset + 24, null, true);
    }

    // Final layout position (not mid-animation), so the order doesn't flicker while cards slide.
    private static double Middle(UIElement e)
    {
        var slot = Microsoft.UI.Xaml.Controls.Primitives.LayoutInformation.GetLayoutSlot((FrameworkElement)e);
        return slot.Top + slot.Height / 2;
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        // The TextBox shows its own clear (×) button while there is text; hide the magnifier then.
        SearchIcon.Visibility = string.IsNullOrEmpty(SearchBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        Reorder();
    }

    // ---------- top bar ----------

    /// <summary>+ in the list: a desktop note or, with "Edit notes right in this list" on, a note typed here.</summary>
    private NoteCard? NewNote()
    {
        if (!NoteStore.Instance.EditInList)
        {
            WindowManager.NewNote(AppWindow);
            return null;
        }
        if (!string.IsNullOrEmpty(SearchBox.Text)) SearchBox.Text = "";
        var note = NoteStore.Instance.Create(NoteStore.Instance.GetSetting("lastColor") ?? "Yellow");
        if (!_cards.TryGetValue(note.Id, out var card)) card = AddCard(note);
        foreach (var c in _cards.Values.Where(c => c.IsExpanded).ToList()) c.Collapse();
        Reorder();
        card.Expand();
        return card;
    }

    private void NewButton_Click(object sender, RoutedEventArgs e) => NewNote();

    /// <summary>Windows' snipping overlay, then a new note containing the screenshot.</summary>
    private async void ScreenshotButton_Click(object sender, RoutedEventArgs e)
    {
        using var shot = await ScreenClip.CaptureAsync();
        if (shot == null) return;
        Activate();
        if (NoteStore.Instance.EditInList)
        {
            var card = NewNote();
            if (card != null) await card.InsertImageAsync(shot);
        }
        else
        {
            var window = WindowManager.NewNote(AppWindow);
            await window.InsertImageAsync(shot);
        }
    }

    // ---------- docking ----------

    private int _dockWidth;

    private void DockButton_Click(object sender, RoutedEventArgs e)
    {
        var menu = new MenuFlyout();
        void Add(string text, string glyph, Action act)
        {
            var item = new MenuFlyoutItem { Text = text, Icon = new FontIcon { Glyph = glyph } };
            item.Click += (_, _) => act();
            menu.Items.Add(item);
        }
        if (!_appBar.IsDocked || _appBar.Edge != AppBar.EdgeRight) Add("Dock to right side", "", () => Dock(AppBar.EdgeRight));
        if (!_appBar.IsDocked || _appBar.Edge != AppBar.EdgeLeft) Add("Dock to left side", "", () => Dock(AppBar.EdgeLeft));
        if (_appBar.IsDocked) Add("Undock", "", Undock);
        UiHelpers.SlideOutOnClose(menu);
        menu.ShowAt(DockButton);
    }

    /// <summary>Docks to an edge of the monitor the pane is on, reserving that strip of the screen.</summary>
    public void Dock(uint edge)
    {
        if (!_appBar.IsDocked) SaveBounds(); // remember the floating position to return to
        _dockWidth = int.TryParse(NoteStore.Instance.GetSetting("dockWidth"), out var w) && w > 0 ? w : VisibleWidth();
        _dockWidth = Math.Max(_dockWidth, (int)(MinWidth * Win32.ScaleFor(_hwnd)));
        _presenter.IsAlwaysOnTop = true;
        Win32.SetSquareCorners(_hwnd, true);
        _appBar.Dock(edge, DockMonitor(), _dockWidth);
        NoteStore.Instance.SetSetting("listDock", edge == AppBar.EdgeLeft ? "left" : "right");
        DockIcon.Glyph = edge == AppBar.EdgeLeft ? "" : "";
    }

    public void Undock()
    {
        _appBar.Undock();
        _presenter.IsAlwaysOnTop = false;
        Win32.SetSquareCorners(_hwnd, false);
        NoteStore.Instance.SetSetting("listDock", "");
        DockIcon.Glyph = "";
        Place(); // back to the remembered floating bounds
    }

    /// <summary>Re-applies the dock side saved last session, if any.</summary>
    public void RestoreDock()
    {
        switch (NoteStore.Instance.GetSetting("listDock"))
        {
            case "left": Dock(AppBar.EdgeLeft); break;
            case "right": Dock(AppBar.EdgeRight); break;
        }
    }

    private RectInt32 DockMonitor() =>
        DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest).OuterBounds;

    /// <summary>Width of the visible window (without the invisible resize borders), in physical pixels.</summary>
    private int VisibleWidth() => (int)(AppWindow.ClientSize.Width);

    private uint? _redockEdge; // set while minimized from the dock: the reserved strip is released until restored

    private void MinimizeButton_Click(object sender, RoutedEventArgs e)
    {
        if (_appBar.IsDocked)
        {
            _redockEdge = _appBar.Edge;
            _appBar.Undock(); // don't leave an empty strip on screen (the dock setting stays saved)
        }
        _presenter.Minimize();
    }

    private void OnActivated(object sender, WindowActivatedEventArgs e)
    {
        if (e.WindowActivationState == WindowActivationState.Deactivated || _redockEdge is not uint edge) return;
        _redockEdge = null;
        _appBar.Dock(edge, DockMonitor(), _dockWidth);
    }

    /// <summary>Brings the window back if it was minimized (Activate alone doesn't restore it).</summary>
    public void RestoreIfMinimized()
    {
        if (_presenter.State == OverlappedPresenterState.Minimized) _presenter.Restore();
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

    private void SettingsButton_Click(object sender, RoutedEventArgs e)
    {
        _initializingSettings = true;
        StartupSwitch.IsOn = Startup.IsEnabled;
        ConfirmDeleteSwitch.IsOn = NoteStore.Instance.ConfirmBeforeDelete;
        EditInListSwitch.IsOn = NoteStore.Instance.EditInList;
        (ThemeService.Mode switch { "light" => ThemeLight, "dark" => ThemeDark, _ => ThemeSystem }).IsChecked = true;
        _initializingSettings = false;

        MainPage.Visibility = Visibility.Collapsed;
        SettingsPage.Visibility = Visibility.Visible;
        _drag.Set(SettingsDragArea);
    }

    private void BackButton_Click(object sender, RoutedEventArgs e)
    {
        SettingsPage.Visibility = Visibility.Collapsed;
        MainPage.Visibility = Visibility.Visible;
        _drag.Set(MainDragArea);
    }

    // ---------- settings ----------

    private void StartupSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (!_initializingSettings) Startup.SetEnabled(StartupSwitch.IsOn);
    }

    private void ConfirmDeleteSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (!_initializingSettings) NoteStore.Instance.ConfirmBeforeDelete = ConfirmDeleteSwitch.IsOn;
    }

    private void EditInListSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (!_initializingSettings) NoteStore.Instance.EditInList = EditInListSwitch.IsOn;
    }

    private void Theme_Checked(object sender, RoutedEventArgs e)
    {
        if (!_initializingSettings && sender is RadioButton { Tag: string mode }) ThemeService.SetMode(mode);
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{NoteStore.DataFolder}\"") { UseShellExecute = true });
}
