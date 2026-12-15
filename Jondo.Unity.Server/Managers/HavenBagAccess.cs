using Microsoft.Data.Sqlite;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Managers;

/// <summary>Account-owned haven bag rooms and themes, shared by every character of the account.</summary>
internal static class HavenBagAccess
{
    internal const int BaseRooms = 2;
    internal const int MaximumRooms = 20;
    // The official free themes are Kerubim and Amakna; their IDs come from native theme data.
    internal static readonly IReadOnlyList<int> BaseThemes = Array.AsReadOnly(new[] { 1, 2 });

    internal static void EnsureSchema(SqliteConnection connection)
    {
        using var create = connection.CreateCommand();
        create.CommandText = """
            CREATE TABLE IF NOT EXISTS AccountHavenBagAccess(
                AccountId INTEGER PRIMARY KEY,
                Rooms INTEGER NOT NULL CHECK(Rooms >= 2 AND Rooms <= 20));
            CREATE TABLE IF NOT EXISTS AccountHavenBagThemes(
                AccountId INTEGER NOT NULL, ThemeId INTEGER NOT NULL,
                PRIMARY KEY(AccountId,ThemeId));
            """;
        create.ExecuteNonQuery();
    }

    private static SqliteCommand Command(SqliteConnection connection, SqliteTransaction? transaction,
        string sql, params (string Key, object Value)[] parameters)
    {
        var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        foreach (var (key, value) in parameters) command.Parameters.AddWithValue(key, value);
        return command;
    }

    private static bool TableExists(SqliteConnection connection, SqliteTransaction transaction, string table)
    {
        using var read = Command(connection, transaction,
            "SELECT 1 FROM sqlite_master WHERE type='table' AND name=$table;", ("$table", table));
        return read.ExecuteScalar() is not null;
    }

    /// <summary>
    /// First use imports only actual saved rooms, themes and furniture. The old global list of
    /// every theme is not an entitlement. Nothing in the character's existing decoration is deleted.
    /// </summary>
    internal static void EnsureAccount(SqliteConnection connection, SqliteTransaction transaction, long account)
    {
        if (account <= 0) throw new ShopException(401, "authentication_required");
        using (var seed = Command(connection, transaction, """
            INSERT OR IGNORE INTO AccountHavenBagAccess(AccountId,Rooms) VALUES($account,$rooms);
            """, ("$account", account), ("$rooms", BaseRooms)))
            if (seed.ExecuteNonQuery() == 0) return;
        if (TableExists(connection, transaction, "HavenBagRooms"))
        {
            using var old = Command(connection, transaction, """
                SELECT COALESCE(MAX(h.RoomId)+1,0) FROM HavenBagRooms h
                JOIN Characters c ON c.Id=h.CharacterId WHERE c.AccountId=$account AND h.RoomId>=0;
                """, ("$account", account));
            int rooms = Math.Clamp(Convert.ToInt32(old.ExecuteScalar()), BaseRooms, MaximumRooms);
            using var keep = Command(connection, transaction,
                "UPDATE AccountHavenBagAccess SET Rooms=$rooms WHERE AccountId=$account;",
                ("$rooms", rooms), ("$account", account));
            keep.ExecuteNonQuery();
        }
        foreach (string table in new[] { "HavenBag", "HavenBagRooms", "HavenBagFurniture" })
        {
            if (!TableExists(connection, transaction, table)) continue;
            using var themes = Command(connection, transaction, $"""
                INSERT OR IGNORE INTO AccountHavenBagThemes(AccountId,ThemeId)
                SELECT $account,h.ThemeId FROM {table} h
                JOIN Characters c ON c.Id=h.CharacterId WHERE c.AccountId=$account AND h.ThemeId>0;
                """, ("$account", account));
            themes.ExecuteNonQuery();
        }
    }

    private static bool OwnsTheme(SqliteConnection connection, SqliteTransaction transaction, long account, int theme)
    {
        if (BaseThemes.Contains(theme)) return true;
        using var owned = Command(connection, transaction,
            "SELECT 1 FROM AccountHavenBagThemes WHERE AccountId=$account AND ThemeId=$theme;",
            ("$account", account), ("$theme", theme));
        return owned.ExecuteScalar() is not null;
    }

    internal static void RequireThemeAvailable(SqliteConnection connection, SqliteTransaction transaction, long account, int theme)
    {
        EnsureAccount(connection, transaction, account);
        if (theme <= 0) throw new ShopException(409, "delivery_unavailable");
        if (OwnsTheme(connection, transaction, account, theme)) throw new ShopException(409, "already_owned");
    }

    internal static void GrantTheme(SqliteConnection connection, SqliteTransaction transaction, long account, int theme)
    {
        RequireThemeAvailable(connection, transaction, account, theme);
        using var grant = Command(connection, transaction,
            "INSERT INTO AccountHavenBagThemes(AccountId,ThemeId) VALUES($account,$theme);",
            ("$account", account), ("$theme", theme));
        grant.ExecuteNonQuery();
    }

    internal static void GrantRooms(SqliteConnection connection, SqliteTransaction transaction, long account, int count)
    {
        if (count <= 0 || count > MaximumRooms - BaseRooms) throw new ShopException(409, "havenbag_room_limit");
        EnsureAccount(connection, transaction, account);
        using var grant = Command(connection, transaction, """
            UPDATE AccountHavenBagAccess SET Rooms=Rooms+$count
            WHERE AccountId=$account AND Rooms <= $maximum-$count;
            """, ("$count", count), ("$account", account), ("$maximum", MaximumRooms));
        if (grant.ExecuteNonQuery() != 1) throw new ShopException(409, "havenbag_room_limit");
    }

    private static SqliteConnection Open()
    {
        var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
        connection.Open();
        EnsureSchema(connection);
        return connection;
    }

    internal static int RoomsFor(long character)
    {
        long account = DatabaseManager.AccountIdOfCharacter(character);
        if (account <= 0) return BaseRooms;
        try
        {
            using var connection = Open();
            using var transaction = connection.BeginTransaction();
            EnsureAccount(connection, transaction, account);
            using var read = Command(connection, transaction,
                "SELECT Rooms FROM AccountHavenBagAccess WHERE AccountId=$account;", ("$account", account));
            int rooms = Convert.ToInt32(read.ExecuteScalar());
            transaction.Commit();
            return Math.Clamp(rooms, BaseRooms, MaximumRooms);
        }
        catch (SqliteException) { return BaseRooms; }
    }

    internal static IReadOnlyList<int> ThemesFor(long account)
    {
        if (account <= 0) return BaseThemes.Where(Merkasako.IsTheme).ToArray();
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        EnsureAccount(connection, transaction, account);
        var themes = BaseThemes.ToHashSet();
        using (var read = Command(connection, transaction,
            "SELECT ThemeId FROM AccountHavenBagThemes WHERE AccountId=$account;", ("$account", account)))
        using (var reader = read.ExecuteReader())
            while (reader.Read()) themes.Add(reader.GetInt32(0));
        transaction.Commit();
        return themes.Where(Merkasako.IsTheme).Order().ToArray();
    }

    internal static bool OwnsTheme(long account, int theme)
    {
        if (account <= 0 || !Merkasako.IsTheme(theme)) return false;
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        EnsureAccount(connection, transaction, account);
        bool owns = OwnsTheme(connection, transaction, account, theme);
        transaction.Commit();
        return owns;
    }

    /// <summary>The native theme-unlock item (type 218 / effect 2031) and its grant commit together.</summary>
    internal static bool ConsumeThemeItem(long account, long character, long uid, int gid, int expectedQuantity, int theme)
    {
        if (account <= 0 || character <= 0 || uid <= 0 || expectedQuantity <= 0 || !Merkasako.IsTheme(theme))
            return false;
        try
        {
            using var connection = Open();
            using var transaction = connection.BeginTransaction();
            using (var owns = Command(connection, transaction,
                "SELECT 1 FROM Characters WHERE Id=$character AND AccountId=$account;",
                ("$character", character), ("$account", account)))
                if (owns.ExecuteScalar() is null) return false;
            EnsureAccount(connection, transaction, account);
            if (OwnsTheme(connection, transaction, account, theme)) return false;
            using (var debit = Command(connection, transaction, """
                UPDATE CharacterItems SET Quantity=Quantity-1
                WHERE Uid=$uid AND CharacterId=$character AND Gid=$gid AND Position=$bag AND Quantity=$expected;
                """, ("$uid", uid), ("$character", character), ("$gid", gid),
                ("$bag", Equipment.Bag), ("$expected", expectedQuantity)))
                if (debit.ExecuteNonQuery() != 1) return false;
            using (var empty = Command(connection, transaction,
                "DELETE FROM CharacterItems WHERE Uid=$uid AND CharacterId=$character AND Quantity=0;",
                ("$uid", uid), ("$character", character)))
                empty.ExecuteNonQuery();
            GrantTheme(connection, transaction, account, theme);
            transaction.Commit();
            return true;
        }
        catch (SqliteException ex)
        {
            Console.WriteLine($"[HavenBag] Theme unlock did not commit (SQLite {ex.SqliteErrorCode}).");
            return false;
        }
    }

    internal static async Task RefreshAsync(GameSession session)
    {
        await session.SendAsync(new HavenBagPackListEvent(Merkasako.InMenuOrder(ThemesFor(session.AccountId), session.State.Language)));
        await session.SendAsync(new HavenBagRoomUpdateEvent(
            HavenBagStore.RoomsOf(session.CharacterId).Select(r => new HavenBagRoomPreview(r.Theme, r.Room)).ToArray(),
            HavenBagRoomAction.HavenBagRoomDispatch));
    }
}
