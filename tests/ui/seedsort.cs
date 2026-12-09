#:package Microsoft.Data.Sqlite@8.0.11
#:package SQLitePCLRaw.bundle_e_sqlite3@2.1.14
// Three notes with distinct created/modified times; "b" is open on the desktop. Arg: db path.
using Microsoft.Data.Sqlite;
using var c = new SqliteConnection($"Data Source={args[0]}");
c.Open();
var cmd = c.CreateCommand();
cmd.CommandText = """
    CREATE TABLE IF NOT EXISTS notes (id TEXT PRIMARY KEY, rtf TEXT NOT NULL DEFAULT '', plain_text TEXT NOT NULL DEFAULT '',
      color TEXT NOT NULL DEFAULT 'Yellow', x INTEGER NOT NULL DEFAULT 0, y INTEGER NOT NULL DEFAULT 0, width INTEGER NOT NULL DEFAULT 0,
      height INTEGER NOT NULL DEFAULT 0, is_open INTEGER NOT NULL DEFAULT 0, is_pinned INTEGER NOT NULL DEFAULT 0, created TEXT NOT NULL, modified TEXT NOT NULL);
    CREATE TABLE IF NOT EXISTS settings (key TEXT PRIMARY KEY, value TEXT NOT NULL);
    INSERT INTO settings VALUES ('theme', 'light');
    INSERT INTO settings VALUES ('customOrder', 'bravo-note,charlie-note,alpha-note');
    INSERT INTO notes VALUES ('alpha-note', '{\rtf1\ansi Alpha note\par}', 'Alpha note', 'Yellow', 0, 0, 0, 0, 0, 0, '2026-01-01T00:00:00.0000000Z', '2026-03-01T00:00:00.0000000Z');
    INSERT INTO notes VALUES ('bravo-note', '{\rtf1\ansi Bravo note\par}', 'Bravo note', 'Green', 1000, 200, 440, 440, 1, 0, '2026-01-02T00:00:00.0000000Z', '2026-01-05T00:00:00.0000000Z');
    INSERT INTO notes VALUES ('charlie-note', '{\rtf1\ansi Charlie note\par}', 'Charlie note', 'Blue', 0, 0, 0, 0, 0, 0, '2026-01-03T00:00:00.0000000Z', '2026-02-01T00:00:00.0000000Z');
    """;
cmd.ExecuteNonQuery();
Console.WriteLine("seeded");

