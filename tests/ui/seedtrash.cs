#:package Microsoft.Data.Sqlite@8.0.11
#:package SQLitePCLRaw.bundle_e_sqlite3@2.1.14
// Old-schema database (no trash/sync columns) with three notes, sync turned on to a test folder.
// Args: db path, sync folder. Two trashed notes are added by the app's own migration path? No: the old schema has no
// deleted_at, so those are added after creating the new columns here, as the app would (ALTER TABLE).
using Microsoft.Data.Sqlite;
using var c = new SqliteConnection($"Data Source={args[0]}");
c.Open();
var cmd = c.CreateCommand();
string old = DateTime.UtcNow.AddDays(-8).ToString("O"), recent = DateTime.UtcNow.AddDays(-2).ToString("O");
cmd.CommandText = $$"""
    CREATE TABLE IF NOT EXISTS notes (id TEXT PRIMARY KEY, rtf TEXT NOT NULL DEFAULT '', plain_text TEXT NOT NULL DEFAULT '',
      color TEXT NOT NULL DEFAULT 'Yellow', x INTEGER NOT NULL DEFAULT 0, y INTEGER NOT NULL DEFAULT 0, width INTEGER NOT NULL DEFAULT 0,
      height INTEGER NOT NULL DEFAULT 0, is_open INTEGER NOT NULL DEFAULT 0, is_pinned INTEGER NOT NULL DEFAULT 0, created TEXT NOT NULL, modified TEXT NOT NULL);
    CREATE TABLE IF NOT EXISTS settings (key TEXT PRIMARY KEY, value TEXT NOT NULL);
    INSERT INTO settings VALUES ('theme', 'light');
    INSERT INTO settings VALUES ('syncEnabled', 'true');
    INSERT INTO settings VALUES ('syncFolder', '{{args[1].Replace("'", "''")}}');
    INSERT INTO notes VALUES ('aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa', '{\rtf1\ansi Alpha note\par}', 'Alpha note', 'Yellow', 0,0,0,0,0,0, '2026-01-01T00:00:00.0000000Z', '2026-03-01T00:00:00.0000000Z');
    INSERT INTO notes VALUES ('bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb', '{\rtf1\ansi Bravo note\par}', 'Bravo note', 'Green', 0,0,0,0,0,0, '2026-01-02T00:00:00.0000000Z', '2026-02-05T00:00:00.0000000Z');
    INSERT INTO notes VALUES ('cccccccccccccccccccccccccccccccc', '{\rtf1\ansi Charlie note\par}', 'Charlie note', 'Blue', 0,0,0,0,0,0, '2026-01-03T00:00:00.0000000Z', '2026-02-01T00:00:00.0000000Z');
    ALTER TABLE notes ADD COLUMN deleted_at TEXT;
    ALTER TABLE notes ADD COLUMN stamp TEXT;
    INSERT INTO notes VALUES ('eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeee', '{\rtf1\ansi Echo note\par}', 'Echo note', 'Pink', 0,0,0,0,0,0, '2026-01-04T00:00:00.0000000Z', '2026-01-04T00:00:00.0000000Z', '{{recent}}', '{{recent}}');
    INSERT INTO notes VALUES ('ffffffffffffffffffffffffffffffff', '{\rtf1\ansi Old note\par}', 'Old note', 'Gray', 0,0,0,0,0,0, '2026-01-04T00:00:00.0000000Z', '2026-01-04T00:00:00.0000000Z', '{{old}}', '{{old}}');
    """;
cmd.ExecuteNonQuery();
Console.WriteLine("seeded");
