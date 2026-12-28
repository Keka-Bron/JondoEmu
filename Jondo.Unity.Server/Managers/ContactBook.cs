using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Managers;

/// <summary>The lists of <see cref="Contacts"/> kept in one database: this world's, or the 2.x game's.</summary>
public sealed class ContactBook(Func<string> connectionString)
{
    private readonly object _gate = new object();
    private readonly Dictionary<long, HashSet<long>> _ignored = new();
    private volatile bool _tableReady;

    /// <summary>The accounts this one has added, oldest first.</summary>
    public IReadOnlyList<long> ContactsOf(long accountId) => Read(accountId, Contacts.Contact);

    /// <summary>The accounts this one has blocked, oldest first.</summary>
    public IReadOnlyList<long> BlockedOf(long accountId) => Read(accountId, Contacts.Blocked);

    /// <summary>The accounts this one ignores this session.</summary>
    public IReadOnlyList<long> IgnoredOf(long accountId)
    {
        lock (_gate)
            return _ignored.TryGetValue(accountId, out var set) ? set.ToList() : new List<long>();
    }

    /// <summary>The accounts that have this one among their contacts.</summary>
    public IReadOnlyList<long> ListedBy(long accountId)
    {
        var found = new List<long>();
        if (accountId <= 0) return found;
        try
        {
            EnsureTable();
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT AccountId FROM AccountContacts WHERE OtherId = $o AND Kind = $k ORDER BY rowid;";
            command.Parameters.AddWithValue("$o", accountId);
            command.Parameters.AddWithValue("$k", Contacts.Contact);
            using var reader = command.ExecuteReader();
            while (reader.Read()) found.Add(reader.GetInt64(0));
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Contacts] Could not read who lists {accountId}: {ex.Message}");
        }
        return found;
    }

    public bool IsContact(long accountId, long otherId) => ContactsOf(accountId).Contains(otherId);

    public bool IsBlocked(long accountId, long otherId) => BlockedOf(accountId).Contains(otherId);

    public bool IsIgnored(long accountId, long otherId)
    {
        lock (_gate)
            return _ignored.TryGetValue(accountId, out var set) && set.Contains(otherId);
    }

    /// <summary>Both have added each other: they see each other playing.</summary>
    public bool AreMutual(long a, long b) => IsContact(a, b) && IsContact(b, a);

    /// <summary>Whether a player keeps another away: blocked, or ignored this session.</summary>
    public bool Shuts(long accountId, long otherId)
        => accountId > 0 && otherId > 0 && (IsBlocked(accountId, otherId) || IsIgnored(accountId, otherId));

    /// <summary>Puts another account in one of the lists; false if it was there already.</summary>
    public bool Add(long accountId, long otherId, int kind)
    {
        if (accountId <= 0 || otherId <= 0) return false;
        try
        {
            EnsureTable();
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = "INSERT OR IGNORE INTO AccountContacts (AccountId, OtherId, Kind) VALUES ($a, $o, $k);";
            command.Parameters.AddWithValue("$a", accountId);
            command.Parameters.AddWithValue("$o", otherId);
            command.Parameters.AddWithValue("$k", kind);
            return command.ExecuteNonQuery() > 0;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Contacts] Could not add {otherId} to the list {kind} of {accountId}: {ex.Message}");
            return false;
        }
    }

    /// <summary>Takes another account out of one of the lists; false if it was not there.</summary>
    public bool Remove(long accountId, long otherId, int kind)
    {
        if (accountId <= 0 || otherId <= 0) return false;
        try
        {
            EnsureTable();
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = "DELETE FROM AccountContacts WHERE AccountId = $a AND OtherId = $o AND Kind = $k;";
            command.Parameters.AddWithValue("$a", accountId);
            command.Parameters.AddWithValue("$o", otherId);
            command.Parameters.AddWithValue("$k", kind);
            return command.ExecuteNonQuery() > 0;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Contacts] Could not remove {otherId} from the list {kind} of {accountId}: {ex.Message}");
            return false;
        }
    }

    /// <summary>Ignores another account until this one leaves; false if it was ignored already.</summary>
    public bool Ignore(long accountId, long otherId)
    {
        if (accountId <= 0 || otherId <= 0) return false;
        lock (_gate)
        {
            if (!_ignored.TryGetValue(accountId, out var set)) _ignored[accountId] = set = new HashSet<long>();
            return set.Add(otherId);
        }
    }

    /// <summary>Stops ignoring another account; false if it was not ignored.</summary>
    public bool Unignore(long accountId, long otherId)
    {
        lock (_gate)
            return _ignored.TryGetValue(accountId, out var set) && set.Remove(otherId);
    }

    /// <summary>
    /// Whether the account wants to hear when a mutual friend connects: the friends window's
    /// «Avertir quand mes amis se connectent», kept as AccountConnectionWarnings.
    /// </summary>
    public bool WarnsOnConnection(long accountId) => Warns(ConnectionWarnings, accountId);

    public void SetWarnsOnConnection(long accountId, bool warns) => SetWarns(ConnectionWarnings, accountId, warns);

    /// <summary>
    /// Whether the account wants to hear when a contact completes an achievement: a toggle of
    /// Options' game category (kpb), kept as AccountAchievementWarnings.
    /// </summary>
    public bool WarnsOnAchievement(long accountId) => Warns(AchievementWarnings, accountId);

    public void SetWarnsOnAchievement(long accountId, bool warns) => SetWarns(AchievementWarnings, accountId, warns);

    /// <summary>
    /// Whether the account wants to hear when a contact's character dies for good (the hardcore
    /// servers' permanent death): a toggle of Options' game category (koc), kept as
    /// AccountPermanentDeathWarnings.
    /// </summary>
    public bool WarnsOnPermanentDeath(long accountId) => Warns(PermanentDeathWarnings, accountId);

    public void SetWarnsOnPermanentDeath(long accountId, bool warns) => SetWarns(PermanentDeathWarnings, accountId, warns);

    private const string ConnectionWarnings = "AccountConnectionWarnings";
    private const string AchievementWarnings = "AccountAchievementWarnings";
    private const string PermanentDeathWarnings = "AccountPermanentDeathWarnings";

    /// <summary>Whether the account is in one of the warning tables, each a set of accounts.</summary>
    private bool Warns(string table, long accountId)
    {
        if (accountId <= 0) return false;
        try
        {
            EnsureTable();
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = $"SELECT 1 FROM {table} WHERE AccountId = $a;";
            command.Parameters.AddWithValue("$a", accountId);
            return command.ExecuteScalar() != null;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Contacts] Could not read {table} of {accountId}: {ex.Message}");
            return false;
        }
    }

    private void SetWarns(string table, long accountId, bool warns)
    {
        if (accountId <= 0) return;
        try
        {
            EnsureTable();
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = warns
                ? $"INSERT OR IGNORE INTO {table} (AccountId) VALUES ($a);"
                : $"DELETE FROM {table} WHERE AccountId = $a;";
            command.Parameters.AddWithValue("$a", accountId);
            command.ExecuteNonQuery();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Contacts] Could not save {table} of {accountId}: {ex.Message}");
        }
    }

    /// <summary>The account left: the session's ignored list goes with it.</summary>
    public void ForgetSession(long accountId)
    {
        lock (_gate) _ignored.Remove(accountId);
    }

    private IReadOnlyList<long> Read(long accountId, int kind)
    {
        var found = new List<long>();
        if (accountId <= 0) return found;
        try
        {
            EnsureTable();
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT OtherId FROM AccountContacts WHERE AccountId = $a AND Kind = $k ORDER BY rowid;";
            command.Parameters.AddWithValue("$a", accountId);
            command.Parameters.AddWithValue("$k", kind);
            using var reader = command.ExecuteReader();
            while (reader.Read()) found.Add(reader.GetInt64(0));
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Contacts] Could not read the list {kind} of {accountId}: {ex.Message}");
        }
        return found;
    }

    private void EnsureTable()
    {
        if (_tableReady) return;
        lock (_gate)
        {
            if (_tableReady) return;
            using var connection = Open();
            using var create = connection.CreateCommand();
            create.CommandText = @"
                CREATE TABLE IF NOT EXISTS AccountContacts (
                    AccountId INTEGER NOT NULL,
                    OtherId   INTEGER NOT NULL,
                    Kind      INTEGER NOT NULL,
                    PRIMARY KEY (AccountId, OtherId, Kind));
                CREATE TABLE IF NOT EXISTS AccountConnectionWarnings (
                    AccountId INTEGER NOT NULL PRIMARY KEY);
                CREATE TABLE IF NOT EXISTS AccountAchievementWarnings (
                    AccountId INTEGER NOT NULL PRIMARY KEY);
                CREATE TABLE IF NOT EXISTS AccountPermanentDeathWarnings (
                    AccountId INTEGER NOT NULL PRIMARY KEY);";
            create.ExecuteNonQuery();
            _tableReady = true;
        }
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(connectionString());
        connection.Open();
        return connection;
    }
}
