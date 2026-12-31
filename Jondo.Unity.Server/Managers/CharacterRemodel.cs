using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Database;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Managers;

/// <summary>A consumed service potion leaves one durable change for the character's next connection.</summary>
public static class CharacterRemodel
{
    // Keep the existing persisted name/sex ordinals.
    public enum Change { None = 0, Name = 1, Sex = 2, Class = 3 }

    // ecw::vtk in the native 3.6.10.11 client translates these bit masks into its creation fields.
    internal const int NameMask = 1, ColorsMask = 2, HeadMask = 4, ClassMask = 8, SexMask = 16;

    public static Change PendingOf(long characterId)
    {
        if (characterId <= 0) return Change.None;
        try
        {
            using var connection = Open();
            EnsureTable(connection);
            return PendingOf(connection, null, characterId);
        }
        catch (SqliteException) { return Change.None; }
    }

    internal static bool NeedsSelection(long characterId)
        => PendingOf(characterId) is Change.Name or Change.Sex or Change.Class;

    /// <summary>The native selection screen, never a request-supplied mask, owns the allowed fields.</summary>
    internal static CharacterRemodelingInformation? SelectionFor(DbCharacter character)
    {
        Change change = PendingOf(character.Id);
        if (change is not (Change.Name or Change.Sex or Change.Class)) return null;
        int required = change switch { Change.Name => NameMask, Change.Class => ClassMask, _ => SexMask };
        // A rename uses the same native editor but grants no appearance or class changes.
        int allowed = change == Change.Name ? NameMask : NameMask | ColorsMask | HeadMask | SexMask;
        if (change == Change.Class) allowed |= ClassMask;
        var colors = character.Colors.ToIndexed(BreedLookCatalog.Get(character.Breed, character.Sex)?.Colors)
            .Select(value => checked((int)value)).ToArray();
        return new(character.Name, character.HeadId, colors, new(required, allowed),
            BodyTable.BaseOf(character.Breed, character.Sex),
            character.Sex == 1 ? Gender.Female : Gender.Male, character.Breed);
    }

    /// <summary>
    /// Ownership, the current potion tier, its consumption and the pending service commit together.
    /// A stale bag, a duplicate use or a failed write cannot create a free service or spend twice.
    /// </summary>
    internal static bool RequestAndSpend(long accountId, long characterId, long itemUid, int template,
        Change change, int maximumLevel = 0)
    {
        if (accountId <= 0 || characterId <= 0 || itemUid <= 0 || template <= 0
            || change is not (Change.Name or Change.Sex or Change.Class)) return false;
        try
        {
            using var connection = Open();
            EnsureTable(connection);
            using var transaction = connection.BeginTransaction();
            using var owned = connection.CreateCommand();
            owned.Transaction = transaction;
            owned.CommandText = """
                SELECT COUNT(*) FROM Characters c JOIN CharacterItems i ON i.CharacterId = c.Id
                WHERE c.Id = $c AND c.AccountId = $a AND i.Uid = $u AND i.Gid = $g
                  AND i.Quantity >= 1 AND ($level = 0 OR c.Level <= $level);
                """;
            owned.Parameters.AddWithValue("$c", characterId);
            owned.Parameters.AddWithValue("$a", accountId);
            owned.Parameters.AddWithValue("$u", itemUid);
            owned.Parameters.AddWithValue("$g", template);
            owned.Parameters.AddWithValue("$level", maximumLevel);
            if (Convert.ToInt64(owned.ExecuteScalar()) != 1) return false;

            using var pending = connection.CreateCommand();
            pending.Transaction = transaction;
            pending.CommandText = "INSERT OR IGNORE INTO CharacterPendingChanges(CharacterId, Change) VALUES($c, $k);";
            pending.Parameters.AddWithValue("$c", characterId);
            pending.Parameters.AddWithValue("$k", (int)change);
            if (pending.ExecuteNonQuery() != 1) return false;

            using var spend = connection.CreateCommand();
            spend.Transaction = transaction;
            spend.CommandText = """
                UPDATE CharacterItems SET Quantity = Quantity - 1
                WHERE CharacterId = $c AND Uid = $u AND Gid = $g AND Quantity > 1;
                """;
            spend.Parameters.AddWithValue("$c", characterId);
            spend.Parameters.AddWithValue("$u", itemUid);
            spend.Parameters.AddWithValue("$g", template);
            if (spend.ExecuteNonQuery() != 1)
            {
                spend.CommandText = "DELETE FROM CharacterItems WHERE CharacterId=$c AND Uid=$u AND Gid=$g AND Quantity=1;";
                if (spend.ExecuteNonQuery() != 1) return false;
            }
            transaction.Commit();
            return true;
        }
        catch (SqliteException exception)
        {
            Console.WriteLine($"[Remodel] Could not consume service potion: {exception.Message}");
            return false;
        }
    }

    /// <summary>
    /// Applies a purchased name, class or sex service to an account-owned, offline character.
    /// The entry backend checks live sessions/fights before calling this storage transaction.
    /// </summary>
    internal static bool Apply(long accountId, int serverId, long characterId, CharacterRemodelingInformation model)
    {
        if (accountId <= 0 || characterId <= 0) return false;
        var character = DatabaseManager.GetCharacterById(characterId);
        if (character == null || character.AccountId != accountId || character.ServerId != serverId) return false;
        Change change = PendingOf(characterId);
        if (change == Change.Name) return ApplyName(accountId, serverId, character, model.Name);
        if (change is not (Change.Sex or Change.Class)) return false;
        int sex = model.Gender switch { Gender.Male => 0, Gender.Female => 1, _ => -1 };
        int breed = model.BreedId;
        // Match native data, not a numeric range: 19 is the common-spell bucket and
        // Forgelance is 20. A class absent from this client's looks/spells cannot be selected.
        if (sex < 0 || BreedLookCatalog.Get(breed, sex) == null || !SpellTable.ClassBreeds.Contains(breed)) return false;
        if (change == Change.Class ? breed == character.Breed
            : breed != character.Breed || sex == character.Sex) return false;
        string name = model.Name.Trim();
        if (name != character.Name && !CharacterNames.IsValid(name)) return false;
        if (!HeadTable.OfferedFreely(model.Head, breed, sex)
            && !(HeadTable.Fits(model.Head, breed, sex) && AppearanceUnlocks.Has(accountId, AppearanceUnlocks.Kind.Head, model.Head)))
            return false;
        if (model.BodyId != 0 && !BodyTable.OfferedFreely(model.BodyId, breed, sex)
            && !(BodyTable.SkinFor(model.BodyId, breed, sex) > 0
                && AppearanceUnlocks.Has(accountId, AppearanceUnlocks.Kind.Body, model.BodyId))) return false;
        CharacterColors colors;
        try
        {
            // The native selection-remodel request sends indexed RGB values, unlike creation.
            colors = CharacterColors.FromIndexed(model.Colors.Select(value => (long)value).ToArray());
        }
        catch (ArgumentException) { return false; }
        catch (OverflowException) { return false; }

        // The committed world seed can predate BodyId. Use the appearance subsystem's
        // migration before the atomic character update, just as server startup does.
        Wardrobe.Initialize();
        try
        {
            using var connection = Open();
            EnsureTable(connection);
            using var transaction = connection.BeginTransaction();
            if (PendingOf(connection, transaction, characterId) != change) return false;
            using var update = connection.CreateCommand();
            update.Transaction = transaction;
            update.CommandText = $"""
                UPDATE Characters SET Name=$name, Breed=$breed, Sex=$sex, HeadId=$head,
                    Color1=$c1, Color2=$c2, Color3=$c3, Color4=$c4, Color5=$c5, Color6=$c6
                WHERE Id=$id AND AccountId=$account AND ServerId=$server
                    AND Breed=$oldBreed AND Sex=$oldSex AND Level=$oldLevel
                    AND NOT EXISTS (SELECT 1 FROM Characters WHERE {NameFunctions.Alike} AND Id<>$id);
                """;
            update.Parameters.AddWithValue("$id", characterId);
            update.Parameters.AddWithValue("$account", accountId);
            update.Parameters.AddWithValue("$server", serverId);
            update.Parameters.AddWithValue("$name", name);
            update.Parameters.AddWithValue("$breed", breed);
            update.Parameters.AddWithValue("$sex", sex);
            update.Parameters.AddWithValue("$head", model.Head);
            update.Parameters.AddWithValue("$oldBreed", character.Breed);
            update.Parameters.AddWithValue("$oldSex", character.Sex);
            update.Parameters.AddWithValue("$oldLevel", character.Level);
            for (int slot = 1; slot <= 6; slot++)
                update.Parameters.AddWithValue("$c" + slot, (object?)colors[slot] ?? DBNull.Value);
            if (update.ExecuteNonQuery() != 1) return false;

            if (change == Change.Class)
            {
                using var stats = connection.CreateCommand();
                stats.Transaction = transaction;
                stats.CommandText = """
                    UPDATE Characters SET RemainingPoints=$points,
                        Vitality=0, Wisdom=0, Strength=0, Intelligence=0, Chance=0, Agility=0 WHERE Id=$id;
                    """;
                stats.Parameters.AddWithValue("$id", characterId);
                stats.Parameters.AddWithValue("$points", CharacteristicRules.TotalCapitalForLevel(character.Level));
                stats.ExecuteNonQuery();
                foreach (string table in new[] { "CharacterSpellChoices", "CharacterSpellBar", "CharacterSpellBarLevel" })
                    DeleteIfPresent(connection, transaction, table, characterId);
                // The new class starts placement again in every mode. BestLeague, the
                // season identifier and the win counters belong to the character.
                if (HasTable(connection, transaction, "KoliseoRatings"))
                {
                    using var placement = connection.CreateCommand();
                    placement.Transaction = transaction;
                    placement.CommandText = """
                        UPDATE KoliseoRatings SET Rating=$rating, League=$none, PlacementLeft=$placements
                        WHERE CharacterId=$id;
                        """;
                    placement.Parameters.AddWithValue("$rating", KoliseoLadder.StartingRating(character.Level));
                    placement.Parameters.AddWithValue("$none", KoliseoLeagues.None);
                    placement.Parameters.AddWithValue("$placements", KoliseoLadder.PlacementFights);
                    placement.Parameters.AddWithValue("$id", characterId);
                    placement.ExecuteNonQuery();
                }
                // Keep saved builds and their equipment; a former class's spell layout is obsolete.
                if (HasTable(connection, transaction, "CharacterPresets"))
                {
                    using var presets = connection.CreateCommand();
                    presets.Transaction = transaction;
                    presets.CommandText = """
                        UPDATE CharacterPresets SET Data=json_set(Data, '$.Spells', json('{}'))
                        WHERE CharacterId=$id AND json_valid(Data);
                        """;
                    presets.Parameters.AddWithValue("$id", characterId);
                    presets.ExecuteNonQuery();
                }
            }

            // Reset the active body only. Account unlocks, outfits and additional palettes survive.
            if (HasTable(connection, transaction, "CharacterWardrobe"))
            {
                using var body = connection.CreateCommand();
                body.Transaction = transaction;
                body.CommandText = "INSERT INTO CharacterWardrobe(CharacterId, BodyId) VALUES($id, $body) " +
                    "ON CONFLICT(CharacterId) DO UPDATE SET BodyId=excluded.BodyId;";
                body.Parameters.AddWithValue("$id", characterId);
                body.Parameters.AddWithValue("$body", model.BodyId);
                body.ExecuteNonQuery();
            }
            DeleteIfPresent(connection, transaction, "CharacterPendingChanges", characterId);
            transaction.Commit();
            if (change == Change.Class) CharacterPresets.DiscardAll(characterId);
            return true;
        }
        catch (SqliteException exception)
        {
            Console.WriteLine($"[Remodel] Could not apply service: {exception.Message}");
            return false;
        }
    }

    private static bool ApplyName(long accountId, int serverId, DbCharacter character, string? requestedName)
    {
        string? name = requestedName?.Trim();
        if (!CharacterNames.IsValid(name) || name == character.Name) return false;
        try
        {
            using var connection = Open();
            EnsureTable(connection);
            using var transaction = connection.BeginTransaction();
            if (PendingOf(connection, transaction, character.Id) != Change.Name) return false;
            using var update = connection.CreateCommand();
            update.Transaction = transaction;
            // Unallowed model fields are deliberately ignored. Even a forged remodel mask
            // cannot change this character's appearance, class, progression or saved builds.
            update.CommandText = $"""
                UPDATE Characters SET Name=$name
                WHERE Id=$id AND AccountId=$account AND ServerId=$server AND Name=$oldName
                    AND NOT EXISTS (SELECT 1 FROM Characters WHERE {NameFunctions.Alike} AND Id<>$id);
                """;
            update.Parameters.AddWithValue("$id", character.Id);
            update.Parameters.AddWithValue("$account", accountId);
            update.Parameters.AddWithValue("$server", serverId);
            update.Parameters.AddWithValue("$oldName", character.Name);
            update.Parameters.AddWithValue("$name", name!);
            if (update.ExecuteNonQuery() != 1) return false;
            DeleteIfPresent(connection, transaction, "CharacterPendingChanges", character.Id);
            transaction.Commit();
            return true;
        }
        catch (SqliteException exception)
        {
            Console.WriteLine($"[Remodel] Could not apply name service: {exception.Message}");
            return false;
        }
    }

    public static void Clear(long characterId)
    {
        using var connection = Open();
        EnsureTable(connection);
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM CharacterPendingChanges WHERE CharacterId=$c;";
        command.Parameters.AddWithValue("$c", characterId);
        command.ExecuteNonQuery();
    }

    private static Change PendingOf(SqliteConnection connection, SqliteTransaction? transaction, long characterId)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT Change FROM CharacterPendingChanges WHERE CharacterId=$c;";
        command.Parameters.AddWithValue("$c", characterId);
        return command.ExecuteScalar() is long value ? (Change)value : Change.None;
    }

    private static bool HasTable(SqliteConnection connection, SqliteTransaction transaction, string table)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT 1 FROM sqlite_master WHERE type='table' AND name=$table;";
        command.Parameters.AddWithValue("$table", table);
        return command.ExecuteScalar() != null;
    }

    private static void DeleteIfPresent(SqliteConnection connection, SqliteTransaction transaction, string table, long characterId)
    {
        if (!HasTable(connection, transaction, table)) return;
        // All table names are constants above, never client input.
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"DELETE FROM {table} WHERE CharacterId=$id;";
        command.Parameters.AddWithValue("$id", characterId);
        command.ExecuteNonQuery();
    }

    private static void EnsureTable(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "CREATE TABLE IF NOT EXISTS CharacterPendingChanges(CharacterId INTEGER PRIMARY KEY, Change INTEGER NOT NULL);";
        command.ExecuteNonQuery();
    }

    private static SqliteConnection Open()
    {
        var connection = new SqliteConnection(DatabaseManager.WorldConnectionString).WithNames();
        connection.Open();
        return connection;
    }
}
