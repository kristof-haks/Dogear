#:package Microsoft.Data.Sqlite@8.0.11
#:package SQLitePCLRaw.bundle_e_sqlite3@2.1.14
using Microsoft.Data.Sqlite;
using var c = new SqliteConnection($"Data Source={args[0]};Mode=ReadOnly");
c.Open();
var cmd = c.CreateCommand();
cmd.CommandText = "SELECT id, modified, is_open FROM notes ORDER BY id";
using var r = cmd.ExecuteReader();
while (r.Read()) Console.WriteLine($"{r.GetString(0)} {r.GetString(1)} open={r.GetInt32(2)}");
