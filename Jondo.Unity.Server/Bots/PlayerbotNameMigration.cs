using System;
using Jondo.Unity.Server.Managers;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Bots;

/// <summary>Reversible identity migrations for old Jondobot character records.</summary>
internal static class PlayerbotNameMigration
{
    internal static bool Rename(long characterId, string original, string replacement)
    {
        if (characterId <= 0 || !CharacterNames.IsValid(replacement)) return false;
        if (!DatabaseManager.RenameCharacter(characterId, replacement)) return false;
        try
        {
            using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE IF NOT EXISTS PlayerbotNameMigration(
                    CharacterId INTEGER PRIMARY KEY,
                    OriginalName TEXT NOT NULL,
                    DisplayName TEXT NOT NULL,
                    MigratedAtUtc TEXT NOT NULL
                );
                """;
            cmd.ExecuteNonQuery();
            cmd.CommandText = """
                INSERT INTO PlayerbotNameMigration(CharacterId,OriginalName,DisplayName,MigratedAtUtc)
                VALUES ($id,$old,$name,$utc)
                ON CONFLICT(CharacterId) DO UPDATE SET DisplayName=excluded.DisplayName,
                    MigratedAtUtc=excluded.MigratedAtUtc;
                """;
            cmd.Parameters.AddWithValue("$id", characterId);
            cmd.Parameters.AddWithValue("$old", original);
            cmd.Parameters.AddWithValue("$name", replacement);
            cmd.Parameters.AddWithValue("$utc", DateTime.UtcNow.ToString("o"));
            cmd.ExecuteNonQuery();
            return true;
        }
        catch
        {
            // An unlogged rename cannot be safely undone; restore it immediately.
            DatabaseManager.RenameCharacter(characterId, original);
            throw;
        }
    }
}
