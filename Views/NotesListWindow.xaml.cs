using System.Diagnostics;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using Dogear.Controls;
using Dogear.Interop;
using Dogear.Models;
using Dogear.Services;
using Windows.Graphics;
using Windows.System;
using WinRT.Interop;
using AppBar = Dogear.Interop.AppBar;

namespace Dogear.Views;

/// <summary>The "Dogear" list window: new note, search, cards for every note, settings.</summary>
public sealed partial class NotesListWindow : Window
{
    private const double DefaultWidth = 360;  // DIPs
    private const double DefaultHeight = 560;
    private const double MinWidth = 280;      // DIPs: room for the top bar's buttons and the inline editor's whole toolbar (floating or docked)

    private readonly IntPtr _hwnd;
    private readonly Dictionary<string, NoteCard> _cards = new();
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _boundsTimer;

    private readonly SolidColorBrush _bg = new(), _search = new(), _text = new(), _subtle = new(),
        _btnHover = new(), _btnPressed = new(), _sep = new(), _bar = new();
    private readonly Dictionary<string, NoteCard> _trashCards = new();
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
        // Never move the window while it's minimized: that brings it back on screen.
        _appBar = new AppBar(_hwnd, r => { if (_presenter.State != OverlappedPresenterState.Minimized) AppWindow.MoveAndResize(r); });
        _undockTimer = DispatcherQueue.CreateTimer();
        _undockTimer.Interval = TimeSpan.FromMilliseconds(600);
        _undockTimer.IsRepeating = false;
        _undockTimer.Tick += (_, _) => { if (_redockEdge != null && _presenter.State == OverlappedPresenterState.Minimized) _appBar.Undock(); };
        AppWindow.SetIcon(App.IconPath);

        SetupResources();
        Place();

        _boundsTimer = DispatcherQueue.CreateTimer();
        _boundsTimer.Interval = TimeSpan.FromMilliseconds(400);
        _boundsTimer.IsRepeating = false;
        _boundsTimer.Tick += (_, _) => SaveBounds();
        AppWindow.Changed += (_, a) =>
        {
            // Back from being minimized off the dock: take the strip again. (Not on activation: a minimized window
            // can still be the active one, and docking it then pulled it back on screen, half restored.)
            if (_redockEdge is uint edge && _presenter.State != OverlappedPresenterState.Minimized)
            {
                _redockEdge = null;
                _appBar.Dock(edge, DockMonitor(), _dockWidth);
                return;
            }
            if (_redockEdge == null && _appBar.IsDocked && _presenter.State == OverlappedPresenterState.Minimized)
            {
                OnMinimizedWhileDocked();
                return;
            }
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
        // Ctrl+A and Esc select all / clear the selection, except while typing (the text box's own Ctrl+A then).
        var allAcc = new KeyboardAccelerator { Key = VirtualKey.A, Modifiers = VirtualKeyModifiers.Control };
        allAcc.Invoked += (_, e) =>
        {
            if (SettingsPage.Visibility == Visibility.Visible || IsTyping()) return;
            e.Handled = true;
            SelectAll();
        };
        Root.KeyboardAccelerators.Add(allAcc);
        var escAcc = new KeyboardAccelerator { Key = VirtualKey.Escape };
        escAcc.Invoked += (_, e) =>
        {
            if (_selection.Count == 0) return;
            e.Handled = true;
            ClearSelection();
        };
        Root.KeyboardAccelerators.Add(escAcc);
        Root.KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;

        ApplyTheme();
        LoadNotes();
        // Cards move like blocks whenever others are added, removed, filtered, grow or shrink (see
        // AnimateMovedCards); a new card pops in once they've made room, a removed one fades away first.
        // Not on this first load, so opening the list doesn't animate every card in.
        CardsPanel.LayoutUpdated += (_, _) => AnimateMovedCards(CardsPanel);
        TrashPanel.LayoutUpdated += (_, _) => AnimateMovedCards(TrashPanel);
        _animateCards = true;
        // Settings and Trash slide in from the right over the list, and the list slides back in from the left.
        UiHelpers.SlideOnShowHide(MainPage, -24, 0, showMs: 260, hideMs: 200, showDelayMs: 130);
        UiHelpers.SlideOnShowHide(SettingsPage, 24, 0, showMs: 260, hideMs: 200, showDelayMs: 130);
        UiHelpers.SlideOnShowHide(TrashPage, 24, 0, showMs: 260, hideMs: 200, showDelayMs: 130);
        UiHelpers.SlideOnShowHide(SelectionBar, 0, 24, showMs: 200, hideMs: 150);
        Root.Loaded += (_, _) => UiHelpers.NameButtonsFromTooltips(Root);

        NoteStore.Instance.NoteChanged += OnNoteChanged;
        NoteStore.Instance.NoteDeleted += OnNoteDeleted;
        NoteStore.Instance.TrashChanged += OnTrashChanged;
        Sync.StatusChanged += UpdateSyncText;
        ThemeService.ThemeChanged += ApplyTheme;
        Updater.Changed += ShowUpdate;
        ShowUpdate();
        Closed += (_, _) =>
        {
            _drag.Detach(); // layout can still run during close; the drag area must stop updating first
            _boundsTimer.Stop();
            foreach (var card in _cards.Values) card.Collapse();
            SaveBounds();
            _appBar.Undock(); // give the screen space back (the dock side is remembered for next time)
            NoteStore.Instance.NoteChanged -= OnNoteChanged;
            NoteStore.Instance.NoteDeleted -= OnNoteDeleted;
            NoteStore.Instance.TrashChanged -= OnTrashChanged;
            Sync.StatusChanged -= UpdateSyncText;
            ThemeService.ThemeChanged -= ApplyTheme;
            Updater.Changed -= ShowUpdate;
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
        // Minimized (its position is then off screen), or minimized off the dock: keep the floating bounds as they were.
        if (_presenter.State == OverlappedPresenterState.Minimized || _redockEdge != null) return;
        if (_appBar.IsDocked)
        {
            // Docked: the pane may only change width; dragging it re-snaps to the edge.
            int width = VisibleWidth();
            if (Math.Abs(width - _dockWidth) > 2) { _dockWidth = width; NoteStore.Instance.SetSetting("dockWidth", width.ToString()); }
            var monitor = DockMonitor(); // dragged to another monitor: docks there now
            _appBar.Dock(_appBar.Edge, monitor, _dockWidth);
            SaveDockMonitor(monitor);
            return;
        }
        var p = AppWindow.Position; var s = AppWindow.Size;
        if (s.Width > 0) NoteStore.Instance.SetSetting("listBounds", $"{p.X},{p.Y},{s.Width},{s.Height}");
    }

    private void SetupResources()
    {
        Root.Background = _bg;
        UiHelpers.StyleButton(TopBar.Resources, _text, UiHelpers.Transparent, _btnHover, _btnPressed);
        UiHelpers.StyleButton(SearchRow.Resources, _text, UiHelpers.Transparent, _btnHover, _btnPressed);
        UiHelpers.StyleButton(SettingsTopBar.Resources, _text, UiHelpers.Transparent, _btnHover, _btnPressed);
        UiHelpers.StyleButton(TrashTopBar.Resources, _text, UiHelpers.Transparent, _btnHover, _btnPressed);
        UiHelpers.StyleButton(SelectionBar.Resources, _text, UiHelpers.Transparent, _btnHover, _btnPressed);
        SelectionBar.Background = _bar;
        SelectionText.Foreground = _text;
        TrashTitle.Foreground = _text;
        TrashHint.Foreground = _subtle;
        TrashEmptyText.Foreground = _subtle;
        TrashEmptyHint.Foreground = _subtle;
        TrashHint.Text = $"Notes here are deleted for good after {NoteStore.TrashDays.Days} days.";
        TrashEmptyHint.Text = $"Deleted notes stay here for {NoteStore.TrashDays.Days} days.";
        SyncHint.Foreground = _subtle;
        TrayHint.Foreground = _subtle;
        EditInListHint.Foreground = _subtle;
        UpdateHint.Foreground = _subtle;
        UpdateStatusText.Foreground = _subtle;
        SyncFolderText.Foreground = _subtle;
        SyncStatusText.Foreground = _subtle;
        Sep3.Background = _sep;
        UiHelpers.StyleTextControl(SearchBox.Resources, _search, _text, _subtle);
        SearchIcon.Foreground = _subtle;
        SettingsTitle.Foreground = _text;
        EmptyText.Foreground = _subtle;
        NoResultsText.Foreground = _subtle;
        BinLid.Stroke = _subtle;
        BinBody.Stroke = _subtle;
        // The empty-state pictures are the app icon (the empty list) and its front note (the empty Trash),
        // rendered by tools\make-icon.cs, so they always match the icon. Same in light and dark.
        EmptyPicture.Source = new BitmapImage(new Uri(Path.Combine(AppContext.BaseDirectory, "Assets", "Dogear.png")));
        TrashNotePicture.Source = new BitmapImage(new Uri(Path.Combine(AppContext.BaseDirectory, "Assets", "DogearNote.png")));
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
        _bar.Color = search;
        foreach (var card in _cards.Values.Concat(_trashCards.Values)) card.ApplyTheme();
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
        WireSelection(card);
        card.CanReorder = () => SortMode == "custom" && string.IsNullOrEmpty(SearchBox.Text) && _selection.Count == 0;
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
    // Per panel: the Trash panel keeps its old width while its page is hidden, and a shared value made the two panels
    // see a "resize" on every layout pass after the window changed size, switching the animations off.
    private readonly Dictionary<StackPanel, double> _panelWidths = new();

    /// <summary>
    /// After each layout pass, any card whose place in the list changed is animated there from where it was drawn
    /// (falling when it moved down, rising when it moved up). Uses the final layout slot, so a card already moving
    /// isn't confused by its own animation. Skipped while the list is being resized (text re-wraps every frame).
    /// </summary>
    private void AnimateMovedCards(StackPanel panel)
    {
        if (panel.Visibility != Visibility.Visible || !panel.IsLoaded) return;
        bool resized = Math.Abs(panel.ActualWidth - _panelWidths.GetValueOrDefault(panel)) > 0.5;
        _panelWidths[panel] = panel.ActualWidth;
        foreach (var card in panel.Children.OfType<NoteCard>())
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
        if (note.DeletedAt != null) return; // in the trash (e.g. a late save): not a note in the list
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
        if (_cards.Remove(id, out var card)) RemoveCard(card, CardsPanel);
        Reorder();
    }

    /// <summary>Fades a card out first; the cards below rise once it's gone.</summary>
    private void RemoveCard(NoteCard card, StackPanel panel)
    {
        if (_selection.Remove(card)) UpdateSelection();
        card.IsHitTestVisible = false;
        _leaving++;
        UiHelpers.PlayExit(card, () =>
        {
            panel.Children.Remove(card);
            _cardTops.Remove(card);
            _cardHeights.Remove(card);
            _leaving--;
            Reorder();
            UpdateTrashEmpty();
        });
    }

    /// <summary>"Nothing in the trash" once the last card has finished fading out (not over the leaving cards).</summary>
    private void UpdateTrashEmpty()
    {
        bool empty = TrashPanel.Children.Count == 0;
        SetShown(TrashEmptyState, empty);
        // The empty state says how long notes stay; the hint and "Empty trash" are only for a trash with notes in it.
        TrashHint.Visibility = EmptyTrashButton.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>Shows or hides an empty-state picture; showing it fades it in while it rises a little.</summary>
    private static void SetShown(FrameworkElement element, bool show)
    {
        bool was = element.Visibility == Visibility.Visible;
        element.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (!show || was) return;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var duration = TimeSpan.FromMilliseconds(250);
        var fade = new DoubleAnimation { From = 0, To = 1, Duration = duration, EasingFunction = ease };
        Storyboard.SetTarget(fade, element);
        Storyboard.SetTargetProperty(fade, "Opacity");
        var rise = new DoubleAnimation { From = 10, To = 0, Duration = duration, EasingFunction = ease };
        Storyboard.SetTarget(rise, element.RenderTransform);
        Storyboard.SetTargetProperty(rise, "Y");
        var story = new Storyboard();
        story.Children.Add(fade);
        story.Children.Add(rise);
        story.Begin();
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
        // "No notes yet" once the last card has finished fading out (not over it; RemoveCard calls back here).
        SetShown(EmptyState, _cards.Count == 0 && CardsPanel.Children.Count == 0);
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
        var note = NoteStore.Instance.Create(NoteStore.Instance.GetSetting("lastColor") ?? Palette.Default);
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

    /// <summary>Docks to an edge of a monitor (by default the one the pane is on), reserving that strip of the screen.</summary>
    public void Dock(uint edge, RectInt32? monitor = null)
    {
        if (!_appBar.IsDocked) SaveBounds(); // remember the floating position to return to
        _dockWidth = int.TryParse(NoteStore.Instance.GetSetting("dockWidth"), out var w) && w > 0 ? w : VisibleWidth();
        _dockWidth = Math.Max(_dockWidth, (int)(MinWidth * Win32.ScaleFor(_hwnd)));
        _presenter.IsAlwaysOnTop = true;
        Win32.SetSquareCorners(_hwnd, true);
        var on = monitor ?? DockMonitor();
        _appBar.Dock(edge, on, _dockWidth);
        SaveDockMonitor(on);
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

    /// <summary>Re-applies the dock saved last session, if any: the same side of the same monitor.</summary>
    public void RestoreDock()
    {
        switch (NoteStore.Instance.GetSetting("listDock"))
        {
            case "left": Dock(AppBar.EdgeLeft, SavedDockMonitor()); break;
            case "right": Dock(AppBar.EdgeRight, SavedDockMonitor()); break;
        }
    }

    // The monitor the pane is docked on (its bounds), so it docks there again next time; not where the floating
    // window was. If that monitor is gone, the nearest one.
    private static void SaveDockMonitor(RectInt32 m) =>
        NoteStore.Instance.SetSetting("dockMonitor", $"{m.X},{m.Y},{m.Width},{m.Height}");

    private static RectInt32? SavedDockMonitor()
    {
        var v = NoteStore.Instance.GetSetting("dockMonitor")?.Split(',');
        if (v is not { Length: 4 } || !v.All(p => int.TryParse(p, out _))) return null;
        var r = new RectInt32(int.Parse(v[0]), int.Parse(v[1]), int.Parse(v[2]), int.Parse(v[3]));
        return DisplayArea.GetFromRect(r, DisplayAreaFallback.Nearest).OuterBounds;
    }

    private RectInt32 DockMonitor() =>
        DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest).OuterBounds;

    /// <summary>Width of the visible window (without the invisible resize borders), in physical pixels.</summary>
    private int VisibleWidth() => (int)(AppWindow.ClientSize.Width);

    private uint? _redockEdge; // set while minimized from the dock: the reserved strip is released until restored
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _undockTimer;

    // Docked and minimized (by the Minimize button, the taskbar button or Win+Down; AppWindow.Changed sees them all).
    private void OnMinimizedWhileDocked()
    {
        _redockEdge = _appBar.Edge;
        // Release the strip once the minimize has finished: while Windows is still animating it, giving the strip back
        // makes Windows put the window straight back on screen.
        _undockTimer.Start();
    }

    private void MinimizeButton_Click(object sender, RoutedEventArgs e) => _presenter.Minimize();

    /// <summary>Brings the window back if it was minimized (Activate alone doesn't restore it).</summary>
    public void RestoreIfMinimized()
    {
        if (_presenter.State == OverlappedPresenterState.Minimized) _presenter.Restore();
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

    private void SettingsButton_Click(object sender, RoutedEventArgs e)
    {
        ClearSelection();
        _initializingSettings = true;
        SyncSwitch.IsOn = Sync.Enabled;
        UpdateSyncText();
        StartupSwitch.IsOn = Startup.IsEnabled;
        ConfirmDeleteSwitch.IsOn = NoteStore.Instance.ConfirmBeforeDelete;
        EditInListSwitch.IsOn = NoteStore.Instance.EditInList;
        TraySwitch.IsOn = NoteStore.Instance.ShowInTray;
        UpdateSwitch.IsOn = NoteStore.Instance.AutoUpdate;
        (ThemeService.Mode switch { "light" => ThemeLight, "dark" => ThemeDark, _ => ThemeSystem }).IsChecked = true;
        _initializingSettings = false;

        MainPage.Visibility = Visibility.Collapsed;
        SettingsPage.Visibility = Visibility.Visible;
        _drag.Set(SettingsDragArea);
    }

    private void BackButton_Click(object sender, RoutedEventArgs e)
    {
        ClearSelection();
        SettingsPage.Visibility = Visibility.Collapsed;
        TrashPage.Visibility = Visibility.Collapsed;
        MainPage.Visibility = Visibility.Visible;
        _drag.Set(MainDragArea);
    }

    // ---------- selection (Ctrl+click, Shift+click, Select, Select all) ----------

    private readonly HashSet<NoteCard> _selection = new();
    private NoteCard? _anchor; // where a Shift+click range starts

    private bool OnTrashPage => TrashPage.Visibility == Visibility.Visible;

    private void WireSelection(NoteCard card)
    {
        card.Clicking = Card_Clicking;
        card.SelectRequested += c => { if (!c.IsSelected) Toggle(c); };
        card.SelectionMenu = SelectionMenu;
    }

    /// <summary>Cards on the page shown now, top to bottom (not filtered out by search, not leaving).</summary>
    private List<NoteCard> ShownCards() =>
        (OnTrashPage ? TrashPanel : CardsPanel).Children.OfType<NoteCard>()
            .Where(c => c.Visibility == Visibility.Visible && c.IsHitTestVisible).ToList();

    /// <summary>
    /// Ctrl+click adds or removes a card, Shift+click selects from the last one clicked. While anything is selected
    /// (and always on the Trash page) a plain click does the same as Ctrl+click instead of opening the note.
    /// </summary>
    private bool Card_Clicking(NoteCard card, bool ctrl, bool shift)
    {
        if (!ctrl && !shift && _selection.Count == 0 && !card.InTrash) return false;
        var shown = ShownCards();
        int from = _anchor == null ? -1 : shown.IndexOf(_anchor), to = shown.IndexOf(card);
        if (shift && from >= 0 && to >= 0)
        {
            if (!ctrl) _selection.Clear();
            for (int i = Math.Min(from, to); i <= Math.Max(from, to); i++) _selection.Add(shown[i]);
            UpdateSelection();
        }
        else
        {
            Toggle(card);
        }
        return true;
    }

    private void Toggle(NoteCard card)
    {
        if (!_selection.Remove(card)) _selection.Add(card);
        _anchor = card;
        UpdateSelection();
    }

    private void SelectAll()
    {
        foreach (var c in ShownCards()) _selection.Add(c);
        UpdateSelection();
    }

    private void ClearSelection()
    {
        if (_selection.Count == 0) return;
        _selection.Clear();
        _anchor = null;
        UpdateSelection();
    }

    private void UpdateSelection()
    {
        if (_selection.Count > 0)
            foreach (var c in _cards.Values.Where(c => c.IsExpanded).ToList()) c.CloseAsync(); // selecting, not typing: slides shut like Done
        foreach (var c in _cards.Values.Concat(_trashCards.Values)) c.IsSelected = _selection.Contains(c);
        int n = _selection.Count;
        SelectionBar.Visibility = n > 0 ? Visibility.Visible : Visibility.Collapsed;
        SelectionText.Text = $"{n} selected";
        RestoreSelectedButton.Visibility = OnTrashPage ? Visibility.Visible : Visibility.Collapsed;
        ExportSelectedButton.Visibility = OnTrashPage ? Visibility.Collapsed : Visibility.Visible;
        SetLabel(DeleteSelectedButton, OnTrashPage ? "Delete forever" : "Delete");
        // Once everything shown is selected, the same button deselects it all.
        bool all = n > 0 && ShownCards().All(_selection.Contains);
        SetLabel(SelectAllButton, all ? "Deselect all" : "Select all (Ctrl+A)");
        SelectAllIcon.Glyph = all ? "" : "";
        // Room below the last card, so the bar never covers it.
        var pad = new Thickness(13, 0, 13, n > 0 ? 13 + SelectionBar.Height : 13);
        CardsPanel.Margin = TrashPanel.Margin = pad;
    }

    private List<string> SelectedIds() => _selection.Select(c => c.Note.Id).ToList();

    /// <summary>Right-click (or …) on a selected card while several are selected: acts on all of them.</summary>
    private MenuFlyout? SelectionMenu(NoteCard card)
    {
        if (!card.IsSelected || _selection.Count < 2) return null;
        int n = _selection.Count;
        var menu = new MenuFlyout { Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedRight };
        if (card.InTrash)
        {
            var restore = new MenuFlyoutItem { Text = $"Restore {n} notes", Icon = new FontIcon { Glyph = "" } };
            restore.Click += (_, _) => RestoreSelected();
            menu.Items.Add(restore);
        }
        else
        {
            var colors = new MenuFlyoutSubItem { Text = "Color", Icon = new FontIcon { Glyph = "" } };
            foreach (var name in Palette.Names)
            {
                var item = new MenuFlyoutItem
                {
                    Text = name,
                    Icon = new FontIcon
                    {
                        Glyph = "■", FontFamily = new FontFamily("Segoe UI"),
                        Foreground = new SolidColorBrush(Palette.Get(name, ThemeService.IsDark).Accent),
                    },
                };
                item.Click += (_, _) =>
                {
                    NoteStore.Instance.SetSetting("lastColor", name);
                    foreach (var id in SelectedIds()) NoteStore.Instance.Mutate(id, x => x.Color = name, this, touchModified: false);
                };
                colors.Items.Add(item);
            }
            menu.Items.Add(colors);
            var export = new MenuFlyoutItem { Text = $"Export {n} notes", Icon = new FontIcon { Glyph = "" } };
            export.Click += (_, _) => ExportSelected();
            menu.Items.Add(export);
        }
        var delete = new MenuFlyoutItem
        {
            Text = card.InTrash ? $"Delete {n} notes forever" : $"Delete {n} notes",
            Icon = new FontIcon { Glyph = "" },
        };
        delete.Click += (_, _) => DeleteSelected();
        menu.Items.Add(delete);
        return menu;
    }

    private async void DeleteSelected()
    {
        var ids = SelectedIds();
        bool done = OnTrashPage
            ? await WindowManager.DeleteForeverAsync(ids, Content.XamlRoot)
            : await WindowManager.DeleteNotesAsync(ids, Content.XamlRoot);
        if (done) ClearSelection();
    }

    /// <summary>Writes the selected notes as Markdown files into a folder the user picks, then opens that folder.</summary>
    /// <remarks>If writing fails it's logged, and the selection stays so the user can try again.</remarks>
    private async void ExportSelected()
    {
        var notes = SelectedIds().Select(NoteStore.Instance.Get).OfType<Note>().ToList();
        if (await Export.PickFolderAndExportAsync(notes, _hwnd)) ClearSelection();
    }

    private void RestoreSelected()
    {
        foreach (var id in SelectedIds()) NoteStore.Instance.Restore(id);
        ClearSelection();
    }

    private static void SetLabel(Button button, string text)
    {
        ToolTipService.SetToolTip(button, text);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, text);
    }

    private void SelectAllButton_Click(object sender, RoutedEventArgs e)
    {
        if (ShownCards().All(_selection.Contains)) ClearSelection();
        else SelectAll();
    }
    private void DeleteSelectedButton_Click(object sender, RoutedEventArgs e) => DeleteSelected();
    private void ExportSelectedButton_Click(object sender, RoutedEventArgs e) => ExportSelected();
    private void RestoreSelectedButton_Click(object sender, RoutedEventArgs e) => RestoreSelected();
    private void CancelSelectionButton_Click(object sender, RoutedEventArgs e) => ClearSelection();

    private bool IsTyping() =>
        Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(Content.XamlRoot) is TextBox or RichEditBox;

    // ---------- trash ----------

    private void TrashButton_Click(object sender, RoutedEventArgs e)
    {
        ClearSelection();
        foreach (var c in _cards.Values.Where(c => c.IsExpanded).ToList()) c.Collapse();
        TrashPanel.Children.Clear();
        _trashCards.Clear();
        RefreshTrash();
        MainPage.Visibility = Visibility.Collapsed;
        TrashPage.Visibility = Visibility.Visible;
        _drag.Set(TrashDragArea);
    }

    private void OnTrashChanged()
    {
        if (OnTrashPage) RefreshTrash();
    }

    /// <summary>Brings the Trash page's cards in step with the trash: newest deleted first.</summary>
    private void RefreshTrash()
    {
        var notes = NoteStore.Instance.GetTrash();
        var ids = notes.Select(n => n.Id).ToHashSet();
        foreach (var id in _trashCards.Keys.Where(id => !ids.Contains(id)).ToList())
        {
            _trashCards.Remove(id, out var gone);
            RemoveCard(gone!, TrashPanel);
        }
        bool animate = TrashPanel.IsLoaded && TrashPage.Visibility == Visibility.Visible;
        for (int i = 0; i < notes.Count; i++)
        {
            var n = notes[i];
            if (_trashCards.TryGetValue(n.Id, out var card))
            {
                card.Update(n, null);
            }
            else
            {
                card = new NoteCard(n, inTrash: true);
                WireSelection(card);
                _trashCards[n.Id] = card;
                TrashPanel.Children.Insert(Math.Min(i, TrashPanel.Children.Count), card);
                if (animate)
                {
                    void Enter(object s, RoutedEventArgs e) { card.Loaded -= Enter; UiHelpers.PlayPop(card, delayMs: 200); }
                    card.Loaded += Enter;
                }
            }
        }
        UpdateTrashEmpty();
        EmptyTrashButton.IsEnabled = notes.Count > 0;
    }

    private async void EmptyTrashButton_Click(object sender, RoutedEventArgs e)
    {
        var ids = NoteStore.Instance.GetTrash().Select(n => n.Id).ToList();
        if (await WindowManager.DeleteForeverAsync(ids, Content.XamlRoot)) ClearSelection();
    }

    // ---------- settings ----------

    private void StartupSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (!_initializingSettings) Startup.SetEnabled(StartupSwitch.IsOn);
    }

    // ---------- sync ----------

    private async void SyncSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (_initializingSettings || SyncSwitch.IsOn == Sync.Enabled) return;
        if (!Sync.SetEnabled(SyncSwitch.IsOn))
        {
            // No OneDrive found: let them choose a folder (any folder another sync app keeps in step works too).
            var folder = await PickFolderAsync();
            if (folder != null)
            {
                Sync.SetFolder(folder);
                Sync.SetEnabled(true);
            }
            _initializingSettings = true;
            SyncSwitch.IsOn = Sync.Enabled;
            _initializingSettings = false;
        }
        UpdateSyncText();
    }

    private async void SyncFolderButton_Click(object sender, RoutedEventArgs e)
    {
        if (await PickFolderAsync() is { } folder) Sync.SetFolder(folder);
        UpdateSyncText();
    }

    private async Task<string?> PickFolderAsync()
    {
        var picker = new Windows.Storage.Pickers.FolderPicker { SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.DocumentsLibrary };
        picker.FileTypeFilter.Add("*");
        InitializeWithWindow.Initialize(picker, _hwnd);
        return (await picker.PickSingleFolderAsync())?.Path;
    }

    private void UpdateSyncText()
    {
        SyncFolderText.Text = Sync.Folder is { } f ? $"Folder: {f}" : "OneDrive isn't set up on this PC: choose a folder to sync with.";
        SyncStatusText.Text = Sync.Enabled ? Sync.Status : "";
        SyncStatusText.Visibility = SyncStatusText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        AboutText.Text = Sync.Enabled
            ? $"Dogear {Updater.CurrentName}. Your notes are stored on this PC and synced through the folder above."
            : $"Dogear {Updater.CurrentName}. Your notes are stored only on this PC.";
    }

    private void ConfirmDeleteSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (!_initializingSettings) NoteStore.Instance.ConfirmBeforeDelete = ConfirmDeleteSwitch.IsOn;
    }

    private void EditInListSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (!_initializingSettings) NoteStore.Instance.EditInList = EditInListSwitch.IsOn;
    }

    private void TraySwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (_initializingSettings) return;
        NoteStore.Instance.ShowInTray = TraySwitch.IsOn;
        WindowManager.ApplyTraySetting();
    }

    private void Theme_Checked(object sender, RoutedEventArgs e)
    {
        if (!_initializingSettings && sender is RadioButton { Tag: string mode }) ThemeService.SetMode(mode);
    }

    // ---------- updates ----------

    /// <summary>Shows the update banner (unless closed for this version) and the update status in Settings.</summary>
    private void ShowUpdate()
    {
        if (Updater.Latest is { } release)
        {
            UpdateBar.Title = $"Dogear {release.Name} is available";
            // While downloading, or if that failed, say so; otherwise the title says it all.
            UpdateBar.Message = Updater.Busy || Updater.Status.StartsWith("Couldn't download") ? Updater.Status : "";
            UpdateButton.Content = Updater.IsInstalled ? "Update" : "Download";
            UpdateButton.IsEnabled = !Updater.Busy;
        }
        UpdateBar.IsOpen = Updater.Latest != null && !Updater.BannerDismissed;
        // Settings offers it too (even with the banner closed), right under "Check for updates".
        SettingsUpdateButton.Visibility = Updater.Latest != null ? Visibility.Visible : Visibility.Collapsed;
        if (Updater.Latest is { } r)
        {
            SettingsUpdateButton.Content = (Updater.IsInstalled ? "Update to Dogear " : "Download Dogear ") + r.Name;
            SettingsUpdateButton.IsEnabled = !Updater.Busy;
        }
        UpdateStatusText.Text = Updater.Status;
        UpdateStatusText.Visibility = Updater.Status.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateButton_Click(object sender, RoutedEventArgs e) => _ = Updater.InstallAsync();

    private void WhatsNewButton_Click(object sender, RoutedEventArgs e) => Updater.OpenPage();

    private void UpdateBar_CloseButtonClick(InfoBar sender, object args) => Updater.DismissBanner();

    private void CheckUpdatesButton_Click(object sender, RoutedEventArgs e) => _ = Updater.CheckAsync(manual: true);

    private void UpdateSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (!_initializingSettings) NoteStore.Instance.AutoUpdate = UpdateSwitch.IsOn;
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{NoteStore.DataFolder}\"") { UseShellExecute = true });
}
