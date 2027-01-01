using System.Text.Json;
using Jondo.Wakfu.Protocol.Messages;
using Microsoft.Data.Sqlite;

namespace Jondo.Wakfu.Server.Items;

/// <summary>The items and the purses, in the same database as the characters.</summary>
public sealed class SqliteItems : IWakfuItems
{
    /// <summary>The client gives numbers of its own to what it splits, all over this.</summary>
    private const string OwnNumbers = "Uid < 1000000000000";

    private readonly string _connection;
    private long _last;

    public SqliteItems(string connectionString)
    {
        _connection = connectionString;
        using SqliteConnection db = Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText =
            """
            CREATE TABLE IF NOT EXISTS WakfuItems (
                Uid INTEGER PRIMARY KEY,
                Owner INTEGER NOT NULL,
                Kind INTEGER NOT NULL,
                Quantity INTEGER NOT NULL,
                Bag INTEGER NOT NULL,
                Place INTEGER NOT NULL,
                Damage INTEGER NOT NULL,
                Resistance INTEGER NOT NULL,
                Sockets TEXT NOT NULL,
                Locked INTEGER NOT NULL);
            CREATE INDEX IF NOT EXISTS WakfuItemsByOwner ON WakfuItems (Owner);
            CREATE TABLE IF NOT EXISTS WakfuPurses (AccountId INTEGER PRIMARY KEY, Kamas INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS WakfuOrbs (Character INTEGER PRIMARY KEY, Orbs INTEGER NOT NULL);
            """;
        command.ExecuteNonQuery();
        foreach (string later in new[] { "Pet TEXT", "Companion INTEGER" })
        {
            command.CommandText = $"SELECT COUNT(*) FROM pragma_table_info('WakfuItems') WHERE name = '{later.Split(' ')[0]}'";
            if ((long)command.ExecuteScalar()! != 0)
                continue;
            command.CommandText = $"ALTER TABLE WakfuItems ADD COLUMN {later}";
            command.ExecuteNonQuery();
        }

        command.CommandText = $"SELECT COALESCE(MAX(Uid), 0) FROM WakfuItems WHERE {OwnNumbers}";
        _last = (long)command.ExecuteScalar()!;
    }

    public long NextUid() => Interlocked.Increment(ref _last);

    public IReadOnlyList<OwnedItem> Of(long characterId) => Read(characterId, false);

    public IReadOnlyList<OwnedItem> Waiting(long characterId) => Read(characterId, true);

    private IReadOnlyList<OwnedItem> Read(long characterId, bool pending)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = "SELECT Uid, Kind, Quantity, Bag, Place, Damage, Resistance, Sockets, Locked, Pet, Companion FROM WakfuItems WHERE Owner = $owner AND (Bag = $waiting) = $pending ORDER BY Bag, Place, Uid";
        command.Parameters.AddWithValue("$waiting", OwnedItem.Pending);
        command.Parameters.AddWithValue("$pending", pending);
        command.Parameters.AddWithValue("$owner", characterId);
        using SqliteDataReader row = command.ExecuteReader();
        List<OwnedItem> items = [];
        while (row.Read())
            items.Add(Enchanted(new OwnedItem(row.GetInt64(0), characterId, row.GetInt32(1))
            {
                Quantity = row.GetInt32(2), Bag = row.GetInt64(3), Place = row.GetInt32(4),
                Damage = row.GetInt32(5), Resistance = row.GetInt32(6), Locked = row.GetInt32(8) != 0, AccountBound = row.GetInt32(8) == 2,
                Pet = row.IsDBNull(9) ? null : JsonSerializer.Deserialize<PetSheet>(row.GetString(9)),
                Companion = row.IsDBNull(10) ? null : row.GetInt64(10),
            }, row.GetString(7)));
        return items;
    }

    public void Save(IEnumerable<OwnedItem> changed, IEnumerable<long> gone)
    {
        using SqliteConnection db = Open();
        using SqliteTransaction all = db.BeginTransaction();
        Save(db, all, changed, gone);
        all.Commit();
    }

    private static void Save(SqliteConnection db, SqliteTransaction all, IEnumerable<OwnedItem> changed, IEnumerable<long> gone)
    {
        foreach (long uid in gone)
            Run(db, all, "DELETE FROM WakfuItems WHERE Uid = $uid", ("$uid", uid));
        foreach (OwnedItem item in changed)
            Run(db, all,
                "INSERT OR REPLACE INTO WakfuItems VALUES ($uid, $owner, $kind, $quantity, $bag, $place, $damage, $resistance, $sockets, $locked, $pet, $companion)",
                ("$uid", item.Uid), ("$owner", item.Owner), ("$kind", item.Kind), ("$quantity", item.Quantity), ("$bag", item.Bag),
                ("$place", item.Place), ("$damage", item.Damage), ("$resistance", item.Resistance),
                ("$sockets", TextOf(item)), ("$locked", item.LockCode),
                ("$pet", item.Pet is null ? DBNull.Value : JsonSerializer.Serialize(item.Pet)), ("$companion", item.Companion is { } experience ? experience : DBNull.Value));
    }

    public bool Exchange(long first, long second, long offered, long returned,
        IReadOnlyList<OwnedItem> before, IReadOnlyList<OwnedItem> after)
    {
        if (first == second || offered < 0 || returned < 0)
            return false;
        using var db = Open();
        using var transaction = db.BeginTransaction();
        if (!Move(db, transaction, first, offered, returned) || !Move(db, transaction, second, returned, offered)
            || !Replace(db, transaction, before, after))
            return false;
        transaction.Commit();
        return true;
    }

    internal static bool Move(SqliteConnection db, SqliteTransaction transaction, long account, long debit, long credit)
    {
        if (debit < 0 || credit < 0)
            return false;
        if (debit == 0 && credit == 0)
            return true;
        Run(db, transaction, "INSERT OR IGNORE INTO WakfuPurses VALUES ($account, 0)", ("$account", account));
        return Run(db, transaction, """
            UPDATE WakfuPurses SET Kamas = Kamas - $debit + $credit
            WHERE AccountId = $account AND Kamas >= $debit AND Kamas - $debit <= $limit
            """, ("$account", account), ("$debit", debit), ("$credit", credit), ("$limit", long.MaxValue - credit)) == 1;
    }

    public bool Replace(IReadOnlyList<OwnedItem> before, IReadOnlyList<OwnedItem> after, long account = 0, long debit = 0, long credit = 0, long payer = 0, long orbs = 0)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction();
        if ((account == 0 && (debit != 0 || credit != 0)) || !Move(db, transaction, account, debit, credit) || orbs < 0 || !AddOrbs(db, transaction, payer, -orbs)
            || !Replace(db, transaction, before, after))
            return false;
        transaction.Commit();
        return true;
    }

    internal static bool Replace(SqliteConnection db, SqliteTransaction transaction,
        IReadOnlyList<OwnedItem> before, IReadOnlyList<OwnedItem> after)
    {
        // Compare the entire offered item, including changes made without moving a stack.
        foreach (var old in before)
            if (Run(db, transaction, """
                DELETE FROM WakfuItems WHERE Uid = $uid AND Owner = $owner AND Kind = $kind
                    AND Quantity = $quantity AND Bag = $bag AND Place = $place AND Locked = $locked
                    AND Damage = $damage AND Resistance = $resistance AND Sockets = $sockets
                    AND Pet IS $pet AND Companion IS $companion
                """, ("$uid", old.Uid), ("$owner", old.Owner), ("$kind", old.Kind), ("$quantity", old.Quantity),
                ("$bag", old.Bag), ("$place", old.Place), ("$locked", old.LockCode), ("$damage", old.Damage),
                ("$resistance", old.Resistance), ("$sockets", TextOf(old)),
                ("$pet", old.Pet is null ? DBNull.Value : JsonSerializer.Serialize(old.Pet)),
                ("$companion", old.Companion is { } xp ? xp : DBNull.Value)) != 1)
                return false;
        using var exists = db.CreateCommand();
        exists.Transaction = transaction;
        exists.CommandText = "SELECT 1 FROM WakfuItems WHERE Uid = $uid";
        var key = exists.Parameters.Add("$uid", SqliteType.Integer);
        HashSet<long> ids = [];
        foreach (var item in after)
        {
            key.Value = item.Uid;
            if (item.Quantity <= 0 || !ids.Add(item.Uid) || exists.ExecuteScalar() != null)
                return false;
        }
        Save(db, transaction, after, []);
        return true;
    }

    public long Kamas(long accountId)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = "SELECT Kamas FROM WakfuPurses WHERE AccountId = $account";
        command.Parameters.AddWithValue("$account", accountId);
        return command.ExecuteScalar() is long kamas ? kamas : 0;
    }

    public long? Pay(long accountId, long amount)
    {
        using SqliteConnection db = Open();
        using SqliteTransaction all = db.BeginTransaction();
        if (amount == long.MinValue || !Move(db, all, accountId, Math.Max(0, -amount), Math.Max(0, amount)))
            return null;
        all.Commit();
        return Kamas(accountId);
    }

    public long Orbs(long characterId)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = "SELECT Orbs FROM WakfuOrbs WHERE Character = $character";
        command.Parameters.AddWithValue("$character", characterId);
        return command.ExecuteScalar() is long orbs ? orbs : 0;
    }

    public long? PayOrbs(long characterId, long amount)
    {
        using SqliteConnection db = Open();
        using SqliteTransaction all = db.BeginTransaction();
        if (!AddOrbs(db, all, characterId, amount))
            return null;
        all.Commit();
        return Orbs(characterId);
    }

    /// <returns>False, and nothing done, when it would have less than none, or more than can be counted.</returns>
    private static bool AddOrbs(SqliteConnection db, SqliteTransaction within, long character, long amount)
    {
        if (amount == 0)
            return true;
        if (amount == long.MinValue)
            return false;
        Run(db, within, "INSERT OR IGNORE INTO WakfuOrbs VALUES ($character, 0)", ("$character", character));
        return Run(db, within, "UPDATE WakfuOrbs SET Orbs = Orbs + $amount WHERE Character = $character AND Orbs >= $least AND Orbs <= $most",
            ("$character", character), ("$amount", amount), ("$least", Math.Max(0, -amount)), ("$most", long.MaxValue - Math.Max(0, amount))) == 1;
    }

    public (bool Any, bool InChest) GatherOrbs(long accountId, long comes, IReadOnlyList<long> characters, int kind)
    {
        using SqliteConnection db = Open();
        using SqliteTransaction all = db.BeginTransaction();
        (bool any, bool inChest) = (false, false);
        foreach (long owner in characters.Append(-accountId).Distinct())
        {
            using SqliteCommand command = db.CreateCommand();
            command.Transaction = all;
            command.CommandText = "SELECT COALESCE(SUM(Quantity), 0) FROM WakfuItems WHERE Owner = $owner AND Kind = $kind";
            command.Parameters.AddWithValue("$owner", owner);
            command.Parameters.AddWithValue("$kind", kind);
            if (command.ExecuteScalar() is not (long and > 0 and var orbs))
                continue;
            if (!AddOrbs(db, all, owner < 0 ? comes : owner, orbs))
                return (false, false);
            Run(db, all, "DELETE FROM WakfuItems WHERE Owner = $owner AND Kind = $kind", ("$owner", owner), ("$kind", kind));
            (any, inChest) = (true, inChest || owner < 0);
        }

        all.Commit();
        return (any, inChest);
    }

    /// <summary>The sockets, and after them the sublimations, the charges and the looks of another if it has any.</summary>
    private static string TextOf(OwnedItem item)
    {
        string sockets = string.Join(',', item.Sockets.Select(socket => $"{socket.Colour}:{socket.Rune}:{socket.Shards}"));
        return (item.Sublimation, item.SpecialSublimation, item.Charges, item.Look) == (0, 0, 0, 0) ? sockets : $"{sockets};{item.Sublimation}:{item.SpecialSublimation}:{item.Charges}:{item.Look}";
    }

    private static OwnedItem Enchanted(OwnedItem item, string text)
    {
        string[] parts = text.Split(';');
        item = item with { Sockets = SocketsIn(parts[0]) };
        if (parts.Length < 2)
            return item;
        int[] more = [.. parts[1].Split(':').Select(int.Parse)];
        return item with { Sublimation = more[0], SpecialSublimation = more[1], Charges = more[2], Look = more.ElementAtOrDefault(3) };
    }

    private static Socket[] SocketsIn(string text) =>
        [.. text.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(each => each.Split(':')).Select(each => new Socket(int.Parse(each[0]), int.Parse(each[1]), int.Parse(each[2])))];

    private static int Run(SqliteConnection db, SqliteTransaction within, string text, params (string Name, object Value)[] values)
    {
        using SqliteCommand command = db.CreateCommand();
        command.Transaction = within;
        command.CommandText = text;
        foreach (var (name, value) in values)
            command.Parameters.AddWithValue(name, value);
        return command.ExecuteNonQuery();
    }

    private SqliteConnection Open()
    {
        SqliteConnection db = WakfuDatabase.Open(_connection);
        return db;
    }
}
