using System;
using Jondo.Unity.Server.Managers;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Bots;

/// <summary>Reversible identity migrations for old Jondobot character records.</summary>
internal static class PlayerbotNameMigration
{
    /// <summary>
    /// Whether bot <paramref name="number"/> may give its character a generated name: only while
    /// the Playerbots package runs, only a character of that bot's own account, and only one
    /// still under that bot's old label (Jondobot-Aa or JondoBot-001). A person's character
    /// never matches all three.
    /// </summary>
    internal static bool MayRename(int number, long accountId, long characterId, string original, string replacement)
    {
        if (SimulatedPlayers.PlayerbotOptions == null) return false;
        if (accountId <= 0 || characterId <= 0) return false;
        if (!IsOwnOldLabel(number, original) || !IsOwnGeneratedName(number, replacement)) return false;
        return SimulatedPlayers.IsSimulated(accountId)
            && DatabaseManager.AccountIdOfCharacter(characterId) == accountId;
    }

    /// <summary>Whether a name is the label bot <paramref name="number"/> was made under.</summary>
    internal static bool IsOwnOldLabel(int number, string name)
        => number is >= 1 and <= PlayerbotIdentity.Maximum
           && (name == SimulatedPlayers.NameOf(number) || name == SimulatedPlayers.LegacyNameOf(number));

    /// <summary>Whether a name is bot <paramref name="number"/>'s generated name or one of its lettered alternatives.</summary>
    internal static bool IsOwnGeneratedName(int number, string name)
    {
        if (number is < 1 or > PlayerbotIdentity.Maximum || !CharacterNames.IsValid(name)) return false;
        string generated = PlayerbotIdentity.NameOf(number);
        return name == generated || name.StartsWith(generated + "-", StringComparison.Ordinal);
    }

    internal static bool Rename(int number, long accountId, long characterId, string original, string replacement)
    {
        if (!MayRename(number, accountId, characterId, original, replacement)) return false;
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
