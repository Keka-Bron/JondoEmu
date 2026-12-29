using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Managers;

/// <summary>
/// Static definitions for the current world. Spawning loads them before it reserves
/// any monsters; standalone consumers can also run without spawning the world.
/// No document, placement, fight sheet or rolled loot is shared with callers.
/// </summary>
internal sealed class MonsterCatalogue
{
    private static readonly object Gate = new();
    private static volatile MonsterCatalogue? _current;
    private readonly Dictionary<int, MonsterTemplate> _byId = new();
    private readonly Dictionary<int, RareMonsterPool.SpawnTemplate> _spawns = new();

    internal IEnumerable<MonsterTemplate> All => _byId.Values;
    internal MonsterTemplate? Find(int id) => _byId.GetValueOrDefault(id);
    internal IReadOnlyDictionary<int, RareMonsterPool.SpawnTemplate> Spawns => _spawns;

    internal static MonsterCatalogue Current
    {
        get
        {
            if (_current is { } loaded) return loaded;
            lock (Gate)
            {
                if (_current != null) return _current;
                try
                {
                    using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
                    connection.Open();
                    return _current = Read(connection);
                }
                catch (SqliteException)
                {
                    // Standalone queries can precede installation of the world. Do not
                    // publish an empty snapshot on failure; a later load can retry.
                    return new MonsterCatalogue();
                }
            }
        }
    }

    internal static MonsterCatalogue Load(SqliteConnection connection)
    {
        lock (Gate) return _current = Read(connection);
    }

    /// <summary>Forgets the definitions: the next reader takes them from the world again (".reload").</summary>
    internal static void Forget()
    {
        lock (Gate) _current = null;
    }

    internal static MonsterCatalogue Read(SqliteConnection connection)
    {
        var catalogue = new MonsterCatalogue();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, NameId, Look, Data FROM MonsterTemplates ORDER BY Id;";
        using var reader = command.ExecuteReader();
        // SQLite stays on the loading thread. Decode a bounded batch at a time,
        // then index in id order (important for MonsterWithSpells and spawns).
        var rows = new (int Id, int Name, string Look, byte[]? Data)[512];
        var templates = new MonsterTemplate?[rows.Length];
        var options = new ParallelOptions { MaxDegreeOfParallelism = Math.Min(4, Environment.ProcessorCount) };
        int count;
        do
        {
            count = 0;
            while (count < rows.Length && reader.Read())
            {
                if (reader.IsDBNull(0)) continue;
                rows[count++] = (reader.GetInt32(0), reader.IsDBNull(1) ? 0 : reader.GetInt32(1),
                    reader.IsDBNull(2) ? "" : reader.GetString(2), reader.IsDBNull(3) ? null : reader.GetFieldValue<byte[]>(3));
            }
            Parallel.For(0, count, options, i =>
            {
                var (id, name, look, data) = rows[i];
                templates[i] = MonsterTemplate.Read(id, name, look, data);
            });
            for (int i = 0; i < count; i++)
            {
                if (templates[i] is not { } template) continue;
                catalogue._byId[template.Id] = template;
                if (rows[i].Data != null) catalogue._spawns[template.Id] = template.Spawn;
            }
        } while (count == rows.Length);
        return catalogue;
    }
}

internal sealed class MonsterTemplate(int id, int nameId, string look)
{
    internal int Id { get; } = id;
    internal int NameId { get; } = nameId;
    internal string Look { get; } = look;
    internal long Flags { get; private init; }
    internal int Race { get; private init; }
    internal RareMonsterPool.SpawnTemplate Spawn { get; private init; }
    internal int SummonCost { get; private init; } = 1;
    internal MonsterAggression.Profile Aggression { get; private init; }
    internal IReadOnlyDictionary<int, double> Ratios { get; private init; } = FrozenDictionary<int, double>.Empty;
    internal ImmutableArray<Grade> Grades { get; private init; } = [];
    internal ImmutableArray<Spell> Spells { get; private init; } = [];
    internal ImmutableArray<Drop> Drops { get; private init; } = [];
    internal ImmutableArray<GlobalDrop> GlobalDrops { get; private init; } = [];
    internal ImmutableArray<(int ObjectId, string Criterion)> Souls { get; private init; } = [];

    internal bool HasSpell(int spellId)
    {
        foreach (var spell in Spells)
            if (spell.Id == spellId) return true;
        return false;
    }

    internal static MonsterTemplate? Read(int id, int nameId, string look, byte[]? data)
    {
        if (data == null) return new(id, nameId, look);
        try
        {
            using var doc = JsonDocument.Parse(data);
            return doc.RootElement.ValueKind == JsonValueKind.Object ? Project(id, nameId, look, doc.RootElement) : null;
        }
        catch (JsonException) { return null; } // Do not discard other rows in the batch.
    }

    private static MonsterTemplate Project(int id, int nameId, string look, JsonElement root) => new(id, nameId, look)
    {
        Spawn = new(Int(root, "correspondingMiniBossId"u8), Int(root, "isBounty"u8) != 0, RareMonsterPool.ReadZones(root)),
        Flags = root.TryGetProperty("m_flags"u8, out var flags) && flags.ValueKind == JsonValueKind.Number
                && flags.TryGetInt64(out long bits) ? bits : 0,
        Race = Int(root, "race"u8),
        SummonCost = Math.Max(0, Int(root, "summonCost"u8, 1)),
        Aggression = new(Int(root, "aggressiveZoneSize"u8), Int(root, "aggressiveLevelDiff"u8),
                         Text(root, "aggressiveImmunityCriterion"u8), Int(root, "aggressiveAttackDelay"u8)),
        Ratios = AdventureScaling.ReadRatios(root),
        Grades = ReadGrades(root),
        Spells = ReadSpells(root),
        Drops = ReadDrops(root),
        GlobalDrops = ReadGlobalDrops(root),
        Souls = ReadSouls(root)
    };

    internal static int Int(JsonElement row, ReadOnlySpan<byte> key, int fallback = 0)
        => row.ValueKind == JsonValueKind.Object && row.TryGetProperty(key, out var field)
           && field.ValueKind == JsonValueKind.Number && field.TryGetInt32(out int n) ? n : fallback;

    private static string Text(JsonElement row, ReadOnlySpan<byte> key)
        => row.TryGetProperty(key, out var field) && field.ValueKind == JsonValueKind.String ? field.GetString()! : "";

    private static JsonElement Items(JsonElement row, ReadOnlySpan<byte> key)
    {
        if (!row.TryGetProperty(key, out var list)) return default;
        if (list.ValueKind == JsonValueKind.Object) list.TryGetProperty("Array"u8, out list);
        return list.ValueKind == JsonValueKind.Array ? list : default;
    }

    internal readonly record struct Grade(int Number, int Level, int StartingSpellId, int Life, int AP, int MP,
        int Neutral, int Earth, int Fire, int Water, int Air, int Strength, int Intelligence, int Chance, int Agility,
        int BonusLife, int BonusStrength, int BonusIntelligence, int BonusChance, int BonusAgility,
        int EarthDamage, int FireDamage, int WaterDamage, int AirDamage,
        int Wisdom, int BonusWisdom, int DodgeAP, int DodgeMP, int BonusEscape, int BonusTackle);

    private static ImmutableArray<Grade> ReadGrades(JsonElement root)
    {
        var list = Items(root, "grades"u8);
        if (list.ValueKind != JsonValueKind.Array) return [];
        var result = ImmutableArray.CreateBuilder<Grade>(list.GetArrayLength());
        foreach (var g in list.EnumerateArray())
        {
            if (g.ValueKind != JsonValueKind.Object) { result.Add(default); continue; }
            g.TryGetProperty("bonusCharacteristics"u8, out var b);
            result.Add(new(Int(g, "grade"u8), Int(g, "level"u8), Int(g, "startingSpellId"u8),
                Int(g, "lifePoints"u8), Int(g, "actionPoints"u8), Int(g, "movementPoints"u8),
                Int(g, "neutralResistance"u8), Int(g, "earthResistance"u8), Int(g, "fireResistance"u8),
                Int(g, "waterResistance"u8), Int(g, "airResistance"u8), Int(g, "strength"u8),
                Int(g, "intelligence"u8), Int(g, "chance"u8), Int(g, "agility"u8),
                Int(b, "lifePoints"u8), Int(b, "strength"u8), Int(b, "intelligence"u8),
                Int(b, "chance"u8), Int(b, "agility"u8), Int(b, "bonusEarthDamage"u8),
                Int(b, "bonusFireDamage"u8), Int(b, "bonusWaterDamage"u8), Int(b, "bonusAirDamage"u8),
                Int(g, "wisdom"u8), Int(b, "wisdom"u8), Int(g, "paDodge"u8), Int(g, "pmDodge"u8),
                Int(b, "tackleEvade"u8), Int(b, "tackleBlock"u8)));
        }
        return result.MoveToImmutable();
    }

    internal readonly record struct Spell(int Id, ImmutableArray<int> Grades)
    {
        // Zero means absent, not a missing entry. Placed monsters remember that
        // distinction for mutations, whereas summons omit the spell altogether.
        internal int At(int index) => Grades.IsEmpty ? 1 : Grades[Math.Clamp(index, 0, Grades.Length - 1)];
    }

    private static ImmutableArray<Spell> ReadSpells(JsonElement root)
    {
        var spells = Items(root, "spells"u8);
        if (spells.ValueKind != JsonValueKind.Array) return [];
        var grades = Items(root, "spellGrades"u8);
        int count = grades.ValueKind == JsonValueKind.Array ? grades.GetArrayLength() : 0;
        var result = ImmutableArray.CreateBuilder<Spell>(spells.GetArrayLength());
        int index = 0;
        foreach (var spell in spells.EnumerateArray())
        {
            int i = index++;
            if (spell.ValueKind != JsonValueKind.Number || !spell.TryGetInt32(out int sid)) continue;
            var value = i < count ? grades[i] : default;
            result.Add(new(sid, value.ValueKind == JsonValueKind.String ? SpellGrades(value.GetString()) : []));
        }
        return result.DrainToImmutable();
    }

    private static ImmutableArray<int> SpellGrades(ReadOnlySpan<char> text)
    {
        var result = ImmutableArray.CreateBuilder<int>(text.Count(';') + 1);
        foreach (var range in text.Split(';'))
        {
            var pair = text[range];
            if (pair.IsEmpty) continue;
            int comma = pair.IndexOf(',');
            result.Add(int.TryParse(comma < 0 ? pair : pair[..comma], out int grade) ? Math.Max(0, grade) : 1);
        }
        return result.DrainToImmutable();
    }

    internal readonly record struct Drop(int ObjectId, string? Criterion, bool NoProspecting, ImmutableArray<double> Chances)
    {
        internal double Percent(int grade) => Chances[Math.Clamp(grade, 0, Chances.Length - 1)];
    }

    private static ImmutableArray<Drop> ReadDrops(JsonElement root)
    {
        var list = Items(root, "drops"u8);
        if (list.ValueKind != JsonValueKind.Array) return [];
        var result = ImmutableArray.CreateBuilder<Drop>(list.GetArrayLength());
        foreach (var row in list.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Object || !row.TryGetProperty("objectId"u8, out var item)
                || item.ValueKind != JsonValueKind.Number || !item.TryGetInt32(out int objectId)) continue;
            // Even a disabled conditional row identifies a protector's sack.
            string? criterion = "";
            if (Int(row, "hasCriterions"u8) != 0)
            {
                criterion = Text(row, "criterions"u8);
                if (criterion.Length == 0) criterion = null;
            }
            result.Add(new(objectId, criterion, Int(row, "disableDropModificator"u8) != 0, Chances(row)));
        }
        return result.DrainToImmutable();
    }

    internal static ImmutableArray<double> Chances(JsonElement row)
    {
        var list = Items(row, "percentDropsForGrades"u8);
        if (list.ValueKind == JsonValueKind.Array && list.GetArrayLength() > 0)
        {
            var result = ImmutableArray.CreateBuilder<double>(list.GetArrayLength());
            foreach (var n in list.EnumerateArray()) result.Add(n.ValueKind == JsonValueKind.Number ? n.GetDouble() : 0);
            return result.MoveToImmutable();
        }
        double first = Number(row, "percentDropForGrade1"u8);
        double second = Number(row, "percentDropForGrade2"u8, first), third = Number(row, "percentDropForGrade3"u8, first);
        double fourth = Number(row, "percentDropForGrade4"u8, first), fifth = Number(row, "percentDropForGrade5"u8, first);
        // Most legacy rows repeat one chance across all five grades.
        if (first == second && first == third && first == fourth && first == fifth) return [first];
        return [first, second, third, fourth, fifth];
    }

    private static double Number(JsonElement row, ReadOnlySpan<byte> key, double fallback = 0)
        => row.TryGetProperty(key, out var n) && n.ValueKind == JsonValueKind.Number ? n.GetDouble() : fallback;

    internal readonly record struct GlobalDrop(int ObjectId, double Percent, string Criterion);

    private static ImmutableArray<GlobalDrop> ReadGlobalDrops(JsonElement root)
    {
        var list = Items(root, "globalDrops"u8);
        if (list.ValueKind != JsonValueKind.Array) return [];
        var result = ImmutableArray.CreateBuilder<GlobalDrop>(list.GetArrayLength());
        foreach (var row in list.EnumerateArray())
        {
            int item = Int(row, "objectId"u8);
            if (item <= 0) continue; // Negative ids denote alterations, not items.
            double pct = Number(row, "minPercentDrop"u8);
            if (pct > 0) result.Add(new(item, pct, Text(row, "receiverCriterion"u8)));
        }
        return result.DrainToImmutable();
    }

    private static ImmutableArray<(int, string)> ReadSouls(JsonElement root)
    {
        var list = Items(root, "souls"u8);
        if (list.ValueKind != JsonValueKind.Array) return [];
        var result = ImmutableArray.CreateBuilder<(int, string)>(list.GetArrayLength());
        foreach (var row in list.EnumerateArray())
        {
            int item = Int(row, "objectId"u8);
            if (item > 0) result.Add((item, Text(row, "criterion"u8)));
        }
        return result.DrainToImmutable();
    }
}
