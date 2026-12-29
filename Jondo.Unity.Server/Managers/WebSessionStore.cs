using System.Security.Cryptography;
using System.Text;
using Jondo.Unity.Launcher;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Managers;

/// <summary>
/// The website's sessions, in a table of their own of auth.db: signing in on the site touches neither the launcher's
/// token nor the game's, and a site token opens only the site's routes and the administrators' ones.
/// </summary>
/// <remarks>
/// Only the token's SHA-256 is stored, so a copy of the base gives no live session. A session ends when it is closed,
/// after <see cref="Idle"/> without use, or <see cref="Lifetime"/> after it was opened.
/// </remarks>
internal sealed class WebSessionStore(string connectionString)
{
    internal const string Prefix = "web_";
    internal static readonly TimeSpan Lifetime = TimeSpan.FromDays(7), Idle = TimeSpan.FromHours(24);

    /// <summary>How stale the last use may be before it is written again: not on every request.</summary>
    private static readonly TimeSpan Touch = TimeSpan.FromMinutes(5);

    /// <summary>The sessions kept per account; opening one more closes the oldest.</summary>
    internal const int PerAccount = 20;

    internal static WebSessionStore Current { get; } = new(Paths.AuthConnectionString);

    private readonly object _gate = new();
    private bool _ready;

    internal static bool IsWebToken(string? token) => token?.StartsWith(Prefix, StringComparison.Ordinal) == true;

    internal (string Token, DateTimeOffset Expires) Open(long accountId, DateTimeOffset now)
    {
        string token = Prefix + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        using var db = Connect();
        Run(db, "DELETE FROM WebSessions WHERE CreatedAt <= $born OR LastSeen <= $seen;",
            ("$born", (now - Lifetime).ToUnixTimeSeconds()), ("$seen", (now - Idle).ToUnixTimeSeconds()));
        Run(db, "INSERT INTO WebSessions (TokenHash, AccountId, CreatedAt, LastSeen) VALUES ($hash, $account, $now, $now);",
            ("$hash", Hash(token)), ("$account", accountId), ("$now", now.ToUnixTimeSeconds()));
        Run(db, """
            DELETE FROM WebSessions WHERE AccountId = $account AND rowid NOT IN
                (SELECT rowid FROM WebSessions WHERE AccountId = $account ORDER BY CreatedAt DESC, rowid DESC LIMIT $most);
            """, ("$account", accountId), ("$most", PerAccount));
        return (token, now + Lifetime);
    }

    /// <summary>The account of a live session, or 0.</summary>
    internal long Resolve(string? token, DateTimeOffset now)
    {
        if (!IsWebToken(token)) return 0;
        string hash = Hash(token!);
        using var db = Connect();
        long account, seen;
        using (var read = db.CreateCommand())
        {
            read.CommandText = "SELECT AccountId, LastSeen FROM WebSessions WHERE TokenHash = $hash AND CreatedAt > $born AND LastSeen > $idle;";
            read.Parameters.AddWithValue("$hash", hash);
            read.Parameters.AddWithValue("$born", (now - Lifetime).ToUnixTimeSeconds());
            read.Parameters.AddWithValue("$idle", (now - Idle).ToUnixTimeSeconds());
            using var row = read.ExecuteReader();
            if (!row.Read()) return 0;
            (account, seen) = (row.GetInt64(0), row.GetInt64(1));
        }
        if (now.ToUnixTimeSeconds() - seen >= Touch.TotalSeconds)
            Run(db, "UPDATE WebSessions SET LastSeen = $now WHERE TokenHash = $hash;", ("$now", now.ToUnixTimeSeconds()), ("$hash", hash));
        return account;
    }

    internal void Close(string token)
    {
        using var db = Connect();
        Run(db, "DELETE FROM WebSessions WHERE TokenHash = $hash;", ("$hash", Hash(token)));
    }

    /// <summary>Closes every site session of an account, but the one of <paramref name="except"/>; how many there were.</summary>
    internal int CloseAll(long accountId, string? except = null)
    {
        using var db = Connect();
        return Run(db, "DELETE FROM WebSessions WHERE AccountId = $account AND TokenHash <> $kept;",
            ("$account", accountId), ("$kept", except == null ? "" : Hash(except)));
    }

    /// <summary>How many live sessions an account has.</summary>
    internal int Count(long accountId, DateTimeOffset now)
    {
        using var db = Connect();
        using var count = db.CreateCommand();
        count.CommandText = "SELECT COUNT(*) FROM WebSessions WHERE AccountId = $account AND CreatedAt > $born AND LastSeen > $idle;";
        count.Parameters.AddWithValue("$account", accountId);
        count.Parameters.AddWithValue("$born", (now - Lifetime).ToUnixTimeSeconds());
        count.Parameters.AddWithValue("$idle", (now - Idle).ToUnixTimeSeconds());
        return (int)(long)count.ExecuteScalar()!;
    }

    private SqliteConnection Connect()
    {
        var db = new SqliteConnection(connectionString);
        try
        {
            db.Open();
            lock (_gate)
            {
                if (_ready) return db;
                Run(db, """
                    CREATE TABLE IF NOT EXISTS WebSessions (
                        TokenHash TEXT PRIMARY KEY,
                        AccountId INTEGER NOT NULL,
                        CreatedAt INTEGER NOT NULL,
                        LastSeen INTEGER NOT NULL
                    );
                    CREATE INDEX IF NOT EXISTS WebSessionsByAccount ON WebSessions (AccountId);
                    """);
                _ready = true;
            }
            return db;
        }
        catch
        {
            db.Dispose();
            throw;
        }
    }

    private static string Hash(string token) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private static int Run(SqliteConnection db, string sql, params (string Name, object Value)[] values)
    {
        using var command = db.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in values) command.Parameters.AddWithValue(name, value);
        return command.ExecuteNonQuery();
    }
}
