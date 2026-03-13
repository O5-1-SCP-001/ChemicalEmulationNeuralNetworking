using System;
using System.Collections.Generic;
using System.Data;
using Microsoft.Data.Sqlite;

namespace CHEMICALEMULATION.Server
{
    internal sealed class JobStore : IDisposable
    {
        private readonly string _dbPath;
        private readonly SqliteConnection _conn;

        public JobStore(string? dbPath = null)
        {
            _dbPath = dbPath ?? System.IO.Path.Combine(AppContext.BaseDirectory, "jobs.db");
            var cs = new SqliteConnectionStringBuilder { DataSource = _dbPath }.ToString();
            _conn = new SqliteConnection(cs);
            _conn.Open();
            EnsureSchema();
        }

        private void EnsureSchema()
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS Jobs (
  Id TEXT PRIMARY KEY,
  Status INTEGER,
  CreatedAt TEXT,
  StartedAt TEXT,
  FinishedAt TEXT,
  ErrorMessage TEXT,
  ParamSpec TEXT
);
CREATE TABLE IF NOT EXISTS JobOutputs (
  Id INTEGER PRIMARY KEY AUTOINCREMENT,
  JobId TEXT,
  Path TEXT
);
";
            cmd.ExecuteNonQuery();

            using var cmd2 = _conn.CreateCommand();
            cmd2.CommandText = @"
CREATE TABLE IF NOT EXISTS JobLogs (
  RowId INTEGER PRIMARY KEY AUTOINCREMENT,
  JobId TEXT,
  Log TEXT
);
";
            cmd2.ExecuteNonQuery();
        }

        public void SaveJob(JobInfo job)
        {
            using var tran = _conn.BeginTransaction();
            using var up = _conn.CreateCommand();
            up.CommandText = @"INSERT OR REPLACE INTO Jobs (Id, Status, CreatedAt, StartedAt, FinishedAt, ErrorMessage, ParamSpec) VALUES ($id,$status,$created,$started,$finished,$err,$spec)";
            up.Parameters.AddWithValue("$id", job.Id);
            up.Parameters.AddWithValue("$status", (int)job.Status);
            up.Parameters.AddWithValue("$created", job.CreatedAt.ToString("o"));
            up.Parameters.AddWithValue("$started", job.StartedAt?.ToString("o"));
            up.Parameters.AddWithValue("$finished", job.FinishedAt?.ToString("o"));
            up.Parameters.AddWithValue("$err", job.ErrorMessage ?? string.Empty);
            up.Parameters.AddWithValue("$spec", job.ParamSpec ?? string.Empty);
            up.ExecuteNonQuery();

            // replace outputs
            using var del = _conn.CreateCommand();
            del.CommandText = "DELETE FROM JobOutputs WHERE JobId = $id";
            del.Parameters.AddWithValue("$id", job.Id);
            del.ExecuteNonQuery();

            foreach (var p in job.Outputs)
            {
                using var ins = _conn.CreateCommand();
                ins.CommandText = "INSERT INTO JobOutputs (JobId, Path) VALUES ($id, $path)";
                ins.Parameters.AddWithValue("$id", job.Id);
                ins.Parameters.AddWithValue("$path", p);
                ins.ExecuteNonQuery();
            }

            // replace logs
            using var delLogs = _conn.CreateCommand();
            delLogs.CommandText = "DELETE FROM JobLogs WHERE JobId = $id";
            delLogs.Parameters.AddWithValue("$id", job.Id);
            delLogs.ExecuteNonQuery();

            foreach (var log in job.Logs)
            {
                using var insLog = _conn.CreateCommand();
                insLog.CommandText = "INSERT INTO JobLogs (JobId, Log) VALUES ($id, $log)";
                insLog.Parameters.AddWithValue("$id", job.Id);
                insLog.Parameters.AddWithValue("$log", log);
                insLog.ExecuteNonQuery();
            }

            tran.Commit();
        }

        public IEnumerable<JobInfo> LoadJobs()
        {
            var list = new List<JobInfo>();
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "SELECT Id, Status, CreatedAt, StartedAt, FinishedAt, ErrorMessage, ParamSpec FROM Jobs";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var job = new JobInfo
                {
                    Id = r.GetString(0),
                    Status = (JobStatus)r.GetInt32(1),
                    CreatedAt = DateTime.Parse(r.GetString(2)),
                    StartedAt = r.IsDBNull(3) ? null : DateTime.Parse(r.GetString(3)),
                    FinishedAt = r.IsDBNull(4) ? null : DateTime.Parse(r.GetString(4)),
                    ErrorMessage = r.IsDBNull(5) ? null : r.GetString(5),
                    ParamSpec = r.IsDBNull(6) ? string.Empty : r.GetString(6)
                };

                // load outputs
                using var cmd2 = _conn.CreateCommand();
                cmd2.CommandText = "SELECT Path FROM JobOutputs WHERE JobId = $id";
                cmd2.Parameters.AddWithValue("$id", job.Id);
                using var r2 = cmd2.ExecuteReader();
                while (r2.Read()) job.Outputs.Add(r2.GetString(0));

                // load logs
                using var cmd3 = _conn.CreateCommand();
                cmd3.CommandText = "SELECT Log FROM JobLogs WHERE JobId = $id ORDER BY RowId";
                cmd3.Parameters.AddWithValue("$id", job.Id);
                try
                {
                    using var r3 = cmd3.ExecuteReader();
                    while (r3.Read()) job.Logs.Add(r3.GetString(0));
                }
                catch { }

                list.Add(job);
            }

            return list;
        }

        public void Dispose()
        {
            _conn?.Dispose();
        }
    }
}
