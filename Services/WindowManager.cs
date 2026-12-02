using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using StickyNotes.Models;
using StickyNotes.Views;

namespace StickyNotes.Services;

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

    public static void RestoreAtStartup()
    {
        var toOpen = NoteStore.Instance.GetAll().Where(n => n.IsOpen).ToList();
        // Reopen every note that was open; with none open, show the notes list.
        // The list also comes back if it was open (e.g. docked) when the app last ended.
        foreach (var n in toOpen) OpenNote(n);
        if (toOpen.Count == 0 || NoteStore.Instance.GetSetting("listOpen") == "true") ShowList();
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
                NoteStore.Instance.SetSetting("listOpen", "false");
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

    public static NoteWindow OpenNote(Note note, AppWindow? anchor = null)
    {
        if (Open.TryGetValue(note.Id, out var existing))
        {
            existing.Activate();
            return existing;
        }

        var w = new NoteWindow(note, anchor);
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
        var color = NoteStore.Instance.GetSetting("lastColor") ?? "Yellow";
        var note = NoteStore.Instance.Create(color);
        return OpenNote(note, anchor);
    }

    /// <summary>Deletes a note, asking first if "Confirm before deleting" is on. Returns true if deleted.</summary>
    public static async Task<bool> DeleteNoteAsync(string noteId, XamlRoot dialogRoot)
    {
        if (NoteStore.Instance.ConfirmBeforeDelete)
        {
            var dialog = new ContentDialog
            {
                XamlRoot = dialogRoot,
                Title = "Delete this note?",
                Content = "This can't be undone.",
                PrimaryButtonText = "Delete",
                CloseButtonText = "Keep",
                DefaultButton = ContentDialogButton.Close,
                RequestedTheme = ThemeService.IsDark ? ElementTheme.Dark : ElementTheme.Light,
            };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return false;
        }

        if (Open.TryGetValue(noteId, out var w)) w.CloseAsDeleted();
        NoteStore.Instance.Delete(noteId);
        return true;
    }
}
