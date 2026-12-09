using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Dogear.Interop;
using Dogear.Models;
using Dogear.Services;
using Windows.Graphics;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;
using Windows.System;
using Microsoft.UI.Text;
using Windows.UI;
using WinRT.Interop;
using DispatcherQueueTimer = Microsoft.UI.Dispatching.DispatcherQueueTimer;

namespace Dogear.Views;

public sealed partial class NoteWindow : Window
{
    private const double DefaultWidth = 340;   // DIPs
    private const double DefaultHeight = 350;
    private const double MinWidth = 240;       // DIPs: the formatting toolbar at its tightest still fits
    private const double MinHeight = 160;      // header + toolbar + a few lines of text
    private const double StripHeight = 8;      // unfocused colour strip

    public Note Note { get; }

    private readonly IntPtr _hwnd;
    private readonly DispatcherQueueTimer _saveTimer;
    private readonly DispatcherQueueTimer _boundsTimer;
    private readonly DispatcherQueueTimer _toolbarTimer;
    private bool _loading;
    private bool _dirty;
    private bool _closed;
    private bool _deleted;

    // Brushes are created once and re-coloured in place, so every control that references them updates live.
    private readonly SolidColorBrush _body = new(), _glyph = new(), _headerHover = new(), _headerPressed = new();
    private readonly SolidColorBrush _text = new(), _placeholder = new(), _selection = new(), _separator = new();
    private readonly SolidColorBrush _tbFg = new(), _tbHover = new(), _tbPressed = new(), _tbChecked = new(), _tbCheckedHover = new();
    private readonly SolidColorBrush _menuBg = new(), _menuFg = new(), _menuHover = new(), _menuPressed = new();
    private Color _header, _strip; // the focused header colour and the (deeper) unfocused colour strip
    private readonly SolidColorBrush _headerFill = new(); // the header bar's own fill, blended between _header and _strip
    private bool _active;

    /// <param name="anchor">A new note opens beside this window.</param>
    /// <param name="at">A new note opens with its top-left corner near this screen point (the mouse pointer).</param>
    public NoteWindow(Note note, AppWindow? anchor = null, PointInt32? at = null)
    {
        Note = note;
        InitializeComponent();
        _hwnd = WindowNative.GetWindowHandle(this);

        SetupResources();
        SetupChrome();
        PlaceWindow(anchor, at);
        SetupAccelerators();

        _saveTimer = DispatcherQueue.CreateTimer();
        _saveTimer.Interval = TimeSpan.FromMilliseconds(500);
        _saveTimer.IsRepeating = false;
        _saveTimer.Tick += (_, _) => SaveContent();

        _boundsTimer = DispatcherQueue.CreateTimer();
        _boundsTimer.Interval = TimeSpan.FromMilliseconds(400);
        _boundsTimer.IsRepeating = false;
        _boundsTimer.Tick += (_, _) => SaveBounds();

        LoadContent();
        ApplyColors();
        Editor.Document.ClearUndoRedoHistory(); // colouring the loaded text isn't something to undo
        RichText.UndoStepOnPause(Editor);
        RichText.EnableChecklists(Editor);

        ApplyPin();
        Root.Loaded += (_, _) => UiHelpers.NameButtonsFromTooltips(Root);
        SetHeaderOpen(true); // opens focused; no transitions yet, so this doesn't animate
        UiHelpers.FadeOnShowHide(HeaderButtons, showMs: 160, hideMs: 160);
        // The toolbar fades via its contents and only collapses once the header has finished sliding (see OnActivated).
        foreach (var part in new UIElement[] { Toolbar, FormatButtons, ToolbarSeparator })
            part.OpacityTransition = new ScalarTransition { Duration = TimeSpan.FromMilliseconds(140) };
        _toolbarTimer = DispatcherQueue.CreateTimer();
        _toolbarTimer.Interval = HeaderSlide + TimeSpan.FromMilliseconds(150);
        _toolbarTimer.IsRepeating = false;
        _toolbarTimer.Tick += (_, _) =>
        {
            if (_headerOpen) return;
            // Re-laying out the editor with its slide transition attached replays the slide from the old offset
            // (the text drops, then glides back), so detach it first; OnActivated re-attaches it for the next slide.
            Editor.TranslationTransition = null;
            Toolbar.Visibility = Visibility.Collapsed;
            Editor.Padding = EditorPadding(open: false);
        };

        Activated += OnActivated;
        AppWindow.Changed += OnAppWindowChanged;
        Closed += OnClosed;
        ThemeService.ThemeChanged += OnThemeChanged;
        NoteStore.Instance.NoteChanged += OnStoreNoteChanged;
    }

    /// <summary>
    /// Keeps this window in step with edits made elsewhere (the list's inline editor, the list's colour menu).
    /// </summary>
    private void OnStoreNoteChanged(Note changed, object? origin)
    {
        if (_closed || ReferenceEquals(origin, this) || changed.Id != Note.Id) return;

        if (changed.Rtf != Note.Rtf && !_dirty)
        {
            Note.Rtf = changed.Rtf;
            Note.PlainText = changed.PlainText;
            Note.Modified = changed.Modified;
            int caret = Sel.StartPosition;
            _loading = true;
            RichText.Load(Editor, Note.Rtf, Palette.Get(Note.Color, ThemeService.IsDark).Text);
            _loadedRtf = RichText.Read(Editor).Rtf;
            _loading = false;
            Sel.SetRange(caret, caret);
            UpdateTitle();
        }
        if (changed.Color != Note.Color)
        {
            Note.Color = changed.Color;
            ApplyColors();
        }
        if (changed.IsPinned != Note.IsPinned)
        {
            Note.IsPinned = changed.IsPinned;
            ApplyPin();
        }
    }

    // ---------- setup ----------

    private void SetupChrome()
    {
        // Keep the resizable Win11 frame (rounded corners + shadow) with no system title bar; the header's drag
        // area stands in for it.
        _presenter = OverlappedPresenter.Create();
        _presenter.IsMaximizable = false;
        _presenter.IsMinimizable = false;
        _presenter.SetBorderAndTitleBar(true, false);
        AppWindow.SetPresenter(_presenter);
        _drag = new DragRegion(AppWindow);
        _drag.Set(DragArea);

        Win32.ApplyNoteFrame(_hwnd);
        // Never narrower than the formatting toolbar at its tightest, and always room for a few lines of text.
        _minSize = new MinSizeHook(_hwnd, MinWidth, MinHeight);
        AppWindow.SetIcon(App.IconPath);
    }

    private MinSizeHook? _minSize;
    private DragRegion _drag = null!;
    private OverlappedPresenter _presenter = null!;

    private void PlaceWindow(AppWindow? anchor, PointInt32? at)
    {
        double scale = Win32.ScaleFor(_hwnd);
        int gap = (int)(8 * scale);

        if (!Note.HasBounds)
        {
            Note.Width = (int)(DefaultWidth * scale);
            Note.Height = (int)(DefaultHeight * scale);
            if (at is { } point)
            {
                // Just below-right of the pointer, so the pointer rests on the note's header.
                Note.X = point.X - gap * 3;
                Note.Y = point.Y - gap * 2;
            }
            else if (anchor != null)
            {
                // A new note opens right beside the current one.
                var a = anchor;
                Note.X = a.Position.X + a.Size.Width + gap;
                Note.Y = a.Position.Y;
                var wa = DisplayArea.GetFromWindowId(a.Id, DisplayAreaFallback.Nearest).WorkArea;
                if (Note.X + Note.Width > wa.X + wa.Width)
                    Note.X = a.Position.X - gap - Note.Width; // no room on the right: try the left
            }
            else
            {
                var wa = DisplayArea.Primary.WorkArea;
                Note.X = wa.X + (wa.Width - Note.Width) / 2;
                Note.Y = wa.Y + wa.Height / 5;
            }

            // Never stack a new note exactly on top of an open one: cascade down-right instead.
            int step = (int)(28 * scale);
            var area0 = DisplayArea.GetFromRect(new RectInt32(Note.X, Note.Y, Note.Width, Note.Height), DisplayAreaFallback.Nearest).WorkArea;
            Note.X = Math.Clamp(Note.X, area0.X, area0.X + area0.Width - Note.Width);
            Note.Y = Math.Clamp(Note.Y, area0.Y, area0.Y + area0.Height - Note.Height);
            for (int i = 0; i < 20 && WindowManager.IsPositionTaken(Note.X, Note.Y, step / 2); i++)
            {
                Note.X += step;
                Note.Y += step;
                if (Note.X + Note.Width > area0.X + area0.Width || Note.Y + Note.Height > area0.Y + area0.Height)
                    (Note.X, Note.Y) = (area0.X + step * (i % 5), area0.Y + step); // wrap back to the top-left
            }
        }

        // Notes saved smaller than the minimum (older versions allowed it) grow to fit.
        Note.Width = Math.Max(Note.Width, (int)(MinWidth * scale));
        Note.Height = Math.Max(Note.Height, (int)(MinHeight * scale));

        // Keep the note fully on a monitor that still exists (monitors can be unplugged between runs).
        var rect = new RectInt32(Note.X, Note.Y, Note.Width, Note.Height);
        var area = DisplayArea.GetFromRect(rect, DisplayAreaFallback.Nearest).WorkArea;
        int w = Math.Min(Note.Width, area.Width);
        int h = Math.Min(Note.Height, area.Height);
        int x = Math.Clamp(Note.X, area.X, area.X + area.Width - w);
        int y = Math.Clamp(Note.Y, area.Y, area.Y + area.Height - h);
        (Note.X, Note.Y, Note.Width, Note.Height) = (x, y, w, h);

        AppWindow.MoveAndResize(new RectInt32(x, y, w, h));
        NoteStore.Instance.Save(Note, this, touchModified: false); // persist the computed placement right away
    }

    /// <summary>
    /// Puts the caret in the editor once the window has settled in front. Taking the keyboard from another app
    /// (Ctrl+Alt+N) moves the window's inner focus after activation, so focusing the editor then didn't last.
    /// </summary>
    public void FocusEditorWhenSettled()
    {
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(150);
        timer.IsRepeating = false;
        timer.Tick += (_, _) =>
        {
            if (!_closed && _active) Editor.Focus(FocusState.Keyboard); // even if it reports focus: that can be stale

        };
        timer.Start();
    }

    /// <summary>Re-applies the saved bounds after the window is first shown (the first Activate can move it).</summary>
    public void EnsurePlacement()
    {
        var p = AppWindow.Position;
        var s = AppWindow.Size;
        if (p.X != Note.X || p.Y != Note.Y || s.Width != Note.Width || s.Height != Note.Height)
            AppWindow.MoveAndResize(new RectInt32(Note.X, Note.Y, Note.Width, Note.Height));
    }

    private void SetupResources()
    {
        Root.Background = _body;
        HeaderFill.Background = _headerFill;
        ToolbarSeparator.Background = _separator;

        // Header buttons (lightweight styling: these keys override the Button template's theme resources).
        var hr = HeaderButtons.Resources;
        hr["ButtonBackground"] = UiHelpers.Transparent;
        hr["ButtonBackgroundPointerOver"] = _headerHover;
        hr["ButtonBackgroundPressed"] = _headerPressed;
        hr["ButtonForeground"] = _glyph;
        hr["ButtonForegroundPointerOver"] = _glyph;
        hr["ButtonForegroundPressed"] = _glyph;
        hr["ButtonBorderBrush"] = UiHelpers.Transparent;
        hr["ButtonBorderBrushPointerOver"] = UiHelpers.Transparent;
        hr["ButtonBorderBrushPressed"] = UiHelpers.Transparent;

        // Toolbar buttons.
        var tr = Toolbar.Resources;
        foreach (var state in new[] { "", "PointerOver", "Pressed", "Checked", "CheckedPointerOver", "CheckedPressed" })
        {
            tr["ToggleButtonForeground" + state] = _tbFg;
            tr["ToggleButtonBorderBrush" + state] = UiHelpers.Transparent;
        }
        tr["ToggleButtonBackground"] = UiHelpers.Transparent;
        tr["ToggleButtonBackgroundPointerOver"] = _tbHover;
        tr["ToggleButtonBackgroundPressed"] = _tbPressed;
        tr["ToggleButtonBackgroundChecked"] = _tbChecked;
        tr["ToggleButtonBackgroundCheckedPointerOver"] = _tbCheckedHover;
        tr["ToggleButtonBackgroundCheckedPressed"] = _tbPressed;
        tr["ButtonBackground"] = UiHelpers.Transparent;
        tr["ButtonBackgroundPointerOver"] = _tbHover;
        tr["ButtonBackgroundPressed"] = _tbPressed;
        foreach (var state in new[] { "", "PointerOver", "Pressed" })
        {
            tr["ButtonForeground" + state] = _tbFg;
            tr["ButtonBorderBrush" + state] = UiHelpers.Transparent;
        }

        // Editor: no box, no focus underline, note-coloured text and selection.
        var er = Editor.Resources;
        foreach (var state in new[] { "", "PointerOver", "Focused", "Disabled" })
        {
            er["TextControlBackground" + state] = UiHelpers.Transparent;
            er["TextControlBorderBrush" + state] = UiHelpers.Transparent;
            er["TextControlForeground" + state] = _text;
            er["TextControlPlaceholderForeground" + state] = _placeholder;
        }
        er["TextControlSelectionHighlightColor"] = _selection;
        er["TextControlBorderThemeThickness"] = new Thickness(0);
        er["TextControlBorderThemeThicknessFocused"] = new Thickness(0);
        Editor.SelectionHighlightColor = _selection;
        Editor.SelectionHighlightColorWhenNotFocused = _selection;

        // "…" menu rows.
        MenuPanel.Background = _menuBg;
        UiHelpers.StyleButton(MenuPanel.Resources, _menuFg, UiHelpers.Transparent, _menuHover, _menuPressed);
        BuildSwatches();
    }

    private void SetupAccelerators()
    {
        Root.KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;
        AddAccelerator(VirtualKey.N, VirtualKeyModifiers.Control, () => WindowManager.NewNote(AppWindow));
        AddAccelerator(VirtualKey.W, VirtualKeyModifiers.Control, Close);
        AddAccelerator(VirtualKey.D, VirtualKeyModifiers.Control, () => _ = DeleteAsync());
        AddAccelerator(VirtualKey.Escape, VirtualKeyModifiers.None, () => HideMenu());
        AddAccelerator(VirtualKey.T, VirtualKeyModifiers.Control, ToggleStrikethrough);
        AddAccelerator(VirtualKey.L, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift, ToggleBullets);
    }

    private void AddAccelerator(VirtualKey key, VirtualKeyModifiers mods, Action action)
    {
        var acc = new KeyboardAccelerator { Key = key, Modifiers = mods };
        acc.Invoked += (_, e) => { e.Handled = true; action(); };
        Root.KeyboardAccelerators.Add(acc);
    }

    // ---------- colours / theme ----------

    private void ApplyColors()
    {
        bool dark = ThemeService.IsDark;
        var c = Palette.Get(Note.Color, dark);
        Root.RequestedTheme = dark ? ElementTheme.Dark : ElementTheme.Light;

        _body.Color = c.Body;
        _header = c.Header;
        // Light pastels are too close to the body for a thin strip to read; deepen the strip a little.
        _strip = dark ? c.Header : UiHelpers.Darken(c.Header, Note.Color == Palette.DarkNote ? 0 : 0.14);
        _headerFill.Color = _active ? _header : _strip;
        _glyph.Color = c.Glyph;
        var headerOverlay = Note.Color == Palette.DarkNote ? Color.FromArgb(255, 255, 255, 255) : Color.FromArgb(255, 0, 0, 0);
        _headerHover.Color = Palette.WithAlpha(headerOverlay, 0x1F);
        _headerPressed.Color = Palette.WithAlpha(headerOverlay, 0x33);

        _text.Color = c.Text;
        _placeholder.Color = c.Placeholder;
        _selection.Color = dark ? Palette.WithAlpha(c.Header, 0x99) : Palette.WithAlpha(UiHelpers.Darken(c.Header, 0.25), 0x99);
        _separator.Color = Palette.WithAlpha(c.Overlay, 0x14);

        _tbFg.Color = dark ? Palette.Hex("#D0D0D0") : (Note.Color == Palette.DarkNote ? Palette.Hex("#F0F0F0") : Palette.Hex("#3A3A3A"));
        _tbHover.Color = Palette.WithAlpha(c.Overlay, 0x14);
        _tbPressed.Color = Palette.WithAlpha(c.Overlay, 0x26);
        _tbChecked.Color = Palette.WithAlpha(c.Overlay, 0x1D);
        _tbCheckedHover.Color = Palette.WithAlpha(c.Overlay, 0x24);

        _menuBg.Color = dark ? Palette.Hex("#3B3B3B") : UiHelpers.Darken(c.Body, 0.04);
        _menuFg.Color = c.Text;
        _menuHover.Color = Palette.WithAlpha(c.Overlay, 0x14);
        _menuPressed.Color = Palette.WithAlpha(c.Overlay, 0x24);
        UpdateSwatches();

        // Explicit text colour: text reloaded into a live editor would otherwise draw black (see RichText.Load).
        bool wasLoading = _loading;
        _loading = true;
        RichText.ApplyTextColor(Editor, c.Text);
        _loading = wasLoading;
    }

    private void OnThemeChanged() => ApplyColors();

    // ---------- focus state ----------

    private static readonly TimeSpan HeaderSlide = TimeSpan.FromMilliseconds(200);
    private bool _headerOpen = true;

    /// <summary>
    /// Full header (focused) or thin strip. The editor's layout never moves: it always starts under the strip and is
    /// pushed down by a render offset (Translation) while the header is open. Moving or resizing the editor in layout
    /// instead makes its text flash out of place for a frame or two, because the text is drawn on its own surface
    /// that is re-positioned late. So the editor always spans the toolbar row, and the toolbar's space (plus the
    /// offset) is reserved with bottom padding. When closing, the padding is only removed (by _toolbarTimer) after
    /// the slide has finished, while the toolbar's contents fade out.
    /// </summary>
    private void SetHeaderOpen(bool open)
    {
        double full = (double)Application.Current.Resources["NoteHeaderHeight"];
        float lift = (float)(full - StripHeight);
        Editor.Translation = new System.Numerics.Vector3(0, open ? lift : 0, 0);
        _toolbarTimer?.Stop();
        if (open)
        {
            Editor.Padding = EditorPadding(open: true);
            Toolbar.Visibility = Visibility.Visible;
        }
        else _toolbarTimer?.Start();
        FormatButtons.Opacity = ToolbarSeparator.Opacity = open ? 1 : 0;
        FormatButtons.IsHitTestVisible = open;
        HeaderFill.Scale = new System.Numerics.Vector3(1, open ? 1 : (float)(StripHeight / full), 1);
    }

    /// <summary>Editor padding: the base 13,14,13,10, plus (when open) the toolbar and the editor's downward offset.</summary>
    private static Thickness EditorPadding(bool open)
    {
        var res = Application.Current.Resources;
        double reserved = open ? (double)res["NoteHeaderHeight"] - StripHeight + (double)res["NoteToolbarHeight"] : 0;
        return new Thickness(13, 14, 13, 10 + reserved);
    }

    private void OnActivated(object sender, WindowActivatedEventArgs args)
    {
        bool active = args.WindowActivationState != WindowActivationState.Deactivated;
        // The text glides up under the thin strip when the note isn't focused, and back down when it is.
        if (active != _headerOpen)
        {
            _headerOpen = active;
            Editor.TranslationTransition ??= new Vector3Transition { Duration = HeaderSlide };
            HeaderFill.ScaleTransition ??= new Vector3Transition { Duration = HeaderSlide };
            SetHeaderOpen(active);
        }
        _active = active;
        // Blend between the header colour and the (deeper) strip colour as it grows or shrinks.
        // The brush keeps the final colour itself (not held by the animation), so a later colour change still applies.
        var from = _headerFill.Color;
        _headerFill.Color = active ? _header : _strip;
        var fade = new Microsoft.UI.Xaml.Media.Animation.ColorAnimation
        {
            From = from,
            To = _headerFill.Color,
            Duration = HeaderSlide,
            EnableDependentAnimation = true,
            FillBehavior = Microsoft.UI.Xaml.Media.Animation.FillBehavior.Stop,
        };
        var sb = new Microsoft.UI.Xaml.Media.Animation.Storyboard();
        Microsoft.UI.Xaml.Media.Animation.Storyboard.SetTarget(fade, _headerFill);
        Microsoft.UI.Xaml.Media.Animation.Storyboard.SetTargetProperty(fade, "Color");
        sb.Children.Add(fade);
        sb.Begin();
        HeaderButtons.Visibility = active ? Visibility.Visible : Visibility.Collapsed;

        if (active)
        {
            NoteStore.Instance.SetSetting("lastColor", Note.Color);
            // An activated note is ready to type into (keeps the existing caret position).
            if (Editor.FocusState == FocusState.Unfocused)
                Editor.Focus(FocusState.Programmatic);
        }
        else
        {
            HideMenu();
            FlushSave(); // save as soon as you click away
        }
    }

    // ---------- load / save ----------

    private void LoadContent()
    {
        _loading = true;
        RichText.Load(Editor, Note.Rtf);
        _loadedRtf = RichText.Read(Editor).Rtf;
        _loading = false;
        UpdateTitle();
    }

    /// <summary>
    /// The editor's own RTF right after loading (or the last save). The editor rewrites stored RTF in its own form,
    /// so comparing with this, not Note.Rtf, tells whether the user actually changed anything.
    /// </summary>
    private string? _loadedRtf;

    /// <summary>
    /// True until the editor is on screen: it applies its font to the loaded text then (raising TextChanged), which
    /// isn't an edit. Once it has settled, its RTF becomes the baseline.
    /// </summary>
    private bool _settling = true;

    private void Editor_Loaded(object sender, RoutedEventArgs e) =>
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (_closed) return;
            // Not if something was already inserted (a quick screenshot can land first): it would become the
            // "unchanged" baseline and never be saved, so the note looked empty and was thrown away.
            if (!_dirty) _loadedRtf = RichText.Read(Editor).Rtf;
            _settling = false;
            // A window activated before its editor had loaded (Ctrl+Alt+N from another app) couldn't focus it then.
            if (_active && Editor.FocusState == FocusState.Unfocused) Editor.Focus(FocusState.Programmatic);
        });

    private void Editor_TextChanged(object sender, RoutedEventArgs e)
    {
        RichText.SyncPlaceholder(Editor);
        if (_loading || _settling) return;
        ScheduleSave();
    }

    private void ScheduleSave()
    {
        _dirty = true;
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void FlushSave()
    {
        _saveTimer.Stop();
        if (_dirty) SaveContent();
    }

    private void SaveContent()
    {
        if (_closed) return;
        var (rtf, plain) = RichText.Read(Editor);
        _dirty = false;
        // The editor can raise TextChanged just after loading; don't bump "modified" when nothing changed.
        if (rtf == _loadedRtf || (rtf == Note.Rtf && plain == Note.PlainText)) return;
        _loadedRtf = rtf;
        (Note.Rtf, Note.PlainText) = (rtf, plain);
        NoteStore.Instance.Save(Note, this);
        UpdateTitle();
    }

    private void UpdateTitle()
    {
        var first = Note.PlainText.Split('\r', '\n').FirstOrDefault(l => !string.IsNullOrWhiteSpace(l))?.Trim();
        Title = string.IsNullOrEmpty(first) ? "Dogear note" : first.Length > 60 ? first[..60] + "…" : first;
    }

    private void OnAppWindowChanged(AppWindow sender, AppWindowChangedEventArgs args)
    {
        if (args.DidPositionChange || args.DidSizeChange)
        {
            _boundsTimer.Stop();
            _boundsTimer.Start();
        }
    }

    private void SaveBounds()
    {
        if (_closed) return;
        var p = AppWindow.Position;
        var s = AppWindow.Size;
        if (p.X == Note.X && p.Y == Note.Y && s.Width == Note.Width && s.Height == Note.Height) return;
        (Note.X, Note.Y, Note.Width, Note.Height) = (p.X, p.Y, s.Width, s.Height);
        NoteStore.Instance.Save(Note, this, touchModified: false);
    }

    /// <summary>Closes the window for a note that is being deleted (skips the final save).</summary>
    public void CloseAsDeleted()
    {
        _deleted = true;
        Close();
    }

    private void OnClosed(object sender, WindowEventArgs args)
    {
        _drag.Detach(); // layout can still run during close; the drag area must stop updating first
        _boundsTimer.Stop();
        _saveTimer.Stop();
        ThemeService.ThemeChanged -= OnThemeChanged;
        NoteStore.Instance.NoteChanged -= OnStoreNoteChanged;
        if (_deleted) { _closed = true; return; }

        SaveBounds();
        FlushSave();
        _closed = true;

        if (WindowManager.IsQuitting) return; // quitting from the tray: the note stays open for next time

        if (Note.IsEmpty)
        {
            // Closing an empty note throws it away.
            NoteStore.Instance.Delete(Note.Id);
        }
        else
        {
            Note.IsOpen = false;
            NoteStore.Instance.Save(Note, this, touchModified: false);
        }
    }

    // ---------- header buttons ----------

    private void NewButton_Click(object sender, RoutedEventArgs e) => WindowManager.NewNote(AppWindow);

    private void MenuButton_Click(object sender, RoutedEventArgs e) => ShowMenu();

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

    private void Toolbar_SizeChanged(object sender, SizeChangedEventArgs e) =>
        UiHelpers.FitToolbar(FormatButtons, e.NewSize.Width - FormatButtons.Margin.Left - FormatButtons.Margin.Right, maxSpacing: 14);

    // ---------- "…" menu ----------

    private const double MenuHeight = 56 + 52 * 2;
    private readonly List<(string Name, Button Button, FontIcon Check, SolidColorBrush Brush, SolidColorBrush Hover)> _swatches = new();

    private void BuildSwatches()
    {
        for (int i = 0; i < Palette.Names.Length; i++)
        {
            string name = Palette.Names[i];
            SwatchRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var brush = new SolidColorBrush();
            var hover = new SolidColorBrush();
            var check = new FontIcon { Glyph = "", FontSize = 14 };
            var b = new Button
            {
                Content = check,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                CornerRadius = new CornerRadius(0),
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0),
                AllowFocusOnInteraction = false,
            };
            ToolTipService.SetToolTip(b, name);
            UiHelpers.StyleButton(b.Resources, _glyph, brush, hover, hover);
            b.Click += (_, _) => { SetColor(name); HideMenu(); };
            Grid.SetColumn(b, i);
            SwatchRow.Children.Add(b);
            _swatches.Add((name, b, check, brush, hover));
        }
    }

    private void UpdateSwatches()
    {
        bool dark = ThemeService.IsDark;
        foreach (var s in _swatches)
        {
            var c = Palette.Get(s.Name, dark);
            s.Brush.Color = dark ? c.Swatch : c.Body;
            s.Hover.Color = UiHelpers.Darken(s.Brush.Color, 0.08);
            s.Check.Foreground = new SolidColorBrush(c.Glyph);
            s.Check.Visibility = s.Name == Note.Color ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private void ShowMenu()
    {
        if (MenuLayer.Visibility == Visibility.Visible) { HideMenu(); return; }
        _menuClosing?.Stop();
        _menuFading?.Stop();
        _menuClosing = _menuFading = null;
        MenuLayer.Visibility = Visibility.Visible;
        Toolbar.Opacity = 0.4;
        Animate(MenuSlide, "Y", -MenuHeight, 0, 240, Microsoft.UI.Xaml.Media.Animation.EasingMode.EaseOut);
        Animate(MenuPanel, "Opacity", 0, 1, 160, Microsoft.UI.Xaml.Media.Animation.EasingMode.EaseOut);
    }

    private Microsoft.UI.Xaml.Media.Animation.Storyboard? _menuClosing, _menuFading;

    /// <summary>Slides the menu back up, then hides it.</summary>
    private void HideMenu()
    {
        if (MenuLayer.Visibility != Visibility.Visible || _menuClosing != null) return;
        Toolbar.Opacity = 1;
        // Slides away with the movement spread out (a pure ease-in bunches it at the end, which reads as vanishing),
        // and only fades in the second half so the slide is seen.
        _menuFading = Animate(MenuPanel, "Opacity", 1, 0, 160, Microsoft.UI.Xaml.Media.Animation.EasingMode.EaseIn, beginMs: 160);
        var slide = Animate(MenuSlide, "Y", 0, -MenuHeight, 320, Microsoft.UI.Xaml.Media.Animation.EasingMode.EaseInOut);
        _menuClosing = slide;
        slide.Completed += (_, _) =>
        {
            if (_menuClosing != slide) return; // reopened meanwhile
            _menuClosing = null;
            MenuLayer.Visibility = Visibility.Collapsed;
        };
    }

    private static Microsoft.UI.Xaml.Media.Animation.Storyboard Animate(DependencyObject target, string property, double from, double to, int ms,
        Microsoft.UI.Xaml.Media.Animation.EasingMode mode, int beginMs = 0)
    {
        var anim = new Microsoft.UI.Xaml.Media.Animation.DoubleAnimation
        {
            From = from,
            To = to,
            Duration = TimeSpan.FromMilliseconds(ms),
            EasingFunction = new Microsoft.UI.Xaml.Media.Animation.CubicEase { EasingMode = mode },
            BeginTime = TimeSpan.FromMilliseconds(beginMs),
        };
        var sb = new Microsoft.UI.Xaml.Media.Animation.Storyboard();
        Microsoft.UI.Xaml.Media.Animation.Storyboard.SetTarget(anim, target);
        Microsoft.UI.Xaml.Media.Animation.Storyboard.SetTargetProperty(anim, property);
        sb.Children.Add(anim);
        sb.Begin();
        return sb;
    }

    private void MenuDismiss_Tapped(object sender, TappedRoutedEventArgs e) => HideMenu();

    private void NotesListItem_Click(object sender, RoutedEventArgs e)
    {
        HideMenu();
        WindowManager.ShowList();
    }

    private async void DeleteItem_Click(object sender, RoutedEventArgs e)
    {
        HideMenu();
        await DeleteAsync();
    }

    private async Task DeleteAsync()
    {
        FlushSave();
        await WindowManager.DeleteNoteAsync(Note.Id, Root.XamlRoot);
    }

    public void SetColor(string name)
    {
        if (Note.Color == name) return;
        Note.Color = name;
        NoteStore.Instance.SetSetting("lastColor", name);
        NoteStore.Instance.Save(Note, this, touchModified: false);
        ApplyColors();
    }

    // ---------- formatting ----------

    private ITextSelection Sel => Editor.Document.Selection;

    private void Bold_Click(object sender, RoutedEventArgs e) => Format(RichText.ToggleBold);
    private void Italic_Click(object sender, RoutedEventArgs e) => Format(RichText.ToggleItalic);
    private void Underline_Click(object sender, RoutedEventArgs e) => Format(RichText.ToggleUnderline);
    private void Strike_Click(object sender, RoutedEventArgs e) => ToggleStrikethrough();
    private void Bullets_Click(object sender, RoutedEventArgs e) => ToggleBullets();

    private void ToggleStrikethrough() => Format(RichText.ToggleStrikethrough);
    private void ToggleBullets() => Format(RichText.CycleList);

    private void Format(Action<RichEditBox> apply)
    {
        apply(Editor);
        SyncToolbar();
        ScheduleSave();
        Editor.Focus(FocusState.Programmatic);
    }

    private void Editor_SelectionChanged(object sender, RoutedEventArgs e) => SyncToolbar();

    private void SyncToolbar() =>
        RichText.SyncToggles(Editor, BoldButton, ItalicButton, UnderlineButton, StrikeButton, BulletButton);

    // ---------- keep on top ----------

    private void PinButton_Click(object sender, RoutedEventArgs e) => SetPinned(!Note.IsPinned);

    private void SetPinned(bool pinned)
    {
        Note.IsPinned = pinned;
        NoteStore.Instance.Save(Note, this, touchModified: false);
        ApplyPin();
    }

    private void ApplyPin()
    {
        _presenter.IsAlwaysOnTop = Note.IsPinned;
        string label = Note.IsPinned ? "Stop keeping on top" : "Keep on top";
        ToolTipService.SetToolTip(PinButton, label);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(PinButton, label);
        PinIcon.Glyph = Note.IsPinned ? "\uE841" : "\uE718"; // filled pin when on, outline when off
    }

    // ---------- screenshot ----------

    private async void Screenshot_Click(object sender, RoutedEventArgs e)
    {
        using var shot = await ScreenClip.CaptureAsync();
        if (shot == null || _closed) return;
        Activate();
        await InsertImageAsync(shot);
    }

    private async void Image_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.PicturesLibrary };
        foreach (var ext in new[] { ".png", ".jpg", ".jpeg", ".gif", ".bmp" }) picker.FileTypeFilter.Add(ext);
        InitializeWithWindow.Initialize(picker, _hwnd);
        var file = await picker.PickSingleFileAsync();
        if (file == null) return;
        using var stream = await file.OpenReadAsync();
        await InsertImageAsync(stream);
    }

    private void Editor_Paste(object sender, TextControlPasteEventArgs e) =>
        RichText.HandlePaste(Editor, e, () => ImageWidth, ScheduleSave);

    /// <summary>Widest an inserted image may be: the editor's text width (or an estimate before first layout).</summary>
    private double ImageWidth => Editor.ActualWidth > 0
        ? Editor.ActualWidth - 34
        : AppWindow.Size.Width / Win32.ScaleFor(_hwnd) - 34;

    /// <summary>Inserts an image at the caret, scaled down to fit the note's width.</summary>
    public async Task InsertImageAsync(IRandomAccessStream stream)
    {
        await RichText.InsertImageAsync(Editor, stream, ImageWidth);
        ScheduleSave();
        Editor.Focus(FocusState.Programmatic);
    }
}
