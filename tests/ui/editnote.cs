#:package Microsoft.Data.Sqlite@8.0.11
#:package SQLitePCLRaw.bundle_e_sqlite3@2.1.14
// Changes a note's text in a test database, stamped now as the app would. Args: db path, note id, text, and a date to
// stamp it with instead of now (optional).
using Microsoft.Data.Sqlite;
using var c = new SqliteConnection($"Data Source={args[0]}");
c.Open();
var cmd = c.CreateCommand();
cmd.CommandText = "UPDATE notes SET rtf=$r, plain_text=$t, modified=$now, stamp=$stamp WHERE id=$id";
cmd.Parameters.AddWithValue("$r", @"{\rtf1\ansi " + args[2] + @"\par}");
cmd.Parameters.AddWithValue("$t", args[2]);
cmd.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
cmd.Parameters.AddWithValue("$stamp", args.Length > 3 ? args[3] : DateTime.UtcNow.ToString("O"));
cmd.Parameters.AddWithValue("$id", args[1]);
cmd.ExecuteNonQuery();
Console.WriteLine("edited");
