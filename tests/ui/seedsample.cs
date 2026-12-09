#:package Microsoft.Data.Sqlite@8.0.11
#:package SQLitePCLRaw.bundle_e_sqlite3@2.1.14
// Sample notes for README screenshots. Args: db path, theme (light|dark), open notes ("yes" to open two on the desktop).
using Microsoft.Data.Sqlite;
using var c = new SqliteConnection($"Data Source={args[0]}");
c.Open();
string theme = args[1];
bool open = args.Length > 2 && args[2] == "yes";

static string Bullets(params string[] items) => string.Concat(items.Select(i =>
    @"\pard{\pntext\f1\'b7\tab}{\*\pn\pnlvlblt\pnf1\pnindent0{\pntxtb\'b7}}" + i + @"\par"));
// Checklist items: a box (U+2610 empty, U+1F5F9 ticked) in Segoe UI Symbol, then the text, struck through when ticked.
static string Checklist(params (string text, bool done)[] items) => string.Concat(items.Select(i =>
    @"\pard\tx720\f2" + (i.done ? (char)92 + "u-10179?" + (char)92 + "u-8711?" : (char)92 + "u9744?") + @"\f0  " + (i.done ? @"\strike " + i.text + @"\strike0" : i.text) + @"\par"));
// Same shape as the RTF the app itself saves (font size 11.5pt = \fs23, bullets with \pnindent0).
static string Rtf(string body) => @"{\rtf1\fbidis\ansi\ansicpg1252\deff0\nouicompat\deflang1033{\fonttbl{\f0\fnil Segoe UI;}{\f1\fnil\fcharset2 Symbol;}{\f2\fnil Segoe UI Symbol;}}" +
    "\r\n" + @"\viewkind4\uc1 \pard\tx720\f0\fs23 " + body + "\r\n}\r\n";

var notes = new (string id, string color, string rtf, string plain, int daysAgo, bool open, int x, int y, int w, int h)[]
{
    ("11111111111111111111111111111111", "Lemon",
        Rtf(@"\b Groceries\b0\par" + Checklist(("Oat milk", true), ("Spinach", true), ("Coffee beans", false), ("Lemons", false), ("Sourdough", false))),
        "Groceries Oat milk Spinach Coffee beans Lemons Sourdough", 0, open, 640, 170, 300, 300),
    ("22222222222222222222222222222222", "Mint",
        Rtf(@"\b Project kickoff\b0  - Thursday 10:00\par" + Bullets(@"Agree on the timeline", @"Who owns the \i design review\i0 ?", "Share the notes after")),
        "Project kickoff - Thursday 10:00 Agree on the timeline Who owns the design review? Share the notes after", 1, false, 0, 0, 0, 0),
    ("33333333333333333333333333333333", "Peach",
        Rtf(@"Call the dentist to move Friday's appointment\par"),
        "Call the dentist to move Friday's appointment", 2, open, 980, 250, 280, 190),
    ("44444444444444444444444444444444", "Lilac",
        Rtf(@"\b Books to read\b0\par" + Bullets(@"\strike The Pragmatic Programmer\strike0", "Thinking, Fast and Slow", "Atomic Habits")),
        "Books to read The Pragmatic Programmer Thinking, Fast and Slow Atomic Habits", 4, false, 0, 0, 0, 0),
    ("55555555555555555555555555555555", "Sky",
        Rtf(@"Weekend: hike the ridge trail if the weather holds\par"),
        "Weekend: hike the ridge trail if the weather holds", 6, false, 0, 0, 0, 0),
};

var cmd = c.CreateCommand();
cmd.CommandText = """
    CREATE TABLE notes (id TEXT PRIMARY KEY, rtf TEXT NOT NULL DEFAULT '', plain_text TEXT NOT NULL DEFAULT '',
      color TEXT NOT NULL DEFAULT 'Yellow', x INTEGER NOT NULL DEFAULT 0, y INTEGER NOT NULL DEFAULT 0, width INTEGER NOT NULL DEFAULT 0,
      height INTEGER NOT NULL DEFAULT 0, is_open INTEGER NOT NULL DEFAULT 0, is_pinned INTEGER NOT NULL DEFAULT 0, created TEXT NOT NULL,
      modified TEXT NOT NULL, deleted_at TEXT, stamp TEXT);
    CREATE TABLE settings (key TEXT PRIMARY KEY, value TEXT NOT NULL);
    """;
cmd.ExecuteNonQuery();
void Set(string k, string v) { var s = c.CreateCommand(); s.CommandText = "INSERT INTO settings VALUES ($k,$v)"; s.Parameters.AddWithValue("$k", k); s.Parameters.AddWithValue("$v", v); s.ExecuteNonQuery(); }
Set("theme", theme);
Set("listOpen", "true");
Set("listBounds", "100,120,400,650");
foreach (var n in args.Length > 3 && args[3] == "empty" ? [] : notes)
{
    var i = c.CreateCommand();
    i.CommandText = "INSERT INTO notes (id, rtf, plain_text, color, x, y, width, height, is_open, is_pinned, created, modified, stamp) VALUES ($id,$rtf,$p,$c,$x,$y,$w,$h,$o,0,$t,$t,$t)";
    var t = DateTime.UtcNow.AddDays(-n.daysAgo).AddHours(-n.daysAgo).ToString("O");
    i.Parameters.AddWithValue("$id", n.id); i.Parameters.AddWithValue("$rtf", n.rtf); i.Parameters.AddWithValue("$p", n.plain);
    i.Parameters.AddWithValue("$c", n.color); i.Parameters.AddWithValue("$x", n.x); i.Parameters.AddWithValue("$y", n.y);
    i.Parameters.AddWithValue("$w", n.w); i.Parameters.AddWithValue("$h", n.h); i.Parameters.AddWithValue("$o", n.open ? 1 : 0);
    i.Parameters.AddWithValue("$t", t);
    i.ExecuteNonQuery();
}
Console.WriteLine("seeded");
