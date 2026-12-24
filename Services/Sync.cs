using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.UI.Dispatching;
using Dogear.Models;

namespace Dogear.Services;

/// <summary>
/// Keeps notes the same across PCs through a OneDrive folder: each note is a small JSON file there (text, colour,
/// dates, trash state; not where it sits on this PC's desktop). Whenever a note changes here its file is rewritten;
/// whenever a file changes (OneDrive brought an edit from another PC) the note here is updated. The copy changed
/// last wins. A note deleted for good leaves a small "purged" file behind for a while, so other PCs delete it too (it
/// waits in their trash first, so a wrong or tampered file can't destroy notes).
/// </summary>
public static partial class Sync
{
    private static readonly TimeSpan PurgedKept = TimeSpan.FromDays(30);
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    private static DispatcherQueue? _ui;
    private static FileSystemWatcher? _watcher;
    private static DispatcherQueueTimer? _flushTimer, _scanTimer, _pollTimer;
    private static readonly HashSet<string> Dirty = new();
    private static readonly Dictionary<string, DateTime> FileStamps = new();          // UI thread: stamp in each note's file
    private static readonly ConcurrentDictionary<string, DateTime> SeenWrites = new(); // file path -> last write read
    private static bool _applying, _scanning, _rescan;
    private static string? _folder; // the folder being synced (null: off)

    /// <summary>Raised when <see cref="Status"/> changes.</summary>
    public static event Action? StatusChanged;

    /// <summary>Last result, for the settings page ("Last synced 2:14 PM", or what went wrong).</summary>
    public static string Status { get; private set; } = "";

    public static bool Enabled => NoteStore.Instance.GetSetting("syncEnabled") == "true";

    /// <summary>
    /// The chosen folder, else Dogear in the user's OneDrive (null when OneDrive isn't set up). A StickyNotes folder
    /// there, from before the app was renamed, keeps being used if it exists and Dogear doesn't.
    /// </summary>
    public static string? Folder => NoteStore.Instance.GetSetting("syncFolder") is { Length: > 0 } f ? f : DefaultFolder;

    private static string? DefaultFolder =>
        new[] { "OneDrive", "OneDriveCommercial", "OneDriveConsumer" }
            .Select(Environment.GetEnvironmentVariable)
            .FirstOrDefault(p => !string.IsNullOrEmpty(p) && Directory.Exists(p)) is { } root
            ? (Directory.Exists(Path.Combine(root, "Dogear")) || !Directory.Exists(Path.Combine(root, "StickyNotes"))
                ? Path.Combine(root, "Dogear")
                : Path.Combine(root, "StickyNotes"))
            : null;

    public static void Init(DispatcherQueue ui)
    {
        _ui = ui;
        _flushTimer = Timer(1500, Flush);
        _scanTimer = Timer(800, () => _ = ScanAsync());
        _pollTimer = Timer(60_000, () => _ = ScanAsync(), repeating: true); // in case the folder watcher misses something

        var store = NoteStore.Instance;
        store.NoteChanged += (note, _) => MarkDirty(note.Id);
        store.NoteDeleted += MarkDirty; // moved to the trash (or deleted for good: then the file becomes "purged")
        if (Enabled) Start();
    }

    private static DispatcherQueueTimer Timer(int ms, Action tick, bool repeating = false)
    {
        var t = _ui!.CreateTimer();
        t.Interval = TimeSpan.FromMilliseconds(ms);
        t.IsRepeating = repeating;
        t.Tick += (_, _) => tick();
        return t;
    }

    /// <summary>Turns syncing on or off. Returns false if there is no folder to sync with.</summary>
    public static bool SetEnabled(bool on)
    {
        if (on && Folder == null) return false;
        NoteStore.Instance.SetSetting("syncEnabled", on ? "true" : "false");
        Stop();
        if (on) Start();
        else SetStatus("");
        return true;
    }

    public static void SetFolder(string folder)
    {
        NoteStore.Instance.SetSetting("syncFolder", folder);
        if (!Enabled) return;
        Stop();
        Start();
    }

    private static void Start()
    {
        _folder = Folder;
        if (_folder == null) { SetStatus("OneDrive isn't set up on this PC. Choose a folder to sync with."); return; }
        try
        {
            Directory.CreateDirectory(_folder);
            _watcher = new FileSystemWatcher(_folder, "*.json") { NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size };
            FileSystemEventHandler changed = (_, _) => _ui?.TryEnqueue(() => { _scanTimer!.Stop(); _scanTimer.Start(); });
            _watcher.Changed += changed;
            _watcher.Created += changed;
            _watcher.Renamed += (s, e) => changed(s, e);
            _watcher.EnableRaisingEvents = true;
        }
        catch (Exception ex)
        {
            Log.Error("Sync: watching the folder", ex);
            SetStatus($"Can't use the folder: {ex.Message}");
        }
        _pollTimer!.Start();
        _ = ScanAsync(exportMissing: true);
    }

    private static void Stop()
    {
        _watcher?.Dispose();
        _watcher = null;
        _pollTimer?.Stop();
        _scanTimer?.Stop();
        _flushTimer?.Stop();
        _folder = null;
        Dirty.Clear();
        FileStamps.Clear();
        SeenWrites.Clear();
    }

    private static void SetStatus(string status)
    {
        Status = status;
        StatusChanged?.Invoke();
    }

    private static string PathFor(string folder, string id) => Path.Combine(folder, id + ".json");

    [GeneratedRegex("^[0-9a-f]{32}\\.json$")]
    private static partial Regex NoteFileName(); // skips OneDrive's conflict copies ("<id>-PCNAME.json") and anything else

    // ---------- this PC -> folder ----------

    private static void MarkDirty(string id)
    {
        if (_applying || _folder == null) return;
        Dirty.Add(id);
        _flushTimer!.Stop();
        _flushTimer.Start();
    }

    /// <summary>Writes the file of every note changed here since the last flush (when this copy is the newer one).</summary>
    private static void Flush()
    {
        if (_folder is not { } folder) return;
        var writes = new List<SyncFile>();
        foreach (var id in Dirty)
        {
            var note = NoteStore.Instance.Get(id);
            bool hasFile = FileStamps.TryGetValue(id, out var fileStamp);
            if (note == null)
            {
                // Deleted for good here: leave a "purged" file so other PCs delete it too.
                if (hasFile || File.Exists(PathFor(folder, id))) writes.Add(new SyncFile { Id = id, Purged = true, Stamp = DateTime.UtcNow });
            }
            else if (note.IsEmpty && !hasFile)
            {
                // A new note nothing has been typed in yet (it may well be thrown away): not shared until it has text.
            }
            else if (!hasFile || note.Stamp > fileStamp)
            {
                writes.Add(SyncFile.From(note));
            }
        }
        Dirty.Clear();
        if (writes.Count == 0) return;
        foreach (var w in writes) FileStamps[w.Id] = w.Stamp;

        _ = Task.Run(() =>
        {
            string? error = null;
            var failed = new List<string>();
            foreach (var w in writes)
            {
                try
                {
                    string path = PathFor(folder, w.Id), tmp = path + ".tmp";
                    File.WriteAllText(tmp, JsonSerializer.Serialize(w, Json));
                    File.Move(tmp, path, overwrite: true);
                    SeenWrites[path] = File.GetLastWriteTimeUtc(path); // our own write: no need to read it back
                }
                catch (Exception ex)
                {
                    Log.Error("Sync: writing a note", ex);
                    error = ex.Message;
                    failed.Add(w.Id);
                }
            }
            _ui?.TryEnqueue(() =>
            {
                foreach (var id in failed) FileStamps.Remove(id); // written again on its next change
                SetStatus(error == null ? Synced() : $"Couldn't save to the folder: {error}");
            });
        });
    }

    private static string Synced() => $"Last synced {DateTime.Now:t}";

    // ---------- folder -> this PC ----------

    /// <summary>
    /// Reads every note file that changed since it was last read (off the UI thread), then takes the newer copies.
    /// With <paramref name="exportMissing"/> (turning sync on), notes with no file yet are written out after.
    /// </summary>
    private static async Task ScanAsync(bool exportMissing = false)
    {
        if (_folder is not { } folder) return;
        if (_scanning) { _rescan = true; return; }
        _scanning = true;
        try
        {
            var (files, error) = await Task.Run(() => ReadChanged(folder));
            if (folder != _folder) return; // turned off or moved meanwhile
            NoteStore.Instance.RepairFutureStamps(); // before comparing them with the files' stamps
            foreach (var f in files) Apply(f);
            if (exportMissing)
                foreach (var n in NoteStore.Instance.GetEverything().Where(n => !FileStamps.ContainsKey(n.Id))) MarkDirty(n.Id);
            SetStatus(error ?? Synced());
        }
        finally
        {
            _scanning = false;
            if (_rescan) { _rescan = false; _ = ScanAsync(); }
        }
    }

    private static (List<SyncFile> files, string? error) ReadChanged(string folder)
    {
        var files = new List<SyncFile>();
        try
        {
            foreach (var path in Directory.EnumerateFiles(folder, "*.json"))
            {
                if (!NoteFileName().IsMatch(Path.GetFileName(path))) continue;
                try
                {
                    var written = File.GetLastWriteTimeUtc(path);
                    if (SeenWrites.TryGetValue(path, out var seen) && seen == written) continue;
                    var file = JsonSerializer.Deserialize<SyncFile>(File.ReadAllText(path), Json);
                    SeenWrites[path] = written;
                    if (file == null || file.Id + ".json" != Path.GetFileName(path)) continue;
                    // A date in the future (a wrong clock, or a tampered file) would win over every later edit: count
                    // it as the time the file was written instead.
                    var now = DateTime.UtcNow;
                    if (file.Stamp > now) file.Stamp = written < now ? written : now;
                    if (file.DeletedAt > now) file.DeletedAt = now;
                    if (file.Purged && DateTime.UtcNow - file.Stamp > PurgedKept)
                    {
                        File.Delete(path); // every PC has had a month to catch up
                        continue;
                    }
                    files.Add(file);
                }
                catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
                {
                    // Still being written (by OneDrive or another PC): read again next time.
                }
            }
            return (files, null);
        }
        catch (Exception ex)
        {
            Log.Error("Sync: reading the folder", ex);
            return (files, $"Can't read the folder: {ex.Message}");
        }
    }

    private static void Apply(SyncFile file)
    {
        FileStamps[file.Id] = file.Stamp;
        var local = NoteStore.Instance.Get(file.Id);
        if (local != null && local.Stamp > file.Stamp) { MarkDirty(file.Id); return; } // changed here since: send ours
        if (local != null && local.Stamp == file.Stamp) return;                         // the same
        if (local == null && (file.Purged || file.DeletedAt < DateTime.UtcNow - NoteStore.TrashDays)) return; // gone here already

        _applying = true;
        try
        {
            if (file.Purged || file.DeletedAt != null) WindowManager.CloseDeleted(file.Id);
            if (file.Purged && local!.IsEmpty)
            {
                NoteStore.Instance.Delete(file.Id);
                return;
            }
            var note = file.Purged ? local! : file.ToNote();
            note.Stamp = file.Stamp;
            // A note deleted on another PC gets its full time in the trash here, whatever date the file gives.
            if (local != null && (file.Purged || file.DeletedAt != null))
                note.DeletedAt = local.DeletedAt == null ? DateTime.UtcNow : note.DeletedAt > local.DeletedAt ? note.DeletedAt : local.DeletedAt;
            NoteStore.Instance.ApplySynced(note, Origin);
        }
        catch (Exception ex)
        {
            Log.Error("Sync: applying a note", ex);
        }
        finally
        {
            _applying = false;
        }
    }

    /// <summary>The origin passed with changes that came from another PC.</summary>
    public static readonly object Origin = new();

    /// <summary>One note's file in the sync folder.</summary>
    private sealed class SyncFile
    {
        public string Id { get; set; } = "";
        public string Rtf { get; set; } = "";
        public string PlainText { get; set; } = "";
        public string Color { get; set; } = Palette.Default;
        public DateTime Created { get; set; }
        public DateTime Modified { get; set; }
        public DateTime? DeletedAt { get; set; }
        public DateTime Stamp { get; set; }
        public bool Purged { get; set; }

        public static SyncFile From(Note n) => new()
        {
            Id = n.Id, Rtf = n.Rtf, PlainText = n.PlainText, Color = n.Color,
            Created = n.Created, Modified = n.Modified, DeletedAt = n.DeletedAt, Stamp = n.Stamp,
        };

        public Note ToNote() => new()
        {
            Id = Id, Rtf = Rtf, PlainText = PlainText, Color = Palette.Normalize(Color),
            Created = Created, Modified = Modified, DeletedAt = DeletedAt, Stamp = Stamp,
        };
    }
}
