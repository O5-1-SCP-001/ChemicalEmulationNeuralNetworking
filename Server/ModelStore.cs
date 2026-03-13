using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Data.Sqlite;

namespace CHEMICALEMULATION.Server
{
    public sealed class ModelInfo
    {
        public string Id { get; init; } = Guid.NewGuid().ToString("D");
        public string Name { get; set; } = string.Empty;
        public string Path { get; set; } = string.Empty;
        public string? Description { get; set; }
        public int Version { get; set; } = 1;
        public DateTime CreatedAt { get; init; } = DateTime.UtcNow;
    }

    public sealed class ModelStore : IDisposable
    {
        private readonly string _dbPath;
        private readonly string _modelsDir;
        private readonly SqliteConnection _conn;

        public ModelStore(string? dbPath = null)
        {
            _modelsDir = System.IO.Path.Combine(AppContext.BaseDirectory, "models");
            Directory.CreateDirectory(_modelsDir);

            _dbPath = dbPath ?? System.IO.Path.Combine(AppContext.BaseDirectory, "models.db");
            var cs = new SqliteConnectionStringBuilder { DataSource = _dbPath }.ToString();
            _conn = new SqliteConnection(cs);
            _conn.Open();
            EnsureSchema();
        }

        private void EnsureSchema()
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS Models (
  Id TEXT PRIMARY KEY,
  Name TEXT,
  Path TEXT,
  Description TEXT,
  CreatedAt TEXT
);
";
            cmd.ExecuteNonQuery();
        }

        public ModelInfo SaveModel(string fileName, Stream content, string? description = null)
        {
            var id = Guid.NewGuid().ToString("D");
            var dest = System.IO.Path.Combine(_modelsDir, id + System.IO.Path.GetExtension(fileName));
            using (var fs = System.IO.File.Create(dest))
            {
                content.CopyTo(fs);
            }

            var info = new ModelInfo { Id = id, Name = fileName, Path = dest, Description = description };

            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "INSERT INTO Models (Id, Name, Path, Description, CreatedAt, Version) VALUES ($id,$name,$path,$desc,$created,$ver)";
            cmd.Parameters.AddWithValue("$id", info.Id);
            cmd.Parameters.AddWithValue("$name", info.Name);
            cmd.Parameters.AddWithValue("$path", info.Path);
            cmd.Parameters.AddWithValue("$desc", info.Description ?? string.Empty);
            cmd.Parameters.AddWithValue("$ver", info.Version);
            cmd.Parameters.AddWithValue("$created", info.CreatedAt.ToString("o"));
            cmd.ExecuteNonQuery();

            return info;
        }

        public IEnumerable<ModelInfo> ListModels()
        {
            var list = new List<ModelInfo>();
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "SELECT Id, Name, Path, Description, CreatedAt FROM Models";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var info = new ModelInfo
                {
                    Id = r.GetString(0),
                    Name = r.GetString(1),
                    Path = r.GetString(2),
                    Description = r.IsDBNull(3) ? null : r.GetString(3),
                    CreatedAt = DateTime.Parse(r.GetString(4))
                };
                list.Add(info);
            }
            return list;
        }

        public ModelInfo? GetModel(string id)
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "SELECT Id, Name, Path, Description, CreatedAt FROM Models WHERE Id = $id";
            cmd.Parameters.AddWithValue("$id", id);
            using var r = cmd.ExecuteReader();
            if (r.Read())
            {
                return new ModelInfo
                {
                    Id = r.GetString(0),
                    Name = r.GetString(1),
                    Path = r.GetString(2),
                    Description = r.IsDBNull(3) ? null : r.GetString(3),
                    CreatedAt = DateTime.Parse(r.GetString(4))
                };
            }
            return null;
        }

        public bool DeleteModel(string id)
        {
            var m = GetModel(id);
            if (m == null) return false;
            try
            {
                if (System.IO.File.Exists(m.Path)) System.IO.File.Delete(m.Path);
            }
            catch { }

            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "DELETE FROM Models WHERE Id = $id";
            cmd.Parameters.AddWithValue("$id", id);
            var n = cmd.ExecuteNonQuery();
            return n > 0;
        }

        public void Dispose() => _conn.Dispose();
    }
}
