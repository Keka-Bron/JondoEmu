using Microsoft.Data.Sqlite;

namespace DofusQoL.Core;

/// <summary>
/// Isolated SQLite storage for Dofus QoL under mods/data/dofus-qol/dofus_qol.db (tables dofus_qol_*).
/// Never modifies world.db or auth.db.
/// </summary>
internal sealed class QoLStorage
{
    private readonly string _connectionString;
    private readonly object _schemaGate = new();

    public string DatabasePath { get; }

    public QoLStorage(string dataDirectory)
    {
        if (string.IsNullOrWhiteSpace(dataDirectory))
            throw new ArgumentException("Data directory cannot be empty.", nameof(dataDirectory));

        Directory.CreateDirectory(dataDirectory);
        DatabasePath = Path.Combine(dataDirectory, "dofus_qol.db");
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = DatabasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared
        }.ToString();

        InitializePragmas();
    }

    public SqliteConnection OpenConnection()
    {
        var conn = new SqliteConnection(_connectionString);
        try
        {
            conn.Open();
            using var pragma = conn.CreateCommand();
            pragma.CommandText = "PRAGMA busy_timeout = 5000;";
            pragma.ExecuteNonQuery();
            return conn;
        }
        catch
        {
            conn.Dispose();
            throw;
        }
    }

    public void EnsureSchema(string ddl)
    {
        if (string.IsNullOrWhiteSpace(ddl)) return;
        lock (_schemaGate)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = ddl;
            cmd.ExecuteNonQuery();
        }
    }

    private void InitializePragmas()
    {
        lock (_schemaGate)
        {
            using var conn = new SqliteConnection(_connectionString);
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "PRAGMA journal_mode = WAL; PRAGMA synchronous = NORMAL; PRAGMA busy_timeout = 5000;";
            cmd.ExecuteNonQuery();
        }
    }
}
