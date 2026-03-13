using System;
using System.Data;
using Microsoft.Data.Sqlite;

namespace CHEMICALEMULATION.Server
{
    internal sealed class LockoutStore : IDisposable
    {
        private readonly SqliteConnection _conn;

        public LockoutStore(string? dbPath = null)
        {
            var path = dbPath ?? System.IO.Path.Combine(AppContext.BaseDirectory, "lockout.db");
            _conn = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path }.ToString());
            _conn.Open();
            EnsureSchema();
        }

        private void EnsureSchema()
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS FailedLogins (
  Id INTEGER PRIMARY KEY AUTOINCREMENT,
  Username TEXT,
  AttemptAt TEXT
);
CREATE TABLE IF NOT EXISTS Lockouts (
  Username TEXT PRIMARY KEY,
  LockedUntil TEXT
);
";
            cmd.ExecuteNonQuery();
        }

        public void RecordFailed(string username)
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "INSERT INTO FailedLogins (Username, AttemptAt) VALUES ($u,$t)";
            cmd.Parameters.AddWithValue("$u", username);
            cmd.Parameters.AddWithValue("$t", DateTime.UtcNow.ToString("o"));
            cmd.ExecuteNonQuery();
        }

        public bool IsLocked(string username, out TimeSpan remaining)
        {
            remaining = TimeSpan.Zero;
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "SELECT LockedUntil FROM Lockouts WHERE Username = $u";
            cmd.Parameters.AddWithValue("$u", username);
            using var r = cmd.ExecuteReader();
            if (r.Read())
            {
                var until = DateTime.Parse(r.GetString(0));
                if (until > DateTime.UtcNow)
                {
                    remaining = until - DateTime.UtcNow;
                    return true;
                }
                else
                {
                    // expired; remove
                    r.Close();
                    using var del = _conn.CreateCommand();
                    del.CommandText = "DELETE FROM Lockouts WHERE Username = $u";
                    del.Parameters.AddWithValue("$u", username);
                    del.ExecuteNonQuery();
                    return false;
                }
            }

            return false;
        }

        public void Lock(string username, TimeSpan duration)
        {
            var until = DateTime.UtcNow.Add(duration).ToString("o");
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "INSERT OR REPLACE INTO Lockouts (Username, LockedUntil) VALUES ($u,$t)";
            cmd.Parameters.AddWithValue("$u", username);
            cmd.Parameters.AddWithValue("$t", until);
            cmd.ExecuteNonQuery();
        }

        public void Dispose() => _conn.Dispose();
    }
}
