using System.Collections;
using Jondo.Dofus2.Data;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>A damage roll of a spell level: an element and its dice, as Spells.d2o gives them.</summary>
internal sealed record Dofus2Damage(int EffectId, int Min, int Max);

/// <summary>One level of a spell (SpellLevels.d2o): what it costs, how far it reaches, what it hits for.</summary>
internal sealed record Dofus2SpellLevel(int Id, int SpellId, int Level, int ApCost, int MinRange, int Range,
                                        int MinPlayerLevel, IReadOnlyList<Dofus2Damage> Damages)
{
    /// <summary>The level's rows as the client writes them (EffectInstanceDice), normal and critical.</summary>
    public IReadOnlyList<Dictionary<string, object?>> Effects { get; init; } = [];
    public IReadOnlyList<Dictionary<string, object?>> Criticals { get; init; } = [];

    /// <summary>How many times the spell's lasting effects pile up on one fighter; 0 or less, no cap.</summary>
    public int MaxStack { get; init; }

    /// <summary>One cast in this many is a critical hit, or a critical failure; 0, never.</summary>
    public int CriticalHit { get; init; }
    public int CriticalFailure { get; init; }
    public bool CriticalFailureEndsTurn { get; init; }

    /// <summary>The caster's own range adds to the spell's.</summary>
    public bool RangeBoosts { get; init; }

    /// <summary>How often it can be cast: per turn, per turn on one fighter, and turns between two casts; 0, no limit.</summary>
    public int MaxCastPerTurn { get; init; }
    public int MaxCastPerTarget { get; init; }
    public int CastInterval { get; init; }

    /// <summary>Turns of its caster before the first cast.</summary>
    public int InitialCooldown { get; init; }

    /// <summary>Where it can be aimed: an empty cell, a cell with someone on it, in sight, in a line or a diagonal.</summary>
    public bool NeedsFreeCell { get; init; }
    public bool NeedsTakenCell { get; init; }
    public bool NeedsSight { get; init; }
    public bool InLine { get; init; }
    public bool InDiagonal { get; init; }

    /// <summary>The states its caster must hold, and the ones it must not.</summary>
    public IReadOnlyList<int> StatesRequired { get; init; } = [];
    public IReadOnlyList<int> StatesForbidden { get; init; } = [];

    /// <summary>The weapon this is the blow of, and its type; 0 for a spell or bare hands.</summary>
    public int WeaponGid { get; init; }
    public int WeaponType { get; init; }
}

/// <summary>The 2.07 client's spells: the classes' own, and the punch everyone has.</summary>
internal static class Dofus2Spells
{
    private const string Tag = "spells";

    /// <summary>The punch (Puñetazo): what a fighter without a weapon or spell of its own hits with.</summary>
    public const int Punch = 0;

    /// <summary>The element damage effects: 96 water, 97 earth, 98 air, 99 fire, 100 neutral.</summary>
    private static readonly HashSet<int> DamageEffects = [96, 97, 98, 99, 100];

    private static Dictionary<int, List<Dofus2SpellLevel>> _spells = [];
    private static Dictionary<int, List<int>> _breedSpells = [];
    private static Dictionary<(int Breed, int Stat), List<(int From, int Cost, int Gain)>> _statCosts = [];

    /// <summary>The characteristic ids the client's characteristics window sends (StatsBoostTypeEnum).</summary>
    public static readonly IReadOnlyDictionary<int, string> StatFields = new Dictionary<int, string>
    {
        [10] = "statsPointsForStrength", [11] = "statsPointsForVitality", [12] = "statsPointsForWisdom",
        [13] = "statsPointsForChance", [14] = "statsPointsForAgility", [15] = "statsPointsForIntelligence",
    };

    private static Dictionary<int, (bool NoSpell, bool NoFight)> _states = [];

    /// <summary>What a state keeps its holder from: casting spells, hitting.</summary>
    public static (bool NoSpell, bool NoFight) State(int id) => _states.GetValueOrDefault(id);

    private static List<int> Ints(object? list) => list is IList values ? [.. values.Cast<object>().Select(Convert.ToInt32)] : [];

    public static void Open(string clientFolder)
    {
        var common = Path.Combine(clientFolder, "data", "common");
        var levels = D2oFile.Open(Path.Combine(common, "SpellLevels.d2o"));
        var spells = new Dictionary<int, List<Dofus2SpellLevel>>();
        foreach (var spell in D2oFile.Open(Path.Combine(common, "Spells.d2o")).ReadAll())
        {
            int id = Convert.ToInt32(spell["id"]);
            var list = new List<Dofus2SpellLevel>();
            int level = 0;
            foreach (var levelId in ((IList)spell["spellLevels"]!).Cast<object>().Select(Convert.ToInt32))
            {
                level++;
                if (levels.GetObject(levelId) is not { } l) continue;
                var damages = ((IList)l["effects"]!).Cast<Dictionary<string, object?>>()
                    .Where(e => DamageEffects.Contains(Convert.ToInt32(e["effectId"])))
                    .Select(e =>
                    {
                        int min = Convert.ToInt32(e["diceNum"]), max = Convert.ToInt32(e["diceSide"]);
                        return new Dofus2Damage(Convert.ToInt32(e["effectId"]), min, Math.Max(min, max));
                    }).ToList();
                list.Add(new Dofus2SpellLevel(levelId, id, level, Convert.ToInt32(l["apCost"]), Convert.ToInt32(l["minRange"]),
                                              Convert.ToInt32(l["range"]), Convert.ToInt32(l["minPlayerLevel"]), damages)
                {
                    Effects = Rows(l["effects"]), Criticals = Rows(l["criticalEffect"]),
                    MaxStack = Convert.ToInt32(l["maxStack"]),
                    CriticalHit = Convert.ToInt32(l["criticalHitProbability"]),
                    CriticalFailure = Convert.ToInt32(l["criticalFailureProbability"]),
                    RangeBoosts = Convert.ToBoolean(l["rangeCanBeBoosted"]),
                    CriticalFailureEndsTurn = Convert.ToBoolean(l["criticalFailureEndsTurn"]),
                    MaxCastPerTurn = Convert.ToInt32(l["maxCastPerTurn"]),
                    MaxCastPerTarget = Convert.ToInt32(l["maxCastPerTarget"]),
                    CastInterval = Convert.ToInt32(l["minCastInterval"]),
                    InitialCooldown = Convert.ToInt32(l["initialCooldown"]),
                    NeedsFreeCell = Convert.ToBoolean(l["needFreeCell"]),
                    NeedsTakenCell = Convert.ToBoolean(l["needTakenCell"]),
                    NeedsSight = Convert.ToBoolean(l["castTestLos"]),
                    InLine = Convert.ToBoolean(l["castInLine"]),
                    InDiagonal = Convert.ToBoolean(l["castInDiagonal"]),
                    StatesRequired = Ints(l["statesRequired"]), StatesForbidden = Ints(l["statesForbidden"]),
                });
            }
            if (list.Count > 0) spells[id] = list;
        }
        _spells = spells;
        _states = D2oFile.Open(Path.Combine(common, "SpellStates.d2o")).ReadAll().ToDictionary(s => Convert.ToInt32(s["id"]),
            s => (Convert.ToBoolean(s["preventsSpellCast"]), Convert.ToBoolean(s["preventsFight"])));
        var breeds = D2oFile.Open(Path.Combine(common, "Breeds.d2o")).ReadAll().ToList();
        _breedSpells = breeds.ToDictionary(
            b => Convert.ToInt32(b["id"]), b => ((IList)b["breedSpellsId"]!).Cast<object>().Select(Convert.ToInt32).ToList());
        var costs = new Dictionary<(int, int), List<(int, int, int)>>();
        foreach (var breed in breeds)
        {
            foreach (var (stat, field) in StatFields)
            {
                if (breed.GetValueOrDefault(field) is not IList steps) continue;
                // Each step is [from, cost] or [from, cost, gain]: from that base value on, `cost` points give `gain`.
                costs[(Convert.ToInt32(breed["id"]), stat)] = steps.Cast<IList>().Select(s => (
                    Convert.ToInt32(s[0]), Convert.ToInt32(s[1]), s.Count > 2 ? Convert.ToInt32(s[2]) : 1)).ToList();
            }
        }
        _statCosts = costs;
        _breedLooks = breeds.ToDictionary(b => Convert.ToInt32(b["id"]), b => (
            Male: b["maleLook"] as string ?? "", Female: b["femaleLook"] as string ?? "",
            MaleColors: ColorsOf(b["maleColors"]), FemaleColors: ColorsOf(b["femaleColors"])));
        Dofus2Log.Info(Tag, $"{spells.Count} spells, {_breedSpells.Count} classes");
    }

    private static List<Dictionary<string, object?>> Rows(object? value) =>
        value is IList list ? list.Cast<Dictionary<string, object?>>().ToList() : [];

    /// <summary>Every spell of the client, the monsters' too, with its levels.</summary>
    public static IReadOnlyDictionary<int, List<Dofus2SpellLevel>> All => _spells;

    /// <summary>The classes' own spells.</summary>
    public static IEnumerable<int> ClassSpells => _breedSpells.Values.SelectMany(ids => ids);

    /// <summary>What one more step of a characteristic costs at its current base value, for a class.</summary>
    public static (int Cost, int Gain) StatCost(int breed, int stat, int current)
    {
        if (!_statCosts.TryGetValue((breed, stat), out var steps) || steps.Count == 0) return (1, 1);
        var step = steps.LastOrDefault(s => s.From <= current);
        if (step == default) step = steps[0];
        return (Math.Max(1, step.Cost), Math.Max(1, step.Gain));
    }

    private static Dictionary<int, (string Male, string Female, int[] MaleColors, int[] FemaleColors)> _breedLooks = [];

    private static int[] ColorsOf(object? value) =>
        value is IList list ? list.Cast<object>().Select(c => (int)(Convert.ToInt64(c) & 0xFFFFFF)).ToArray() : [];

    /// <summary>A class's look ("{bones|skin||scale}") and its five default colours, from Breeds.d2o.</summary>
    public static (string Look, int[] Colors) BreedLook(int breed, bool female) =>
        _breedLooks.TryGetValue(breed, out var b) ? (female ? (b.Female, b.FemaleColors) : (b.Male, b.MaleColors)) : ("", []);

    public static int LevelCount(int spellId) => _spells.TryGetValue(spellId, out var list) ? list.Count : 0;

    public static Dofus2SpellLevel? Level(int spellId, int level) =>
        _spells.TryGetValue(spellId, out var list) && list.Count > 0 ? list[Math.Clamp(level, 1, list.Count) - 1] : null;

    /// <summary>The spell a level (SpellLevels.d2o id) belongs to, or 0: the spell scrolls name the level they teach.</summary>
    public static int OfLevel(int levelId) =>
        _spells.Values.SelectMany(list => list).FirstOrDefault(l => l.Id == levelId)?.SpellId ?? 0;

    /// <summary>The class spells a character of this level has, each at its first level.</summary>
    public static IReadOnlyList<int> Known(int breed, int characterLevel) =>
        _breedSpells.TryGetValue(breed, out var ids)
            ? ids.Where(id => Level(id, 1) is { } l && l.MinPlayerLevel <= characterLevel).ToList()
            : [];
}
