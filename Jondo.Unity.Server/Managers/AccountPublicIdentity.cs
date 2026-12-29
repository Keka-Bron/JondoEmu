using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Managers;

/// <summary>The public name is a world-side account service, never a login, password or role.</summary>
internal static class AccountPublicIdentity
{
    internal sealed record Identity(long AccountId, string Nickname, string Tag, long ChangedUtc);
    // Registration and paid name reservations share this short synchronous boundary.
    internal static readonly object Gate = new();
    private static readonly Regex NameRule = new(@"^[\p{L}][\p{L}\p{Nd}_-]{2,23}\z", RegexOptions.CultureInvariant);
    private static readonly HashSet<string> StaffNames = new(StringComparer.OrdinalIgnoreCase)
        { "admin", "administrator", "administrateur", "moderator", "moderateur", "ankama", "support" };

    internal static string Normalize(string name) => name.Normalize(NormalizationForm.FormC).ToUpperInvariant();
    internal static bool ValidName(string? name) => name is not null && name.Length is >= 3 and <= 24
        && NameRule.IsMatch(name) && !StaffNames.Contains(name);

    internal static void EnsureSchema(SqliteConnection connection, SqliteTransaction? transaction = null)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS AccountPublicIdentities(
                AccountId INTEGER PRIMARY KEY, Nickname TEXT NOT NULL,
                NormalizedName TEXT NOT NULL UNIQUE, Tag TEXT NOT NULL,
                ChangedUtc INTEGER NOT NULL);
            """;
        command.ExecuteNonQuery();
    }

    internal static Identity? Read(SqliteConnection connection, SqliteTransaction? transaction, long account)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT Nickname,Tag,ChangedUtc FROM AccountPublicIdentities WHERE AccountId=$account;";
        command.Parameters.AddWithValue("$account", account);
        using var reader = command.ExecuteReader();
        return reader.Read() ? new(account, reader.GetString(0), reader.GetString(1), reader.GetInt64(2)) : null;
    }

    /// <summary>Every account that has one of its own; the others go by the nickname of their row in auth.db.</summary>
    internal static Dictionary<long, Identity> All()
    {
        var all = new Dictionary<long, Identity>();
        using var connection = OpenReadOnly();
        if (connection is null || !HasTable(connection, "AccountPublicIdentities")) return all;
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT AccountId,Nickname,Tag,ChangedUtc FROM AccountPublicIdentities;";
        using var reader = command.ExecuteReader();
        while (reader.Read()) all[reader.GetInt64(0)] = new(reader.GetInt64(0), reader.GetString(1), reader.GetString(2), reader.GetInt64(3));
        return all;
    }

    internal static void Apply(SqliteConnection connection, SqliteTransaction transaction, long account,
        string nickname, string tag, long changedUtc)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO AccountPublicIdentities(AccountId,Nickname,NormalizedName,Tag,ChangedUtc)
            VALUES($account,$name,$normalized,$tag,$changed)
            ON CONFLICT(AccountId) DO UPDATE SET Nickname=excluded.Nickname,
                NormalizedName=excluded.NormalizedName,Tag=excluded.Tag,ChangedUtc=excluded.ChangedUtc;
            """;
        command.Parameters.AddWithValue("$account", account);
        command.Parameters.AddWithValue("$name", nickname);
        command.Parameters.AddWithValue("$normalized", Normalize(nickname));
        command.Parameters.AddWithValue("$tag", tag);
        command.Parameters.AddWithValue("$changed", changedUtc);
        command.ExecuteNonQuery();
    }

    internal static string NicknameOf(long account, string legacy) => ReadLive(account)?.Nickname ?? legacy;
    internal static string TagOf(long account) => ReadLive(account)?.Tag
        ?? (account % 10000).ToString("D4", CultureInfo.InvariantCulture);

    internal static long Resolve(string nickname)
    {
        try
        {
            using var connection = OpenReadOnly();
            if (connection is null || !HasTable(connection, "AccountPublicIdentities")) return 0;
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT AccountId FROM AccountPublicIdentities WHERE NormalizedName=$name;";
            command.Parameters.AddWithValue("$name", Normalize(nickname));
            return command.ExecuteScalar() is long account ? account : 0;
        }
        catch (SqliteException) { return 0; }
    }

    /// <summary>Called under Gate before registration so it cannot steal a paid or reserved public name.</summary>
    internal static bool ProtectedNickname(string nickname)
    {
        try
        {
            using var connection = OpenReadOnly();
            if (connection is null) return false;
            string normalized = Normalize(nickname);
            if (HasTable(connection, "AccountPublicIdentities"))
            {
                using var command = connection.CreateCommand();
                command.CommandText = "SELECT 1 FROM AccountPublicIdentities WHERE NormalizedName=$name LIMIT 1;";
                command.Parameters.AddWithValue("$name", normalized);
                if (command.ExecuteScalar() is not null) return true;
            }
            if (HasTable(connection, "AccountServiceQuotes"))
            {
                using var command = connection.CreateCommand();
                command.CommandText = "SELECT 1 FROM AccountServiceQuotes WHERE ReservedName=$name "
                    + "AND ReceiptId IS NULL AND ExpiresUtc>$now LIMIT 1;";
                command.Parameters.AddWithValue("$name", normalized);
                command.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeSeconds());
                if (command.ExecuteScalar() is not null) return true;
            }
            return false;
        }
        catch (SqliteException) { return true; } // A failed uniqueness check cannot authorize registration.
    }

    private static Identity? ReadLive(long account)
    {
        if (account <= 0) return null;
        try
        {
            using var connection = OpenReadOnly();
            return connection is not null && HasTable(connection, "AccountPublicIdentities")
                ? Read(connection, null, account) : null;
        }
        catch (SqliteException) { return null; }
    }

    private static SqliteConnection? OpenReadOnly()
    {
        var builder = new SqliteConnectionStringBuilder(DatabaseManager.WorldConnectionString)
            { Mode = SqliteOpenMode.ReadOnly };
        if (!File.Exists(builder.DataSource)) return null;
        var connection = new SqliteConnection(builder.ToString());
        try { connection.Open(); return connection; }
        catch { connection.Dispose(); throw; }
    }

    private static bool HasTable(SqliteConnection connection, string table)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT 1 FROM sqlite_master WHERE type='table' AND name=$table;";
        command.Parameters.AddWithValue("$table", table);
        return command.ExecuteScalar() is not null;
    }
}
