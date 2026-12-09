#:package Microsoft.Data.Sqlite@8.0.11
#:package SQLitePCLRaw.bundle_e_sqlite3@2.1.14
// Sets one setting in a test database. Args: db path, key, value.
using Microsoft.Data.Sqlite;
using var c = new SqliteConnection($"Data Source={args[0]}");
c.Open();
var cmd = c.CreateCommand();
cmd.CommandText = "INSERT INTO settings (key, value) VALUES ($k, $v) ON CONFLICT(key) DO UPDATE SET value=excluded.value";
cmd.Parameters.AddWithValue("$k", args[1]);
cmd.Parameters.AddWithValue("$v", args[2]);
cmd.ExecuteNonQuery();
Console.WriteLine("set");
