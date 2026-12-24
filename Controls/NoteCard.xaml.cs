using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Dogear.Models;
using Dogear.Services;
using Windows.System;
using DispatcherQueueTimer = Microsoft.UI.Dispatching.DispatcherQueueTimer;

namespace Dogear.Controls;

/// <summary>
/// One note in the notes list. Collapsed: colour strip, timestamp (or … on hover), rich preview with search
/// highlights, folded corner when open on the desktop. Expanded: an inline editor with a mini toolbar.
/// </summary>
public sealed partial class NoteCard : UserControl
{
    public Note Note { get; private set; }
    public bool IsExpanded { get; private set; }

    /// <summary>A card on the Trash page: read-only, shows the days left, its menu restores or deletes for good.</summary>
    public bool InTrash { get; }

    /// <summary>Shown with an outline and a tick (the list keeps track of the selection).</summary>
    public bool IsSelected
    {
        get => _selected;
        set
        {
            _selected = value;
            SelectRing.Visibility = SelectCheck.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
        }
    }
    private bool _selected;

    /// <summary>
    /// Asked when the card is clicked, with whether Ctrl and Shift were held. Returns true when the click selected
    /// (or deselected) the card instead of opening it.
    /// </summary>
    public Func<NoteCard, bool, bool, bool>? Clicking { get; set; }

    /// <summary>"Select" from the card's menu.</summary>
    public event Action<NoteCard>? SelectRequested;

    /// <summary>Asked before the card's menu opens: a menu for the whole selection, or null for the card's own.</summary>
    public Func<NoteCard, MenuFlyout?>? SelectionMenu { get; set; }

    /// <summary>
    /// What fills the space the card gives up while it slides shut: nothing when a picture of the open card is
    /// shown there (see <see cref="CaptureCloseShotAsync"/>), otherwise the card's background colour.
    /// </summary>
    public Windows.UI.Color? ClosingFill => CloseShotHost.Visibility == Visibility.Visible ? null : _bg.Color;

    /// <summary>Raised just before this card expands, so the list can collapse any other expanded card.</summary>
    public event Action<NoteCard>? Expanding;

    /// <summary>Raised after the card collapses (the list re-sorts then).</summary>
    public event Action<NoteCard>? Collapsed;

    /// <summary>Raised when a collapsed card is pressed (it will open on release).</summary>
    public event Action<NoteCard>? Pressing;

    /// <summary>Inserts an image (e.g. a screenshot) into the inline editor.</summary>
    public async Task InsertImageAsync(Windows.Storage.Streams.IRandomAccessStream stream)
    {
        if (!IsExpanded) Expand();
        UpdateLayout(); // a card that just expanded hasn't been measured yet
        await RichText.InsertImageAsync(InlineEditor, stream, InlineImageWidth);
        ScheduleSave();
        InlineEditor.Focus(FocusState.Programmatic);
    }

    private readonly SolidColorBrush _bg = new(), _strip = new(), _stamp = new(), _text = new(), _placeholder = new(),
        _foldCut = new(), _foldFlap = new(), _foldShadow = new(), _foldCrease = new(), _overlay = new(), _hover = new(), _pressed = new(), _checked = new(), _selection = new();
    private readonly DispatcherQueueTimer _saveTimer;
    private string _query = "";
    private string? _previewKey;     // what the preview currently shows (rtf + query + theme)
    private string? _lastSavedRtf;   // last RTF this card wrote, to ignore its own change notifications
    private string? _loadedRtf;      // the editor's own RTF right after loading (or the last save)
    private bool _pressedDown, _dirty, _loadingEditor, _hovering, _settling;

    public NoteCard(Note note, bool inTrash = false)
    {
        Note = note;
        InTrash = inTrash;
        InitializeComponent();

        // Ease hover, press, expand and collapse instead of switching instantly.
        HoverOverlay.OpacityTransition = new ScalarTransition { Duration = TimeSpan.FromMilliseconds(120) };
        CardRoot.OpacityTransition = new ScalarTransition { Duration = TimeSpan.FromMilliseconds(100) };
        foreach (var e in new UIElement[] { CardButtons, Timestamp, Preview, EmptyText, InlineEditor, InlineToolbar })
            UiHelpers.FadeOnShowHide(e, showMs: 140, hideMs: 90);
        // What a card swaps out when it opens or closes goes at once: the card resizes at once, so fading these
        // out left them drawn past its edge, or doubled with what replaces them.
        foreach (var e in new UIElement[] { Preview, InlineEditor, InlineToolbar })
            Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.SetImplicitHideAnimation(e, null);
        // The text itself swaps at once too (preview <-> editor, in the same place): fading the incoming one in
        // from nothing left the card blank for a few frames.
        foreach (var e in new UIElement[] { Preview, InlineEditor })
            Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.SetImplicitShowAnimation(e, null);

        CardRoot.Background = _bg;
        Strip.Background = _strip;
        Timestamp.Foreground = _stamp;
        EmptyText.Foreground = _placeholder;
        FoldCut.Fill = _foldCut;
        FoldFlap.Fill = _foldFlap;
        FoldShadow.Fill = _foldShadow;
        FoldCrease.Stroke = _foldCrease;
        HoverOverlay.Background = _overlay;
        SelectRing.BorderBrush = _text;
        SelectCheck.Foreground = _text;
        CloseFill.Fill = _bg;
        CardRoot.SizeChanged += CardRoot_SizeChanged;
        UiHelpers.StyleTextControl(Preview.Resources, UiHelpers.Transparent, _text, _placeholder);
        UiHelpers.StyleTextControl(InlineEditor.Resources, UiHelpers.Transparent, _text, _placeholder);
        InlineEditor.SelectionHighlightColor = _selection;
        UiHelpers.StyleButton(CardButtons.Resources, _text, UiHelpers.Transparent, _hover, _pressed);
        StyleToolbar(InlineToolbar.Resources);

        _saveTimer = DispatcherQueue.CreateTimer();
        _saveTimer.Interval = TimeSpan.FromMilliseconds(500);
        _saveTimer.IsRepeating = false;
        _saveTimer.Tick += (_, _) => SaveInline();
        RichText.UndoStepOnPause(InlineEditor);
        RichText.EnableChecklists(InlineEditor);

        Update(note, null);
        Loaded += (_, _) => UiHelpers.NameButtonsFromTooltips(CardRoot);
    }

    private void StyleToolbar(ResourceDictionary r)
    {
        foreach (var s in new[] { "", "PointerOver", "Pressed", "Checked", "CheckedPointerOver", "CheckedPressed" })
        {
            r["ToggleButtonForeground" + s] = _text;
            r["ToggleButtonBorderBrush" + s] = UiHelpers.Transparent;
        }
        r["ToggleButtonBackground"] = UiHelpers.Transparent;
        r["ToggleButtonBackgroundPointerOver"] = _hover;
        r["ToggleButtonBackgroundPressed"] = _pressed;
        r["ToggleButtonBackgroundChecked"] = _checked;
        r["ToggleButtonBackgroundCheckedPointerOver"] = _hover;
        r["ToggleButtonBackgroundCheckedPressed"] = _pressed;
        UiHelpers.StyleButton(r, _text, UiHelpers.Transparent, _hover, _pressed);
    }

    // ---------- data ----------

    /// <summary>Called by the list whenever the note changes anywhere (origin = whoever saved it).</summary>
    public void Update(Note note, object? origin)
    {
        Note = note;
        Timestamp.Text = InTrash ? DaysLeft(note) : UiHelpers.FormatTimestamp(note.Modified);

        if (IsExpanded && !ReferenceEquals(origin, this) && note.Rtf != _lastSavedRtf && !_dirty)
        {
            // Edited in the desktop note window while open here too: show the new text, keep the caret roughly in place.
            int caret = InlineEditor.Document.Selection.StartPosition;
            LoadEditor();
            InlineEditor.Document.Selection.SetRange(caret, caret);
        }
        ApplyTheme();
    }

    private static string DaysLeft(Note note)
    {
        var left = (note.DeletedAt ?? DateTime.UtcNow) + NoteStore.TrashDays - DateTime.UtcNow;
        int days = Math.Max(1, (int)Math.Ceiling(left.TotalDays));
        return days == 1 ? "1 day left" : $"{days} days left";
    }

    /// <summary>Plain-text match used by the list's search box.</summary>
    public bool Matches(string query) =>
        string.IsNullOrWhiteSpace(query) || Note.PlainText.Contains(query.Trim(), StringComparison.CurrentCultureIgnoreCase);

    public void SetQuery(string query)
    {
        if (_query == query) return;
        _query = query;
        RefreshPreview();
    }

    public void ApplyTheme()
    {
        bool dark = ThemeService.IsDark;
        var c = Palette.Get(Note.Color, dark);
        RequestedTheme = dark ? ElementTheme.Dark : ElementTheme.Light;
        _bg.Color = c.Body;
        _strip.Color = c.Accent;
        _stamp.Color = dark ? c.Accent : Palette.WithAlpha(c.Text, 0xB0);
        _text.Color = c.Text;
        _placeholder.Color = c.Placeholder;
        _foldCut.Color = Palette.List(dark).Background;
        _foldFlap.Color = dark ? Palette.WithAlpha(c.Accent, 0x8C) : UiHelpers.Darken(c.Body, 0.2);
        _foldShadow.Color = Palette.WithAlpha(Palette.Hex("#000000"), (byte)(dark ? 0x50 : 0x22));
        _foldCrease.Color = Palette.WithAlpha(Palette.Hex("#FFFFFF"), (byte)(dark ? 0x40 : 0x99));
        _overlay.Color = Palette.WithAlpha(c.Overlay, 0x10);
        _hover.Color = Palette.WithAlpha(c.Overlay, 0x18);
        _pressed.Color = Palette.WithAlpha(c.Overlay, 0x28);
        _checked.Color = Palette.WithAlpha(c.Overlay, 0x22);
        _selection.Color = Palette.WithAlpha(c.Accent, 0x99);
        if (IsExpanded)
        {
            _loadingEditor = true;
            RichText.ApplyTextColor(InlineEditor, c.Text); // theme switched while editing
            _loadingEditor = false;
        }
        RefreshPreview();
    }

    private void RefreshPreview()
    {
        bool empty = Note.IsEmpty;
        SetFold(Note.IsOpen && !IsExpanded, animate: true);
        if (IsExpanded) return;

        EmptyText.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        Preview.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        if (empty) return;

        bool dark = ThemeService.IsDark;
        string key = $"{dark}|{_query}|{Note.Color}|{Note.Rtf}";
        if (key == _previewKey) return;
        _previewKey = key;

        var c = Palette.Get(Note.Color, dark);
        RichText.Load(Preview, Note.Rtf);
        Preview.IsReadOnly = false;
        UiHelpers.ForceTextColor(Preview.Document, c.Text);
        Preview.IsReadOnly = true;
        if (!string.IsNullOrWhiteSpace(_query))
            RichText.Highlight(Preview, _query,
                dark ? Palette.Hex("#8A7300") : Palette.Hex("#FFD84D"),
                dark ? Palette.Hex("#FFFFFF") : Palette.Hex("#000000"));
    }

    private bool? _foldShown;      // null until the card first shows (or hides) its folded corner
    private Storyboard? _foldStory;

    /// <summary>
    /// Shows the dog-eared corner while the note is open on the desktop. When that changes it folds in (or back out)
    /// from the corner; the first time, and when animate is false, it just appears or goes.
    /// </summary>
    private void SetFold(bool show, bool animate)
    {
        if (_foldShown == show) return;
        bool first = _foldShown == null;
        _foldShown = show;
        _foldStory?.Stop();
        if (first || !animate)
        {
            Fold.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            return;
        }
        Fold.Visibility = Visibility.Visible;
        var ease = new CubicEase { EasingMode = show ? EasingMode.EaseOut : EasingMode.EaseIn };
        var duration = TimeSpan.FromMilliseconds(show ? 220 : 160);
        var story = new Storyboard();
        foreach (var property in new[] { "ScaleX", "ScaleY" })
        {
            var a = new DoubleAnimation { From = show ? 0 : 1, To = show ? 1 : 0, Duration = duration, EasingFunction = ease };
            Storyboard.SetTarget(a, FoldScale);
            Storyboard.SetTargetProperty(a, property);
            story.Children.Add(a);
        }
        if (!show) story.Completed += (_, _) => { if (_foldShown == false) Fold.Visibility = Visibility.Collapsed; };
        _foldStory = story;
        story.Begin();
    }

    // ---------- expand / collapse (typing in the list) ----------

    public void Expand()
    {
        if (IsExpanded) { InlineEditor.Focus(FocusState.Programmatic); return; }
        Expanding?.Invoke(this);
        IsExpanded = true;
        Preview.Visibility = Visibility.Collapsed;
        EmptyText.Visibility = Visibility.Collapsed;
        SetFold(false, animate: false);
        Timestamp.Visibility = Visibility.Collapsed;
        InlineEditor.Visibility = Visibility.Visible;
        InlineToolbar.Visibility = Visibility.Visible;
        CardButtons.Visibility = Visibility.Visible;
        PopOutButton.Visibility = Visibility.Visible;
        HoverOverlay.Opacity = 0;
        CardRoot.Opacity = 1;

        LoadEditor();
        // The editor applies its font once it's on screen (raising TextChanged); that isn't an edit. Take its RTF
        // as the baseline after that has happened.
        _settling = true;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            // Not if something was already inserted (a quick screenshot can land first): it would become the
            // "unchanged" baseline and never be saved, so the note looked empty and was thrown away.
            if (IsExpanded && !_dirty) _loadedRtf = RichText.Read(InlineEditor).Rtf;
            _settling = false;
        });
        InlineEditor.Document.GetText(TextGetOptions.None, out var all);
        InlineEditor.Document.Selection.SetRange(all.Length, all.Length);
        InlineEditor.Focus(FocusState.Programmatic);
        StartBringIntoView();
    }

    /// <param name="deleteIfEmpty">False when the note is about to open on the desktop (popping out an empty note keeps it).</param>
    public void Collapse(bool deleteIfEmpty = true)
    {
        if (!IsExpanded) return;
        FlushInline();
        // Like closing an empty desktop note: an empty note that isn't on the desktop is thrown away. Left as it
        // looks, so it fades out whole (the list animates the removal) instead of first snapping shut.
        if (deleteIfEmpty && Note.IsEmpty && !WindowManager.IsOpen(Note.Id))
        {
            IsExpanded = false;
            NoteStore.Instance.Delete(Note.Id);
            Collapsed?.Invoke(this);
            return;
        }
        ShowCloseShot();
        IsExpanded = false;
        InlineEditor.Visibility = Visibility.Collapsed;
        InlineToolbar.Visibility = Visibility.Collapsed;
        PopOutButton.Visibility = Visibility.Collapsed;
        CardButtons.Visibility = _hovering ? Visibility.Visible : Visibility.Collapsed;
        Timestamp.Visibility = _hovering ? Visibility.Collapsed : Visibility.Visible;
        _previewKey = null;
        RefreshPreview();
        Collapsed?.Invoke(this);
    }

    private void LoadEditor()
    {
        _loadingEditor = true;
        RichText.Load(InlineEditor, Note.Rtf, Palette.Get(Note.Color, ThemeService.IsDark).Text);
        _lastSavedRtf = Note.Rtf;
        _loadedRtf = RichText.Read(InlineEditor).Rtf;
        _loadingEditor = false;
        SyncToolbar();
    }

    private void InlineEditor_TextChanged(object sender, RoutedEventArgs e)
    {
        RichText.SyncPlaceholder(InlineEditor);
        if (_loadingEditor || _settling || !IsExpanded) return;
        ScheduleSave();
    }

    private void ScheduleSave()
    {
        _dirty = true;
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void FlushInline()
    {
        _saveTimer.Stop();
        if (_dirty) SaveInline();
    }

    private void SaveInline()
    {
        if (!_dirty) return;
        var (rtf, plain) = RichText.Read(InlineEditor);
        _dirty = false;
        // Unchanged since loading (the editor rewrites stored RTF in its own form, so compare with its own copy).
        if (rtf == _lastSavedRtf || rtf == _loadedRtf) return;
        _lastSavedRtf = _loadedRtf = rtf;
        NoteStore.Instance.Mutate(Note.Id, n => { n.Rtf = rtf; n.PlainText = plain; }, this);
    }

    private void InlineEditor_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape) { e.Handled = true; CloseAsync(); }
    }

    private void DoneButton_Click(object sender, RoutedEventArgs e) => CloseAsync();

    /// <summary>Collapses after taking a picture of the open card for the slide shut (a frame or so later).</summary>
    public async void CloseAsync()
    {
        await CaptureCloseShotAsync();
        Collapse();
    }

    // ---------- picture for the slide shut ----------

    private Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap? _closeShot;
    private System.Numerics.Vector2 _closeShotSize;
    private DateTime _closeShotTime;

    /// <summary>
    /// Takes a picture of the open card, used if it collapses shortly after (the list calls this as another card
    /// is pressed, so it's ready by the time that card opens and this one closes).
    /// </summary>
    public async Task CaptureCloseShotAsync()
    {
        if (!IsExpanded) return;
        var shot = new Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap();
        var size = CardRoot.ActualSize;
        try { await shot.RenderAsync(CardRoot); }
        catch (Exception ex) { Log.Error("Close picture", ex); return; }
        _closeShot = shot;
        _closeShotSize = size;
        _closeShotTime = DateTime.UtcNow;
    }

    private void ShowCloseShot()
    {
        var shot = _closeShot;
        _closeShot = null;
        // Only a fresh picture of the card as it is now (not one from before more was typed).
        if (shot == null || DateTime.UtcNow - _closeShotTime > TimeSpan.FromSeconds(2)
            || Math.Abs(_closeShotSize.X - CardRoot.ActualSize.X) > 0.5 || Math.Abs(_closeShotSize.Y - CardRoot.ActualSize.Y) > 0.5)
            return;
        CloseShot.Source = shot;
        CloseShot.Width = _closeShotSize.X;
        CloseShot.Height = _closeShotSize.Y;
        CloseFill.Height = 0;
        _closeShotFading = false;
        var picture = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(CloseShot);
        picture.StopAnimation("Opacity");
        picture.Opacity = 1;
        CloseShotHost.Visibility = Visibility.Visible;
        Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(CloseShotHost).Opacity = 1;
        // Normally removed when the slide ends; this covers a close that doesn't slide (e.g. mid window resize).
        var fallback = DispatcherQueue.CreateTimer();
        fallback.Interval = TimeSpan.FromMilliseconds(800);
        fallback.IsRepeating = false;
        int shown = ++_closeShotShown;
        fallback.Tick += (_, _) => { if (_closeShotShown == shown) HideCloseShot(); };
        fallback.Start();
    }

    private bool _closeShotFading;
    private int _closeShotShown; // counts pictures shown, so a fallback only removes its own

    /// <summary>
    /// As the card shrinks behind the picture: the space it gave up is filled with its colour (under the picture),
    /// and the picture fades into the real, short card while the edge is still sliding (40-70% of the way), so
    /// nothing visibly switches once it has closed.
    /// </summary>
    private void CardRoot_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (CloseShotHost.Visibility != Visibility.Visible || e.NewSize.Height >= e.PreviousSize.Height) return;
        Canvas.SetTop(CloseFill, e.NewSize.Height);
        CloseFill.Width = e.NewSize.Width;
        CloseFill.Height = Math.Max(0, _closeShotSize.Y - e.NewSize.Height + 4); // + the slide's small bounce
        if (_closeShotFading) return; // the height settling over a second pass: the fade is already under way
        _closeShotFading = true;
        var picture = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(CloseShot);
        var fade = picture.Compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(0, 1);
        fade.InsertKeyFrame(0.4f, 1);
        fade.InsertKeyFrame(0.7f, 0);
        fade.Duration = TimeSpan.FromMilliseconds(UiHelpers.FallMs(e.PreviousSize.Height - e.NewSize.Height));
        picture.StartAnimation("Opacity", fade);
    }

    /// <summary>
    /// Removes the picture once the card has slid shut. Hidden in the compositor at once, together with the list
    /// removing the card's clip; the XAML change only lands a frame later, when the picture would show past the card.
    /// </summary>
    public void HideCloseShot()
    {
        if (CloseShotHost.Visibility != Visibility.Visible) return;
        Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(CloseShotHost).Opacity = 0;
        CloseShotHost.Visibility = Visibility.Collapsed;
        CloseShot.Source = null;
    }

    // The formatting buttons get the toolbar's width minus the ✓ button and its margin.
    private void InlineToolbar_SizeChanged(object sender, SizeChangedEventArgs e) =>
        UiHelpers.FitToolbar(FormatButtons, e.NewSize.Width - DoneButton.Width - DoneButton.Margin.Left, maxSpacing: 4);

    private void PopOutButton_Click(object sender, RoutedEventArgs e) => OpenOnDesktop();

    /// <summary>
    /// Opens this note as a desktop note with focus. Queued so it runs after the list has finished handling the
    /// click; otherwise the list takes the focus back and the note opens in its unfocused state.
    /// </summary>
    private void OpenOnDesktop()
    {
        string id = Note.Id;
        Collapse(deleteIfEmpty: false);
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => WindowManager.OpenNote(id));
    }

    // ---------- inline formatting ----------

    private void Bold_Click(object sender, RoutedEventArgs e) => Format(RichText.ToggleBold);
    private void Italic_Click(object sender, RoutedEventArgs e) => Format(RichText.ToggleItalic);
    private void Underline_Click(object sender, RoutedEventArgs e) => Format(RichText.ToggleUnderline);
    private void Strike_Click(object sender, RoutedEventArgs e) => Format(RichText.ToggleStrikethrough);
    private void Bullets_Click(object sender, RoutedEventArgs e) => Format(RichText.CycleList);

    private void Format(Action<RichEditBox> apply)
    {
        apply(InlineEditor);
        SyncToolbar();
        ScheduleSave();
        InlineEditor.Focus(FocusState.Programmatic);
    }

    private void InlineEditor_SelectionChanged(object sender, RoutedEventArgs e) => SyncToolbar();

    private void SyncToolbar() =>
        RichText.SyncToggles(InlineEditor, BoldButton, ItalicButton, UnderlineButton, StrikeButton, BulletButton);

    /// <summary>Widest an image may be inside the inline editor (falls back to the card's width before layout).</summary>
    private double InlineImageWidth =>
        (InlineEditor.ActualWidth > 0 ? InlineEditor.ActualWidth : Math.Max(ActualWidth, 280)) - 24;

    private void InlineEditor_Paste(object sender, TextControlPasteEventArgs e) =>
        RichText.HandlePaste(InlineEditor, e, () => InlineImageWidth, ScheduleSave);

    private async void Image_Click(object sender, RoutedEventArgs e)
    {
        var picker = new Windows.Storage.Pickers.FileOpenPicker
        {
            SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.PicturesLibrary,
        };
        foreach (var ext in new[] { ".png", ".jpg", ".jpeg", ".gif", ".bmp" }) picker.FileTypeFilter.Add(ext);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WindowManager.ListWindowHandle);
        var file = await picker.PickSingleFileAsync();
        if (file == null || !IsExpanded) return;
        using var stream = await file.OpenReadAsync();
        await RichText.InsertImageAsync(InlineEditor, stream, InlineImageWidth);
        ScheduleSave();
        InlineEditor.Focus(FocusState.Programmatic);
    }

    private async void Screenshot_Click(object sender, RoutedEventArgs e)
    {
        using var shot = await ScreenClip.CaptureAsync();
        if (shot == null || !IsExpanded) return;
        await RichText.InsertImageAsync(InlineEditor, shot, InlineImageWidth);
        ScheduleSave();
        InlineEditor.Focus(FocusState.Programmatic);
    }

    // ---------- hover / press ----------

    private void Card_PointerEntered(object sender, PointerRoutedEventArgs e)
    {
        _hovering = true;
        if (IsExpanded) return;
        HoverOverlay.Opacity = 1;
        Timestamp.Visibility = Visibility.Collapsed;
        CardButtons.Visibility = Visibility.Visible;
    }

    private void Card_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        _hovering = false;
        if (IsExpanded) return;
        HoverOverlay.Opacity = 0;
        Timestamp.Visibility = Visibility.Visible;
        CardButtons.Visibility = Visibility.Collapsed;
        if (_pressPoint == null) SetPressed(false); // a drag keeps going outside the card (the pointer is captured)
    }

    private void Card_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (IsExpanded || !e.GetCurrentPoint(CardRoot).Properties.IsLeftButtonPressed) return;
        SetPressed(true);
        if (!InTrash) Pressing?.Invoke(this);
        if (!InTrash && CanReorder?.Invoke() == true)
        {
            _pressPoint = e.GetCurrentPoint(null).Position;
            CardRoot.CapturePointer(e.Pointer); // keep receiving moves when the pointer leaves the card
        }
    }

    private void Card_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_pressedDown || IsExpanded || _pressPoint is not { } start) return;
        var p = e.GetCurrentPoint(null).Position;
        if (!_dragging)
        {
            if (Math.Abs(p.X - start.X) < 6 && Math.Abs(p.Y - start.Y) < 6) return; // still a click
            _dragging = true;
            CardRoot.Opacity = 0.75;
        }
        DragMoved?.Invoke(this, e);
    }

    private void Card_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_pressedDown || IsExpanded) return;
        bool dragged = _dragging;
        EndDrag();
        CardRoot.ReleasePointerCaptures();
        if (dragged) return; // a drag, not a click
        bool ctrl = e.KeyModifiers.HasFlag(VirtualKeyModifiers.Control), shift = e.KeyModifiers.HasFlag(VirtualKeyModifiers.Shift);
        if (Clicking?.Invoke(this, ctrl, shift) == true || InTrash) return;
        if (NoteStore.Instance.EditInList) Expand();
        else OpenOnDesktop();
    }

    private void Card_PointerCaptureLost(object sender, PointerRoutedEventArgs e) => EndDrag();

    private void EndDrag()
    {
        bool dragged = _dragging;
        _dragging = false;
        _pressPoint = null;
        SetPressed(false);
        if (dragged) DragEnded?.Invoke(this);
    }

    // ---------- drag to reorder (custom sort) ----------

    /// <summary>Asked when the card is pressed: may it be dragged to a new place in the list?</summary>
    public Func<bool>? CanReorder { get; set; }

    /// <summary>Raised as a dragged card moves (the list reorders around the pointer).</summary>
    public event Action<NoteCard, PointerRoutedEventArgs>? DragMoved;

    /// <summary>Raised when a drag finishes (the list saves the new order).</summary>
    public event Action<NoteCard>? DragEnded;

    public bool IsDragging => _dragging;

    private Windows.Foundation.Point? _pressPoint;
    private bool _dragging;

    private void SetPressed(bool pressed)
    {
        _pressedDown = pressed;
        CardRoot.Opacity = pressed ? 0.6 : 1;
    }

    // ---------- … menu (also on right-click) ----------

    private void MoreButton_Click(object sender, RoutedEventArgs e) => ShowMenu(null);

    private void Card_RightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        // In the open editor, right-click is the editor's own cut/copy/paste menu.
        for (var d = e.OriginalSource as DependencyObject; d != null; d = VisualTreeHelper.GetParent(d))
            if (d == InlineEditor) return;
        e.Handled = true;
        ShowMenu(e.GetPosition(CardRoot));
    }

    /// <summary>The card's menu: under the … button, or where the card was right-clicked.</summary>
    private void ShowMenu(Windows.Foundation.Point? at)
    {
        var menu = SelectionMenu?.Invoke(this) ?? (InTrash ? TrashMenu() : NoteMenu());
        UiHelpers.SlideOutOnClose(menu);
        if (at is { } p)
            menu.ShowAt(CardRoot, new Microsoft.UI.Xaml.Controls.Primitives.FlyoutShowOptions
            {
                Position = p,
                Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedLeft,
            });
        else
            menu.ShowAt(MoreButton);
    }

    private MenuFlyoutItem SelectItem()
    {
        var select = new MenuFlyoutItem { Text = "Select", Icon = new FontIcon { Glyph = "" } };
        select.Click += (_, _) => SelectRequested?.Invoke(this);
        return select;
    }

    private MenuFlyout TrashMenu()
    {
        var menu = new MenuFlyout { Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedRight };
        var restore = new MenuFlyoutItem { Text = "Restore", Icon = new FontIcon { Glyph = "" } };
        restore.Click += (_, _) => NoteStore.Instance.Restore(Note.Id);
        menu.Items.Add(restore);
        menu.Items.Add(SelectItem());
        var delete = new MenuFlyoutItem { Text = "Delete forever", Icon = new FontIcon { Glyph = "" } };
        delete.Click += async (_, _) => await WindowManager.DeleteForeverAsync(new[] { Note.Id }, XamlRoot);
        menu.Items.Add(delete);
        return menu;
    }

    private MenuFlyout NoteMenu()
    {
        var menu = new MenuFlyout { Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedRight };

        var colors = new MenuFlyoutSubItem { Text = "Color", Icon = new FontIcon { Glyph = "" } };
        foreach (var name in Palette.Names)
        {
            var swatch = Palette.Get(name, ThemeService.IsDark).Accent;
            var item = new RadioMenuFlyoutItem
            {
                Text = name,
                GroupName = "NoteColor",
                IsChecked = name == Note.Color,
                Icon = new FontIcon { Glyph = "■", FontFamily = new FontFamily("Segoe UI"), Foreground = new SolidColorBrush(swatch) },
            };
            item.Click += (_, _) =>
            {
                NoteStore.Instance.SetSetting("lastColor", name);
                NoteStore.Instance.Mutate(Note.Id, n => n.Color = name, this, touchModified: false);
            };
            colors.Items.Add(item);
        }
        menu.Items.Add(colors);

        bool open = WindowManager.IsOpen(Note.Id);
        var openClose = new MenuFlyoutItem
        {
            Text = open ? "Close note" : "Open note",
            Icon = new FontIcon { Glyph = open ? "" : "" },
        };
        openClose.Click += (_, _) =>
        {
            if (WindowManager.IsOpen(Note.Id)) WindowManager.CloseNote(Note.Id);
            else OpenOnDesktop();
        };
        menu.Items.Add(openClose);
        menu.Items.Add(SelectItem());

        var export = new MenuFlyoutItem { Text = "Export", Icon = new FontIcon { Glyph = "" } };
        export.Click += async (_, _) =>
        {
            FlushInline(); // include what was just typed in the list
            if (NoteStore.Instance.Get(Note.Id) is { } latest)
                await Export.PickFolderAndExportAsync(new[] { latest }, WindowManager.ListWindowHandle);
        };
        menu.Items.Add(export);

        var delete = new MenuFlyoutItem { Text = "Move to trash", Icon = new FontIcon { Glyph = "" } };
        delete.Click += async (_, _) =>
        {
            _saveTimer.Stop();
            _dirty = false;
            await WindowManager.DeleteNoteAsync(Note.Id, XamlRoot);
        };
        menu.Items.Add(delete);
        return menu;
    }
}
