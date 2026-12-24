using System.Globalization;
using Microsoft.Data.Sqlite;
using Dogear.Models;

namespace Dogear.Services;

/// <summary>SQLite-backed store for notes and settings in %LOCALAPPDATA%\Dogear\notes.db.</summary>
public sealed class NoteStore
{
    // DataFolder must be initialised before Instance: the constructor reads it.
    // DOGEAR_DATA overrides the location: a separate data folder for testing, so real notes are never touched.
    public static string DataFolder { get; } = ResolveDataFolder();

    /// <summary>
    /// %LOCALAPPDATA%\Dogear. Notes saved before the app was renamed (in %LOCALAPPDATA%\StickyNotes, or StickyNotesClassic
    /// from early builds) are moved there the first time. If that move fails (say an older copy of the app still has
    /// them open), the old folder stays in use so no notes go missing; the move is tried again next start.
    /// </summary>
    private static string ResolveDataFolder()
    {
        if (Environment.GetEnvironmentVariable("DOGEAR_DATA") is { Length: > 0 } custom) return custom;
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var folder = Path.Combine(local, "Dogear");
        if (Directory.Exists(folder)) return folder;
        foreach (var name in new[] { "StickyNotes", "StickyNotesClassic" })
        {
            var old = Path.Combine(local, name);
            if (!Directory.Exists(old)) continue;
            try { Directory.Move(old, folder); return folder; }
            catch (IOException) { return old; }
            catch (UnauthorizedAccessException) { return old; }
        }
        return folder;
    }

    public static NoteStore Instance { get; } = new();

    public string DbPath { get; } = Path.Combine(DataFolder, "notes.db");

    /// <summary>Raised after a note is created or saved. Args: note, origin (the object that saved it, may be null).</summary>
    public event Action<Note, object?>? NoteChanged;
    /// <summary>Raised when a note leaves the notes list: moved to the trash or deleted for good.</summary>
    public event Action<string>? NoteDeleted;

    /// <summary>Raised when what's in the trash changes.</summary>
    public event Action? TrashChanged;

    /// <summary>Notes stay in the trash this long, then are deleted for good.</summary>
    public static readonly TimeSpan TrashDays = TimeSpan.FromDays(7);

    private SqliteConnection? _conn;
    private readonly object _lock = new();

    private NoteStore() { }

    public void Init()
    {
        Directory.CreateDirectory(DataFolder);
        _conn = new SqliteConnection($"Data Source={DbPath}");
        _conn.Open();
        Exec("PRAGMA journal_mode=WAL;");
        Exec("""
            CREATE TABLE IF NOT EXISTS notes (
                id TEXT PRIMARY KEY,
                rtf TEXT NOT NULL DEFAULT '',
                plain_text TEXT NOT NULL DEFAULT '',
                color TEXT NOT NULL DEFAULT 'Lemon',
                x INTEGER NOT NULL DEFAULT 0,
                y INTEGER NOT NULL DEFAULT 0,
                width INTEGER NOT NULL DEFAULT 0,
                height INTEGER NOT NULL DEFAULT 0,
                is_open INTEGER NOT NULL DEFAULT 0,
                is_pinned INTEGER NOT NULL DEFAULT 0,
                created TEXT NOT NULL,
                modified TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS settings (
                key TEXT PRIMARY KEY,
                value TEXT NOT NULL
            );
            """);
        // Added later: trash and sync. Older databases get the columns here.
        AddColumn("deleted_at", "TEXT");
        AddColumn("stamp", "TEXT");
    }

    private void AddColumn(string name, string type)
    {
        using var cmd = Conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM pragma_table_info('notes') WHERE name=$n";
        cmd.Parameters.AddWithValue("$n", name);
        if (Convert.ToInt32(cmd.ExecuteScalar()) == 0) Exec($"ALTER TABLE notes ADD COLUMN {name} {type};");
    }

    /// <summary>A note by id, whether or not it is in the trash.</summary>
    public Note? Get(string id) => Query("WHERE id=$id", id).FirstOrDefault();

    /// <summary>Every note not in the trash.</summary>
    public List<Note> GetAll() => Query("WHERE deleted_at IS NULL", null);

    /// <summary>Notes in the trash, most recently deleted first.</summary>
    public List<Note> GetTrash() => Query("WHERE deleted_at IS NOT NULL", null).OrderByDescending(n => n.DeletedAt).ToList();

    /// <summary>Every note, in the trash or not (for syncing).</summary>
    public List<Note> GetEverything() => Query("", null);

    private List<Note> Query(string where, string? id)
    {
        lock (_lock)
        {
            using var cmd = Conn.CreateCommand();
            cmd.CommandText = $"SELECT id, rtf, plain_text, color, x, y, width, height, is_open, is_pinned, created, modified, deleted_at, stamp FROM notes {where} ORDER BY modified DESC";
            if (id != null) cmd.Parameters.AddWithValue("$id", id);
            using var r = cmd.ExecuteReader();
            var list = new List<Note>();
            while (r.Read())
            {
                list.Add(new Note
                {
                    Id = r.GetString(0),
                    Rtf = r.GetString(1),
                    PlainText = r.GetString(2),
                    Color = Palette.Normalize(r.GetString(3)),
                    X = r.GetInt32(4),
                    Y = r.GetInt32(5),
                    Width = r.GetInt32(6),
                    Height = r.GetInt32(7),
                    IsOpen = r.GetInt32(8) != 0,
                    IsPinned = r.GetInt32(9) != 0,
                    Created = ParseDate(r.GetString(10)),
                    Modified = ParseDate(r.GetString(11)),
                    DeletedAt = r.IsDBNull(12) ? null : ParseDate(r.GetString(12)),
                    Stamp = r.IsDBNull(13) ? ParseDate(r.GetString(11)) : ParseDate(r.GetString(13)),
                });
            }
            return list;
        }
    }

    public Note Create(string color)
    {
        var note = new Note { Color = Palette.Normalize(color) };
        Save(note, null, touchModified: false);
        return note;
    }

    /// <summary>
    /// Insert or update a note (not its trash state: see <see cref="Trash"/>). A change to its text or colour stamps
    /// it, so syncing knows this copy is the newest.
    /// </summary>
    public void Save(Note note, object? origin, bool touchModified = true)
    {
        if (touchModified) note.Modified = DateTime.UtcNow;
        lock (_lock)
        {
            using var cmd = Conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO notes (id, rtf, plain_text, color, x, y, width, height, is_open, is_pinned, created, modified, stamp)
                VALUES ($id, $rtf, $plain, $color, $x, $y, $w, $h, $open, $pinned, $created, $modified, $stamp)
                ON CONFLICT(id) DO UPDATE SET
                    stamp=CASE WHEN rtf IS NOT excluded.rtf OR color IS NOT excluded.color THEN excluded.stamp ELSE stamp END,
                    rtf=excluded.rtf, plain_text=excluded.plain_text, color=excluded.color,
                    x=excluded.x, y=excluded.y, width=excluded.width, height=excluded.height,
                    is_open=excluded.is_open, is_pinned=excluded.is_pinned, modified=excluded.modified;
                """;
            cmd.Parameters.AddWithValue("$stamp", DateTime.UtcNow.ToString("O"));
            cmd.Parameters.AddWithValue("$id", note.Id);
            cmd.Parameters.AddWithValue("$rtf", note.Rtf);
            cmd.Parameters.AddWithValue("$plain", note.PlainText);
            cmd.Parameters.AddWithValue("$color", note.Color);
            cmd.Parameters.AddWithValue("$x", note.X);
            cmd.Parameters.AddWithValue("$y", note.Y);
            cmd.Parameters.AddWithValue("$w", note.Width);
            cmd.Parameters.AddWithValue("$h", note.Height);
            cmd.Parameters.AddWithValue("$open", note.IsOpen ? 1 : 0);
            cmd.Parameters.AddWithValue("$pinned", note.IsPinned ? 1 : 0);
            cmd.Parameters.AddWithValue("$created", note.Created.ToString("O"));
            cmd.Parameters.AddWithValue("$modified", note.Modified.ToString("O"));
            cmd.ExecuteNonQuery();
        }
        NoteChanged?.Invoke(note, origin);
    }

    /// <summary>
    /// Loads the latest copy of a note, applies <paramref name="change"/> and saves it. Use this from views that only
    /// own part of a note (e.g. the list editing text) so they never overwrite fields another view changed.
    /// </summary>
    public Note? Mutate(string id, Action<Note> change, object? origin, bool touchModified = true)
    {
        var note = Get(id);
        if (note == null) return null;
        change(note);
        Save(note, origin, touchModified);
        return note;
    }

    /// <summary>Deletes a note for good (an empty note being thrown away, or one leaving the trash).</summary>
    public void Delete(string id)
    {
        bool wasTrashed = Get(id)?.DeletedAt != null;
        lock (_lock)
        {
            using var cmd = Conn.CreateCommand();
            cmd.CommandText = "DELETE FROM notes WHERE id=$id";
            cmd.Parameters.AddWithValue("$id", id);
            cmd.ExecuteNonQuery();
        }
        NoteDeleted?.Invoke(id);
        if (wasTrashed) TrashChanged?.Invoke();
    }

    /// <summary>Moves a note to the trash (closed on the desktop; deleted for good after <see cref="TrashDays"/>).</summary>
    public void Trash(string id) => SetTrashed(id, DateTime.UtcNow);

    /// <summary>Takes a note out of the trash, back into the notes list.</summary>
    public void Restore(string id) => SetTrashed(id, null);

    private void SetTrashed(string id, DateTime? deletedAt)
    {
        lock (_lock)
        {
            using var cmd = Conn.CreateCommand();
            cmd.CommandText = "UPDATE notes SET deleted_at=$d, is_open=CASE WHEN $d IS NULL THEN is_open ELSE 0 END, stamp=$stamp WHERE id=$id";
            cmd.Parameters.AddWithValue("$id", id);
            cmd.Parameters.AddWithValue("$d", (object?)deletedAt?.ToString("O") ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$stamp", DateTime.UtcNow.ToString("O"));
            cmd.ExecuteNonQuery();
        }
        if (deletedAt != null) NoteDeleted?.Invoke(id);
        else if (Get(id) is { } note) NoteChanged?.Invoke(note, null);
        TrashChanged?.Invoke();
    }

    /// <summary>Deletes for good every note that has been in the trash longer than <see cref="TrashDays"/>.</summary>
    public void PurgeOldTrash()
    {
        var cutoff = DateTime.UtcNow - TrashDays;
        foreach (var n in GetTrash().Where(n => n.DeletedAt < cutoff)) Delete(n.Id);
    }

    /// <summary>
    /// Notes stamped in the future (saved while this PC's clock was wrong, or synced from such a PC) would win over
    /// every later edit: they get the date they were modified instead. Raises no events.
    /// </summary>
    public void RepairFutureStamps()
    {
        lock (_lock)
        {
            using var cmd = Conn.CreateCommand();
            cmd.CommandText = "UPDATE notes SET stamp=min(modified, $now) WHERE stamp > $now";
            cmd.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>
    /// Takes a newer copy of a note from another PC: text, colour, dates and trash state. Where it sits on this
    /// PC's desktop stays as it is. Raises the same events as a local change.
    /// </summary>
    public void ApplySynced(Note remote, object origin)
    {
        bool wasTrashed = Get(remote.Id)?.DeletedAt != null;
        lock (_lock)
        {
            using var cmd = Conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO notes (id, rtf, plain_text, color, created, modified, deleted_at, stamp)
                VALUES ($id, $rtf, $plain, $color, $created, $modified, $d, $stamp)
                ON CONFLICT(id) DO UPDATE SET
                    rtf=excluded.rtf, plain_text=excluded.plain_text, color=excluded.color, created=excluded.created,
                    modified=excluded.modified, deleted_at=excluded.deleted_at, stamp=excluded.stamp,
                    is_open=CASE WHEN excluded.deleted_at IS NULL THEN is_open ELSE 0 END;
                """;
            cmd.Parameters.AddWithValue("$id", remote.Id);
            cmd.Parameters.AddWithValue("$rtf", remote.Rtf);
            cmd.Parameters.AddWithValue("$plain", remote.PlainText);
            cmd.Parameters.AddWithValue("$color", remote.Color);
            cmd.Parameters.AddWithValue("$created", remote.Created.ToString("O"));
            cmd.Parameters.AddWithValue("$modified", remote.Modified.ToString("O"));
            cmd.Parameters.AddWithValue("$d", (object?)remote.DeletedAt?.ToString("O") ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$stamp", remote.Stamp.ToString("O"));
            cmd.ExecuteNonQuery();
        }
        var note = Get(remote.Id)!;
        if (note.DeletedAt == null) NoteChanged?.Invoke(note, origin);
        else if (!wasTrashed) NoteDeleted?.Invoke(note.Id);
        if (wasTrashed || note.DeletedAt != null) TrashChanged?.Invoke();
    }

    public string? GetSetting(string key)
    {
        lock (_lock)
        {
            using var cmd = Conn.CreateCommand();
            cmd.CommandText = "SELECT value FROM settings WHERE key=$k";
            cmd.Parameters.AddWithValue("$k", key);
            return cmd.ExecuteScalar() as string;
        }
    }

    public bool ConfirmBeforeDelete
    {
        get => GetSetting("confirmDelete") == "true";
        set => SetSetting("confirmDelete", value ? "true" : "false");
    }

    /// <summary>Clicking a card (or + in the list) edits the note right in the list. Default on.</summary>
    public bool EditInList
    {
        get => GetSetting("editInList") != "false";
        set => SetSetting("editInList", value ? "true" : "false");
    }

    /// <summary>Show the tray icon, and keep running after every window is closed. Default on.</summary>
    public bool ShowInTray
    {
        get => GetSetting("trayIcon") != "false";
        set => SetSetting("trayIcon", value ? "true" : "false");
    }

    /// <summary>Check GitHub once a day for a newer Dogear. Default on.</summary>
    public bool AutoUpdate
    {
        get => GetSetting("autoUpdate") != "false";
        set => SetSetting("autoUpdate", value ? "true" : "false");
    }

    public void SetSetting(string key, string value)
    {
        lock (_lock)
        {
            using var cmd = Conn.CreateCommand();
            cmd.CommandText = "INSERT INTO settings (key, value) VALUES ($k, $v) ON CONFLICT(key) DO UPDATE SET value=excluded.value";
            cmd.Parameters.AddWithValue("$k", key);
            cmd.Parameters.AddWithValue("$v", value);
            cmd.ExecuteNonQuery();
        }
    }

    private SqliteConnection Conn => _conn ?? throw new InvalidOperationException("NoteStore.Init() was not called.");

    private void Exec(string sql)
    {
        using var cmd = Conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static DateTime ParseDate(string s) =>
        DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var d) ? d : DateTime.UtcNow;
}
