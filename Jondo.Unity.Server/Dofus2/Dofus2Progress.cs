using System.Collections.Concurrent;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// What a 2.x character has earned: experience, kamas, the points still to spend and where the others went, and
/// the level of each spell. Kept in world.db (Dofus2Progress), apart from the 3.x characters' own records; the
/// level itself is the character's, in the shared characters table.
/// </summary>
internal sealed class Dofus2Progress
{
    public long CharacterId { get; init; }
    public long Experience { get; set; }
    public long Kamas { get; set; }
    public int StatsPoints { get; set; }
    public int SpellsPoints { get; set; }
    // The base characteristics bought with points; fields so a boost can work on any of them by reference.
    private int _vitality, _wisdom, _strength, _intelligence, _chance, _agility;
    public int Vitality { get => _vitality; set => _vitality = value; }
    public int Wisdom { get => _wisdom; set => _wisdom = value; }
    public int Strength { get => _strength; set => _strength = value; }
    public int Intelligence { get => _intelligence; set => _intelligence = value; }
    public int Chance { get => _chance; set => _chance = value; }
    public int Agility { get => _agility; set => _agility = value; }
    public ref int VitalityRef => ref _vitality;
    public ref int WisdomRef => ref _wisdom;
    public ref int StrengthRef => ref _strength;
    public ref int IntelligenceRef => ref _intelligence;
    public ref int ChanceRef => ref _chance;
    public ref int AgilityRef => ref _agility;

    /// <summary>Spell id to its level, for the spells raised above level 1.</summary>
    public Dictionary<int, int> SpellLevels { get; } = [];

    public int SpellLevel(int spellId) => SpellLevels.GetValueOrDefault(spellId, 1);

    private static readonly ConcurrentDictionary<long, Dofus2Progress> Cache = new();
    private static readonly object Gate = new();
    private static bool _tableReady;

    private static SqliteConnection Open()
    {
        var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
        connection.Open();
        if (!_tableReady)
        {
            using var create = connection.CreateCommand();
            create.CommandText = "CREATE TABLE IF NOT EXISTS Dofus2Progress (" +
                                 "CharacterId INTEGER PRIMARY KEY, Experience INTEGER NOT NULL DEFAULT 0, " +
                                 "Kamas INTEGER NOT NULL DEFAULT 0, StatsPoints INTEGER NOT NULL DEFAULT 0, " +
                                 "SpellsPoints INTEGER NOT NULL DEFAULT 0, Vitality INTEGER NOT NULL DEFAULT 0, " +
                                 "Wisdom INTEGER NOT NULL DEFAULT 0, Strength INTEGER NOT NULL DEFAULT 0, " +
                                 "Intelligence INTEGER NOT NULL DEFAULT 0, Chance INTEGER NOT NULL DEFAULT 0, " +
                                 "Agility INTEGER NOT NULL DEFAULT 0, Spells TEXT NOT NULL DEFAULT '');";
            create.ExecuteNonQuery();
            _tableReady = true;
        }
        return connection;
    }

    /// <summary>
    /// A character's progress. A character with no row yet starts at its level's experience floor with the points
    /// the levels it already has would have given (5 characteristic and 1 spell point per level after the first).
    /// </summary>
    public static Dofus2Progress Of(DbCharacter character)
    {
        if (Cache.TryGetValue(character.Id, out var known)) return known;
        lock (Gate)
        {
            using var connection = Open();
            using var select = connection.CreateCommand();
            select.CommandText = "SELECT Experience, Kamas, StatsPoints, SpellsPoints, Vitality, Wisdom, Strength, " +
                                 "Intelligence, Chance, Agility, Spells FROM Dofus2Progress WHERE CharacterId = $id;";
            select.Parameters.AddWithValue("$id", character.Id);
            using var reader = select.ExecuteReader();
            Dofus2Progress progress;
            if (reader.Read())
            {
                progress = new Dofus2Progress
                {
                    CharacterId = character.Id,
                    Experience = reader.GetInt64(0), Kamas = reader.GetInt64(1),
                    StatsPoints = reader.GetInt32(2), SpellsPoints = reader.GetInt32(3),
                    Vitality = reader.GetInt32(4), Wisdom = reader.GetInt32(5), Strength = reader.GetInt32(6),
                    Intelligence = reader.GetInt32(7), Chance = reader.GetInt32(8), Agility = reader.GetInt32(9),
                };
                foreach (var pair in reader.GetString(10).Split(',', StringSplitOptions.RemoveEmptyEntries))
                {
                    var parts = pair.Split(':');
                    if (parts.Length == 2 && int.TryParse(parts[0], out var id) && int.TryParse(parts[1], out var level))
                        progress.SpellLevels[id] = level;
                }
            }
            else
            {
                int level = Math.Max(1, character.Level);
                progress = new Dofus2Progress
                {
                    CharacterId = character.Id,
                    Experience = Dofus2Experience.Floor(level),
                    StatsPoints = 5 * (level - 1),
                    SpellsPoints = level - 1,
                };
            }
            Cache[character.Id] = progress;
            return progress;
        }
    }

    public void Save()
    {
        lock (Gate)
        {
            using var connection = Open();
            using var upsert = connection.CreateCommand();
            upsert.CommandText =
                "INSERT INTO Dofus2Progress (CharacterId, Experience, Kamas, StatsPoints, SpellsPoints, Vitality, Wisdom, " +
                "Strength, Intelligence, Chance, Agility, Spells) VALUES ($id, $xp, $kamas, $stats, $spells, $vit, $wis, " +
                "$str, $int, $cha, $agi, $list) ON CONFLICT(CharacterId) DO UPDATE SET Experience = $xp, Kamas = $kamas, " +
                "StatsPoints = $stats, SpellsPoints = $spells, Vitality = $vit, Wisdom = $wis, Strength = $str, " +
                "Intelligence = $int, Chance = $cha, Agility = $agi, Spells = $list;";
            upsert.Parameters.AddWithValue("$id", CharacterId);
            upsert.Parameters.AddWithValue("$xp", Experience);
            upsert.Parameters.AddWithValue("$kamas", Kamas);
            upsert.Parameters.AddWithValue("$stats", StatsPoints);
            upsert.Parameters.AddWithValue("$spells", SpellsPoints);
            upsert.Parameters.AddWithValue("$vit", Vitality);
            upsert.Parameters.AddWithValue("$wis", Wisdom);
            upsert.Parameters.AddWithValue("$str", Strength);
            upsert.Parameters.AddWithValue("$int", Intelligence);
            upsert.Parameters.AddWithValue("$cha", Chance);
            upsert.Parameters.AddWithValue("$agi", Agility);
            upsert.Parameters.AddWithValue("$list", string.Join(',', SpellLevels.Select(p => $"{p.Key}:{p.Value}")));
            upsert.ExecuteNonQuery();
        }
    }

    /// <summary>Forgets a deleted character's progress.</summary>
    public static void Delete(long characterId)
    {
        Cache.TryRemove(characterId, out _);
        lock (Gate)
        {
            using var connection = Open();
            using var delete = connection.CreateCommand();
            delete.CommandText = "DELETE FROM Dofus2Progress WHERE CharacterId = $id;";
            delete.Parameters.AddWithValue("$id", characterId);
            delete.ExecuteNonQuery();
        }
    }
}

/// <summary>The 2.x levels: 1 to 200 on the experience curve of the client's own table.</summary>
internal static class Dofus2Experience
{
    public const int MaxLevel = 200;

    public static long Floor(int level) => ExperienceTable.LevelFloor(Math.Clamp(level, 1, MaxLevel));

    /// <summary>The experience the next level starts at; at level 200, that level's own floor.</summary>
    public static long NextFloor(int level) => level >= MaxLevel ? Floor(MaxLevel) : Floor(level + 1);

    public static int LevelFor(long experience)
    {
        int level = 1;
        while (level < MaxLevel && experience >= Floor(level + 1)) level++;
        return level;
    }
}
