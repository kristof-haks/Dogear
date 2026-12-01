using System.Globalization;
using Microsoft.Data.Sqlite;
using StickyNotes.Models;

namespace StickyNotes.Services;

/// <summary>SQLite-backed store for notes and settings in %LOCALAPPDATA%\StickyNotes\notes.db.</summary>
public sealed class NoteStore
{
    // DataFolder must be initialised before Instance: the constructor reads it.
    // STICKYNOTES_DATA overrides the location (used by automated tests so they never touch real notes).
    public static string DataFolder { get; } =
        Environment.GetEnvironmentVariable("STICKYNOTES_DATA") is { Length: > 0 } custom
            ? custom
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "StickyNotes");

    /// <summary>Folder used by early builds; its contents are moved to <see cref="DataFolder"/> on first start.</summary>
    private static string LegacyDataFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "StickyNotesClassic");

    public static NoteStore Instance { get; } = new();

    public string DbPath { get; } = Path.Combine(DataFolder, "notes.db");

    /// <summary>Raised after a note is created or saved. Args: note, origin (the object that saved it, may be null).</summary>
    public event Action<Note, object?>? NoteChanged;
    public event Action<string>? NoteDeleted;

    private SqliteConnection? _conn;
    private readonly object _lock = new();

    private NoteStore() { }

    public void Init()
    {
        MigrateLegacyFolder();
        Directory.CreateDirectory(DataFolder);
        _conn = new SqliteConnection($"Data Source={DbPath}");
        _conn.Open();
        Exec("PRAGMA journal_mode=WAL;");
        Exec("""
            CREATE TABLE IF NOT EXISTS notes (
                id TEXT PRIMARY KEY,
                rtf TEXT NOT NULL DEFAULT '',
                plain_text TEXT NOT NULL DEFAULT '',
                color TEXT NOT NULL DEFAULT 'Yellow',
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
    }

    public Note? Get(string id) => Query("WHERE id=$id", id).FirstOrDefault();

    public List<Note> GetAll() => Query("", null);

    /// <summary>Moves notes saved by early builds into the current data folder (only when the new one doesn't exist yet).</summary>
    private static void MigrateLegacyFolder()
    {
        if (Environment.GetEnvironmentVariable("STICKYNOTES_DATA") is { Length: > 0 }) return; // custom (test) folder
        try
        {
            if (Directory.Exists(LegacyDataFolder) && !Directory.Exists(DataFolder))
                Directory.Move(LegacyDataFolder, DataFolder);
        }
        catch (Exception ex)
        {
            Log.Error("Moving notes from the old data folder", ex);
        }
    }

    private List<Note> Query(string where, string? id)
    {
        lock (_lock)
        {
            using var cmd = Conn.CreateCommand();
            cmd.CommandText = $"SELECT id, rtf, plain_text, color, x, y, width, height, is_open, is_pinned, created, modified FROM notes {where} ORDER BY modified DESC";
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
                    Color = r.GetString(3),
                    X = r.GetInt32(4),
                    Y = r.GetInt32(5),
                    Width = r.GetInt32(6),
                    Height = r.GetInt32(7),
                    IsOpen = r.GetInt32(8) != 0,
                    IsPinned = r.GetInt32(9) != 0,
                    Created = ParseDate(r.GetString(10)),
                    Modified = ParseDate(r.GetString(11)),
                });
            }
            return list;
        }
    }

    public Note Create(string color)
    {
        var note = new Note { Color = color };
        Save(note, null, touchModified: false);
        return note;
    }

    /// <summary>Insert or update every field of a note.</summary>
    public void Save(Note note, object? origin, bool touchModified = true)
    {
        if (touchModified) note.Modified = DateTime.UtcNow;
        lock (_lock)
        {
            using var cmd = Conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO notes (id, rtf, plain_text, color, x, y, width, height, is_open, is_pinned, created, modified)
                VALUES ($id, $rtf, $plain, $color, $x, $y, $w, $h, $open, $pinned, $created, $modified)
                ON CONFLICT(id) DO UPDATE SET
                    rtf=excluded.rtf, plain_text=excluded.plain_text, color=excluded.color,
                    x=excluded.x, y=excluded.y, width=excluded.width, height=excluded.height,
                    is_open=excluded.is_open, is_pinned=excluded.is_pinned, modified=excluded.modified;
                """;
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

    public void Delete(string id)
    {
        lock (_lock)
        {
            using var cmd = Conn.CreateCommand();
            cmd.CommandText = "DELETE FROM notes WHERE id=$id";
            cmd.Parameters.AddWithValue("$id", id);
            cmd.ExecuteNonQuery();
        }
        NoteDeleted?.Invoke(id);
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
