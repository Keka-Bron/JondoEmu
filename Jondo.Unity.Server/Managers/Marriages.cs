using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Managers;

/// <summary>One row for both characters. Both consents are checked by the priest before writing.</summary>
internal static class Marriages
{
    internal const long DivorceFee = 50_000;

    internal static void Initialize(SqliteConnection world)
    {
        using var create = world.CreateCommand();
        create.CommandText = """
            CREATE TABLE IF NOT EXISTS Marriages (
                FirstId INTEGER PRIMARY KEY,
                SecondId INTEGER NOT NULL UNIQUE,
                CHECK (FirstId < SecondId)
            );
            CREATE TRIGGER IF NOT EXISTS EndMarriageOnCharacterDelete
            AFTER DELETE ON Characters
            BEGIN
                DELETE FROM Marriages WHERE FirstId = OLD.Id OR SecondId = OLD.Id;
            END;
            """;
        create.ExecuteNonQuery();
    }

    internal static long SpouseOf(long id)
    {
        if (id <= 0) return 0;
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        return SpouseOf(db, id);
    }

    internal static long SpouseOf(SqliteConnection db, long id)
    {
        using var find = db.CreateCommand();
        find.CommandText = """
            SELECT CASE WHEN FirstId = $id THEN SecondId ELSE FirstId END
            FROM Marriages WHERE FirstId = $id OR SecondId = $id;
            """;
        find.Parameters.AddWithValue("$id", id);
        return find.ExecuteScalar() is long spouse ? spouse : 0;
    }

    internal static bool Marry(SqliteConnection db, long a, long b)
    {
        if (a <= 0 || b <= 0 || a == b) return false;
        // Test both columns in the same statement as the insert. Concurrent ceremonies
        // cannot commit a character as the first spouse in one pair and second in another.
        using var insert = db.CreateCommand();
        insert.CommandText = """
            INSERT INTO Marriages (FirstId, SecondId)
            SELECT x.Id, y.Id FROM Characters x JOIN Characters y ON x.ServerId = y.ServerId
            WHERE x.Id = $first AND y.Id = $second
              AND NOT EXISTS (SELECT 1 FROM Marriages
                              WHERE FirstId IN ($first, $second) OR SecondId IN ($first, $second));
            """;
        insert.Parameters.AddWithValue("$first", System.Math.Min(a, b));
        insert.Parameters.AddWithValue("$second", System.Math.Max(a, b));
        return insert.ExecuteNonQuery() == 1;
    }

    internal static bool Divorce(SqliteConnection db, long id, long spouse, long balance)
    {
        if (balance < DivorceFee || id <= 0 || spouse <= 0) return false;
        using var transaction = db.BeginTransaction();
        using var remove = db.CreateCommand();
        remove.Transaction = transaction;
        remove.CommandText = "DELETE FROM Marriages WHERE FirstId = $first AND SecondId = $second;";
        remove.Parameters.AddWithValue("$first", System.Math.Min(id, spouse));
        remove.Parameters.AddWithValue("$second", System.Math.Max(id, spouse));
        if (remove.ExecuteNonQuery() != 1) return false;
        using var charge = db.CreateCommand();
        charge.Transaction = transaction;
        charge.CommandText = "UPDATE Characters SET Kamas = $remaining WHERE Id = $id;";
        charge.Parameters.AddWithValue("$id", id);
        charge.Parameters.AddWithValue("$remaining", balance - DivorceFee);
        if (charge.ExecuteNonQuery() != 1) return false;
        transaction.Commit();
        return true;
    }
}
