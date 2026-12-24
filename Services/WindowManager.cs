using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Dogear.Interop;
using Dogear.Models;
using Dogear.Views;

namespace Dogear.Services;

/// <summary>Tracks open note windows and the notes list; opens, creates, closes and deletes notes.</summary>
public static class WindowManager
{
    private static readonly Dictionary<string, NoteWindow> Open = new();
    private static NotesListWindow? _list;

    public static bool IsOpen(string noteId) => Open.ContainsKey(noteId);

    /// <summary>The notes list window's handle (file pickers opened from the list need an owner window).</summary>
    public static IntPtr ListWindowHandle =>
        _list == null ? IntPtr.Zero : WinRT.Interop.WindowNative.GetWindowHandle(_list);

    /// <summary>True when an open note's top-left corner is within <paramref name="tolerance"/> px of (x, y).</summary>
    public static bool IsPositionTaken(int x, int y, int tolerance) =>
        Open.Values.Any(w => Math.Abs(w.AppWindow.Position.X - x) <= tolerance && Math.Abs(w.AppWindow.Position.Y - y) <= tolerance);

    private static TrayIcon? _tray;

    /// <summary>
    /// True while the app is quitting (from the tray, or Windows ending it): windows close without marking their notes
    /// or the list closed.
    /// </summary>
    public static bool IsQuitting { get; private set; }

    /// <param name="atSignIn">Started by Windows at sign-in (the "Start when I sign in" setting).</param>
    public static void RestoreAtStartup(bool atSignIn)
    {
        var toOpen = NoteStore.Instance.GetAll().Where(n => n.IsOpen).ToList();
        // Reopen every note that was open; with none open, show the notes list (except at sign-in with the tray icon
        // on: then Dogear starts quietly in the tray). The list also comes back if it was open (e.g. docked) when the
        // app last ended.
        foreach (var n in toOpen) OpenNote(n);
        bool quiet = atSignIn && NoteStore.Instance.ShowInTray;
        if ((toOpen.Count == 0 && !quiet) || NoteStore.Instance.GetSetting("listOpen") == "true") ShowList();
    }

    /// <summary>Creates the tray icon and the Ctrl+Alt+N shortcut, and applies the tray setting.</summary>
    public static void InitTray()
    {
        _tray = new TrayIcon(App.IconPath, NewNoteAtPointer, ShowList, Quit, ending => IsQuitting = ending,
            () => Updater.Latest is { } r ? (Updater.IsInstalled ? $"Update to Dogear {r.Name}" : $"Download Dogear {r.Name}") : null,
            () => _ = Updater.InstallAsync());
        ApplyTraySetting();
        Updater.Changed += NotifyUpdate;
    }

    /// <summary>A newer version was found: say so from the tray icon, once per version.</summary>
    private static void NotifyUpdate()
    {
        if (Updater.Latest is not { } r || NoteStore.Instance.GetSetting("updateNotified") == r.Name || !NoteStore.Instance.ShowInTray) return;
        NoteStore.Instance.SetSetting("updateNotified", r.Name);
        _tray?.ShowNotification($"Dogear {r.Name} is available", "Open the notes list or right-click this icon to update.");
    }

    /// <summary>
    /// Shows or hides the tray icon. While it's shown the app keeps running after its last window closes (so the
    /// shortcut and the icon keep working); without it, closing the last window ends the app as before.
    /// </summary>
    public static void ApplyTraySetting()
    {
        bool on = NoteStore.Instance.ShowInTray;
        _tray?.SetVisible(on);
        Application.Current.DispatcherShutdownMode = on ? DispatcherShutdownMode.OnExplicitShutdown : DispatcherShutdownMode.OnLastWindowClose;
        if (!on && Open.Count == 0 && _list == null) Quit(); // nothing left on screen to keep the app alive
    }

    /// <summary>Saves everything and ends the app. Open notes stay marked open, so they come back next time.</summary>
    public static void Quit()
    {
        IsQuitting = true;
        bool listWasOpen = _list != null;
        foreach (var w in Open.Values.ToList()) w.Close();
        _list?.Close();
        if (listWasOpen) NoteStore.Instance.SetSetting("listOpen", "true");
        _tray?.Dispose();
        Application.Current.Exit();
    }

    /// <summary>A second launch of the app was redirected here.</summary>
    public static void OnRelaunched()
    {
        if (Open.Count == 0) { ShowList(); return; }
        foreach (var w in Open.Values.ToList()) w.Activate();
    }

    public static void ShowList()
    {
        bool created = false;
        if (_list == null)
        {
            _list = new NotesListWindow();
            _list.Closed += (_, _) =>
            {
                _list = null;
                if (!IsQuitting) NoteStore.Instance.SetSetting("listOpen", "false"); // quitting: it comes back next time
            };
            created = true;
        }
        _list.RestoreIfMinimized();
        _list.Activate();
        if (created)
        {
            NoteStore.Instance.SetSetting("listOpen", "true");
            _list.RestoreDock();
        }
    }

    public static NoteWindow OpenNote(Note note, AppWindow? anchor = null, Windows.Graphics.PointInt32? at = null)
    {
        if (Open.TryGetValue(note.Id, out var existing))
        {
            existing.Activate();
            return existing;
        }

        var w = new NoteWindow(note, anchor, at);
        Open[note.Id] = w;
        w.Closed += (_, _) => Open.Remove(note.Id);

        if (!note.IsOpen)
        {
            note.IsOpen = true;
            NoteStore.Instance.Save(note, w, touchModified: false);
        }
        w.Activate();
        w.EnsurePlacement();
        return w;
    }

    public static void OpenNote(string noteId)
    {
        if (Open.TryGetValue(noteId, out var w)) { w.Activate(); return; }
        var note = NoteStore.Instance.Get(noteId);
        if (note != null) OpenNote(note);
    }

    public static void CloseNote(string noteId)
    {
        if (Open.TryGetValue(noteId, out var w)) w.Close();
    }

    public static NoteWindow NewNote(AppWindow? anchor)
    {
        var color = NoteStore.Instance.GetSetting("lastColor") ?? Palette.Default;
        var note = NoteStore.Instance.Create(color);
        return OpenNote(note, anchor);
    }

    /// <summary>
    /// Ctrl+Alt+N and the tray's "New note": a new note at the mouse pointer (kept on screen), in front and ready to
    /// type into, whichever app was active.
    /// </summary>
    public static void NewNoteAtPointer()
    {
        var color = NoteStore.Instance.GetSetting("lastColor") ?? Palette.Default;
        var w = OpenNote(NoteStore.Instance.Create(color), at: Win32.CursorPosition());
        // Activate alone can't take the keyboard from another app.
        Win32.TakeForeground(WinRT.Interop.WindowNative.GetWindowHandle(w));
        w.FocusEditorWhenSettled();
    }

    /// <summary>Moves a note to the trash, asking first if "Confirm before deleting" is on. Returns true if moved.</summary>
    public static Task<bool> DeleteNoteAsync(string noteId, XamlRoot dialogRoot) => DeleteNotesAsync(new[] { noteId }, dialogRoot);

    /// <summary>Moves notes to the trash, asking first if "Confirm before deleting" is on. Returns true if moved.</summary>
    public static async Task<bool> DeleteNotesAsync(IReadOnlyList<string> noteIds, XamlRoot dialogRoot)
    {
        if (noteIds.Count == 0) return false;
        if (NoteStore.Instance.ConfirmBeforeDelete)
        {
            string what = noteIds.Count == 1 ? "this note" : $"{noteIds.Count} notes";
            if (!await ConfirmAsync(dialogRoot, $"Delete {what}?",
                    $"You can restore {(noteIds.Count == 1 ? "it" : "them")} from the trash for {NoteStore.TrashDays.Days} days.", "Delete"))
                return false;
        }
        foreach (var id in noteIds)
        {
            CloseDeleted(id);
            NoteStore.Instance.Trash(id);
        }
        return true;
    }

    /// <summary>Deletes notes in the trash for good, after asking. Returns true if deleted.</summary>
    public static async Task<bool> DeleteForeverAsync(IReadOnlyList<string> noteIds, XamlRoot dialogRoot)
    {
        if (noteIds.Count == 0) return false;
        string what = noteIds.Count == 1 ? "this note" : $"{noteIds.Count} notes";
        if (!await ConfirmAsync(dialogRoot, $"Delete {what} forever?", "This can't be undone.", "Delete forever")) return false;
        foreach (var id in noteIds) NoteStore.Instance.Delete(id);
        return true;
    }

    /// <summary>Closes a note's desktop window without saving it (the note is being deleted).</summary>
    public static void CloseDeleted(string noteId)
    {
        if (Open.TryGetValue(noteId, out var w)) w.CloseAsDeleted();
    }

    private static async Task<bool> ConfirmAsync(XamlRoot root, string title, string content, string yes)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = title,
            Content = content,
            PrimaryButtonText = yes,
            CloseButtonText = "Keep",
            DefaultButton = ContentDialogButton.Close,
            RequestedTheme = ThemeService.IsDark ? ElementTheme.Dark : ElementTheme.Light,
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }
}
