using Jondo.Unity.Protocol.Game;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Managers;

/// <summary>Each checkbox has a bit. A hidden profile may retain both tab choices.</summary>
internal static class PlayerCardPrivacy
{
    internal const int Public = 7;

    internal static void Initialize(SqliteConnection world)
    {
        using var create = world.CreateCommand();
        create.CommandText = """
            CREATE TABLE IF NOT EXISTS CharacterCardSettings (
                CharacterId INTEGER PRIMARY KEY,
                Visibility INTEGER NOT NULL CHECK(Visibility BETWEEN 0 AND 7)
            );
            """;
        create.ExecuteNonQuery();
    }

    private static int Bit(PlayerCardTab tab) => tab switch
    {
        PlayerCardTab.General => 1,
        PlayerCardTab.Equipment => 2,
        PlayerCardTab.Ranking => 4,
        _ => 0
    };

    internal static int Mask(IEnumerable<PlayerCardTab> tabs)
    {
        int mask = 0;
        foreach (var tab in tabs) mask |= Bit(tab);
        return mask;
    }

    internal static PlayerCardTab[] Tabs(int mask)
        => Enum.GetValues<PlayerCardTab>().Where(tab => (mask & Bit(tab)) != 0).ToArray();

    internal static bool Allows(int mask, long viewer, long subject, PlayerCardTab tab)
        => viewer > 0 && subject > 0 && Bit(tab) != 0
           && (viewer == subject || ((mask & 1) != 0 && (mask & Bit(tab)) != 0));

    internal static int Read(long id)
    {
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        return Read(db, id);
    }

    internal static int Read(SqliteConnection db, long id)
    {
        using var read = db.CreateCommand();
        read.CommandText = "SELECT Visibility FROM CharacterCardSettings WHERE CharacterId = $id;";
        read.Parameters.AddWithValue("$id", id);
        return read.ExecuteScalar() is long bits ? (int)bits : Public;
    }

    internal static void Save(SqliteConnection db, long id, int mask)
    {
        using var write = db.CreateCommand();
        write.CommandText = """
            INSERT INTO CharacterCardSettings (CharacterId, Visibility) VALUES ($id, $mask)
            ON CONFLICT(CharacterId) DO UPDATE SET Visibility = excluded.Visibility;
            """;
        write.Parameters.AddWithValue("$id", id);
        write.Parameters.AddWithValue("$mask", mask);
        write.ExecuteNonQuery();
    }
}
